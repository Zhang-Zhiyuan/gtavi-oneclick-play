// Single-player aim camera. Follow an enemy already picked by the game's
// targeting controls. Only request look-axis input for the following frame.
namespace aimFollow {
enum class Part { off, chest, head };
constexpr Hash lookX = 0xA987235Fu, lookY = 0xD2047988u, aim = 0xF84FA74Fu;
// This build uses joaat("skel_head") and joaat("skel_spine3"), not indices.
constexpr Hash head = 0x34C53E77u, chest = 0x2B3FA955u;
struct Motion {
    Ped player{}, target{};
    float lastX = 0, lastY = 0;
    ULONGLONG sampledAt = 0;
    bool overrideUntilRelease = false;
};
Motion motion;
Part part = Part::off;

void configure(Part selected) {
    motion = {};
    part = selected;
}

struct Error { float right = 0, down = 0; };
bool errorTo(Vector3 camera, Vector3 rot, Vector3 joint, Error& out) {
    // ViceHook on 1.0.2.1 reports rendered camera angles in radians.
    const float dx = joint.x - camera.x, dy = joint.y - camera.y, dz = joint.z - camera.z;
    const float horizontal = std::hypot(dx, dy), range = std::hypot(horizontal, dz);
    if (!(horizontal > .5f && range > 1.5f && range < 100.f)) return false;
    out = {std::remainder(std::atan2(dx, dy) + rot.z, 6.28318530718f),
           rot.x - std::atan2(dz, horizontal)};
    return std::hypot(out.right, out.down) <= .145f;
}

float axis(float error, float speed, double dt, float previous) {
    // The title's response curve is close to quadratic while aiming. Limit
    // the gain on long frames, and stop writing as soon as we're centered.
    const float distance = std::fabs(error);
    // Avoid toggling a stick on and off when the bone sways at the threshold.
    const bool continuing = previous * error > 0;
    if (distance < (continuing ? .0018f : .0024f)) return 0;
    const float gain = std::fmin(6.f, .26f / float(dt));
    return std::copysign(std::fmin(.65f, std::sqrt(distance * gain / speed)), error);
}

bool visible(Ped player, Ped target, Vector3 eye, Vector3 joint) {
    int probe = SHAPETEST::START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE(eye, joint, -1, player, 7);
    if (probe <= 0) return false;
    alignas(16) uint64_t hit[2]{}, end[2]{}, normal[2]{};
    alignas(16) Entity entity{};
    auto status = SHAPETEST::GET_SHAPE_TEST_RESULT(probe, reinterpret_cast<Any>(hit),
        reinterpret_cast<Any>(end), reinterpret_cast<Any>(normal), reinterpret_cast<Any>(&entity), FALSE);
    return status == 2 && (!(hit[0] & 255u) || entity == target);
}

bool manual(const KeroseneApiV1* api) {
    if (KEROSENE_API_HAS(api, pad_state) && api->pad_state) {
        KeroPadStateV1 pad{};
        pad.size = sizeof(pad);
        if (api->pad_state(api->context, &pad) == KEROSENE_OK && pad.connected &&
            !(std::hypot(pad.right_x, pad.right_y) <= .3f)) return true;
    }
    // GET_CONTROL_NORMAL can echo our previous frame on either axis.
    auto pushed = [](float input, float sent) {
        return !std::isfinite(input) || (std::fabs(input) > .22f && std::fabs(input - sent) > .12f);
    };
    return pushed(PAD::GET_CONTROL_NORMAL(0, lookX), motion.lastX) ||
           pushed(PAD::GET_CONTROL_NORMAL(0, lookY), motion.lastY);
}

bool enemy(Ped p, Ped target) {
    return target.valid() && target != p && ENTITY::DOES_ENTITY_EXIST(target) &&
        ENTITY::IS_ENTITY_A_PED(target) && !ENTITY::IS_ENTITY_DEAD(target) &&
        !PED::IS_PED_A_PLAYER(target) && PED::IS_PED_HUMAN(target) &&
        PED::IS_PED_IN_COMBAT(target, p);
}

Ped acquire(Ped player, Ped tracked) {
    int id = PLAYER::GET_PLAYER_INDEX();
    alignas(16) Entity entity{};
    // Honor a change of the game's explicit lock even inside the old target's cone.
    // A free-aim ray can leave the body while moving from the torso to the head.
    if (PLAYER::GET_PLAYER_TARGET_ENTITY(id, reinterpret_cast<Any>(&entity)) && entity.valid())
        return enemy(player, entity) ? entity : Ped{};
    if (enemy(player, tracked)) return tracked;
    entity = {};
    if (PLAYER::GET_ENTITY_PLAYER_IS_FREE_AIMING_AT(id, reinterpret_cast<Any>(&entity)) && enemy(player, entity)) return entity;
    return {};
}

void update(const KeroseneApiV1* api, double dt, ULONGLONG now) {
    if (part == Part::off) return;
    if (!api || !api->get_state || !PAD::IS_CONTROL_PRESSED(0, aim)) {
        motion = {};
        return;
    }
    if (motion.overrideUntilRelease) return;
    if (api->get_state(api->context) & KEROSENE_STATE_MENU_OPEN) {
        motion = {};
        return;
    }
    if (manual(api)) {
        const bool engaged = motion.target.valid();
        motion = {};
        motion.overrideUntilRelease = engaged;
        return;
    }
    // Kerosene 0.14.5 caps dt at 100 ms. Measure the real gap separately.
    // Never extrapolate across a stall or steer toward the old handle on resume.
    if (!(dt > 0 && dt < .18) || (motion.target.valid() && now - motion.sampledAt >= 180)) {
        motion = {};
        return;
    }
    Ped p = PLAYER::PLAYER_PED_ID();
    if (!p.valid() || !CAM::IS_GAMEPLAY_CAM_RENDERING() || CAM::IS_SCREEN_FADED_OUT() ||
        !CAM::IS_AIM_CAM_ACTIVE() || STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS() ||
        !ENTITY::DOES_ENTITY_EXIST(p) || ENTITY::IS_ENTITY_DEAD(p) || !PED::IS_PED_ON_FOOT(p) ||
        PED::IS_PED_IN_ANY_VEHICLE(p, FALSE, FALSE, FALSE) || PED::IS_PED_RELOADING(p) ||
        PED::IS_PED_RAGDOLL(p) || PED::IS_PED_CLIMBING(p) || PED::IS_PED_IN_MELEE_COMBAT(p) ||
        !WEAPON::IS_PED_ARMED(p, 4)) {
        motion = {};
        return;
    }
    if (motion.player.valid() && motion.player != p) { motion = {}; return; }
    Ped target = acquire(p, motion.target);
    if (!target.valid()) { motion = {}; return; }
    Hash bone = part == Part::head ? head : chest;
    if (PED::GET_PED_BONE_INDEX(target, bone) < 0) { motion = {}; return; }
    Vector3 joint = PED::GET_PED_BONE_COORDS(target, bone, {});
    Vector3 eye = CAM::GET_FINAL_RENDERED_CAM_COORD();
    Error error;
    if (!errorTo(eye, CAM::GET_FINAL_RENDERED_CAM_ROT(2), joint, error) ||
        !visible(p, target, eye, joint)) {
        motion = {};
        return;
    }
    const bool same = motion.target == target;
    const float x = axis(error.right, .62f, dt, same ? motion.lastX : 0);
    const float y = axis(error.down, .235f, dt, same ? motion.lastY : 0);
    // Keep a diagonal correction within the same stick radius as a single axis.
    const float scale = .65f / std::fmax(.65f, std::hypot(x, y));
    motion.player = p;
    motion.target = target;
    motion.sampledAt = now;
    motion.lastX = x * scale;
    motion.lastY = y * scale;
    if (motion.lastX) PAD::SET_CONTROL_VALUE_NEXT_FRAME(0, lookX, motion.lastX);
    if (motion.lastY) PAD::SET_CONTROL_VALUE_NEXT_FRAME(0, lookY, motion.lastY);
}

void update(const KeroseneApiV1* api, double dt) {
    if (part != Part::off) update(api, dt, GetTickCount64());
}
}
