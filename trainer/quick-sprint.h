// Story mode only. Ask the title for INPUT_SPRINT, never synthesize an LS click:
// the same stick button can retract landing gear or perform other vehicle actions.
namespace padSprint {
constexpr uint32_t moveLR = 0x4D8FB4C1u, moveUD = 0xFDA83190u;
constexpr uint32_t sprint = 0x8FFC75D6u, aim = 0xF84FA74Fu, attack = 0x07CE1EE1u;

struct Gesture {
    bool armed = false, atEdge = false;
    double held = 0, pulse = 0;
    Ped player{};
};
Gesture gesture;
bool enabled = false;

void configure(const KeroseneApiV1* api, bool requested) {
    gesture = {};
    enabled = requested && api && KEROSENE_API_HAS(api, pad_state) && api->pad_state && api->get_state;
}

void update(const KeroseneApiV1* api, double dt) {
    if (!enabled) return;
    KeroPadStateV1 pad{};
    pad.size = sizeof(pad);
    if (api->pad_state(api->context, &pad) != KEROSENE_OK || !pad.connected ||
        (api->get_state(api->context) & KEROSENE_STATE_MENU_OPEN) ||
        !std::isfinite(dt) || dt <= 0 || dt > .5) {
        gesture = {};
        return;
    }

    // Kerosene removes a 24% radial dead zone. A reading of .73 corresponds
    // to about 80% physical travel, including diagonals. Rearm well below it.
    const float reach = std::hypot(pad.left_x, pad.left_y);
    if (!std::isfinite(reach) || reach > 1.01f || (pad.buttons | pad.pressed) != 0 ||
        !(pad.left_trigger < .12f && pad.right_trigger < .12f)) {
        gesture = {};
        return;
    }
    if (reach < .52f) {
        gesture = {};
        gesture.armed = true;
        return;
    }
    if (!gesture.armed) return;
    if (reach < .73f) {
        gesture.atEdge = false;
        gesture.held = 0;
        if (gesture.pulse > 0) gesture = {};
        return;
    }
    const Ped p = PLAYER::PLAYER_PED_ID();
    if (!p.valid() || (gesture.player.valid() && !(p == gesture.player)) ||
        CAM::IS_SCREEN_FADED_OUT() || !CAM::IS_GAMEPLAY_CAM_RENDERING() ||
        STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS() || !ENTITY::DOES_ENTITY_EXIST(p) ||
        ENTITY::IS_ENTITY_DEAD(p) || !PED::IS_PED_ON_FOOT(p) ||
        PED::IS_PED_IN_ANY_VEHICLE(p, FALSE, FALSE, FALSE) || PED::IS_PED_SWIMMING(p) ||
        PED::IS_PED_DUCKING(p) || PED::IS_PED_CLIMBING(p) || PED::IS_PED_RAGDOLL(p) ||
        PED::IS_PED_JUMPING(p) || PED::IS_PED_FALLING(p) || PED::IS_PED_VAULTING(p) ||
        PED::IS_PED_IN_MELEE_COMBAT(p) || PED::IS_PED_RELOADING(p) || PED::IS_PED_SHOOTING(p) ||
        PAD::IS_CONTROL_PRESSED(0, aim) || PAD::IS_CONTROL_PRESSED(0, attack) ||
        TASK::IS_PED_SPRINTING(p) || (gesture.pulse == 0 && PAD::IS_CONTROL_PRESSED(0, sprint))) {
        gesture = {};
        return;
    }
    gesture.player = p;
    // Confirm the same direction in the game's movement controls. The
    // controller and the title use opposite signs for the vertical axis.
    const float along = (pad.left_x * PAD::GET_CONTROL_NORMAL(0, moveLR) -
                         pad.left_y * PAD::GET_CONTROL_NORMAL(0, moveUD)) / reach;
    // The first sample's dt belongs to the previous frame. Only count time
    // between two full-stick readings, especially after a slow frame.
    if (gesture.atEdge) gesture.held += dt;
    gesture.atEdge = true;
    if (gesture.held > .65) { gesture = {}; return; }
    if (!(along >= .64f) || !(ENTITY::GET_ENTITY_SPEED(p) > .4f)) {
        if (gesture.pulse > 0 || gesture.held > .32) gesture = {};
        return;
    }
    if (gesture.held < .12) return;
    // One short pulse per push. Stop as soon as sprint engages, even if the
    // stick stays at the edge. The game still owns stamina and restrictions.
    PAD::SET_CONTROL_VALUE_NEXT_FRAME(0, sprint, 1.f);
    gesture.pulse += dt;
    if (gesture.pulse >= .15) gesture = {};
}
}
