// State used by the action tests in place of the story-mode game.
#pragma once
#include "types.h"
#include <array>
#include <set>
namespace world {
    inline bool inStory = true, inVehicle = false, dead = false, clockLocked = false, wantedLocked = false;
    inline bool lastVehicleStillExists = false, healthLocked = false;
    inline bool fadedOut = false, switchingCharacter = false;
    inline int health = 22, maxHealth = 150, wanted = 4, hour = 16, minute = 32, second = 41, clockWrites = 0, fixes = 0;
    inline float stamina = 10, engine = 10, body = 25, tank = 50, dirt = 1, speed = 40;
    inline Vector3 rotation{20, 180, 75, 0};
    inline Vector3 velocity{11, 30, -4, 0}, spin{8, 16, 3, 0};
    inline std::array<float, 6> vitals{};
    inline std::set<int> tyres;
    inline int burst = -1;
}
namespace CAM { inline BOOL IS_SCREEN_FADED_OUT() { return world::fadedOut; } }
namespace STREAMING { inline BOOL IS_PLAYER_SWITCH_IN_PROGRESS() { return world::switchingCharacter; } }
namespace PLAYER {
    inline Ped PLAYER_PED_ID() { return {1,0}; }
    inline int GET_PLAYER_WANTED_LEVEL(Ped) { return world::wanted; }
    inline void CLEAR_PLAYER_WANTED_LEVEL(Ped) { if (!world::wantedLocked) world::wanted = 0; }
}
namespace ENTITY {
    inline bool DOES_ENTITY_EXIST(Entity e) { return world::inStory && (e.a == 1 || e.a == 3 || (e.a == 2 && (world::inVehicle || world::lastVehicleStillExists))); }
    inline bool IS_ENTITY_DEAD(Entity) { return world::dead; }
    inline int GET_ENTITY_MAX_HEALTH(Entity, BOOL) { return world::maxHealth; }
    inline int GET_ENTITY_HEALTH(Entity) { return world::health; }
    inline void SET_ENTITY_HEALTH(Entity, int value, Entity, BOOL, BOOL) { if (!world::healthLocked) world::health = value; }
    inline Vector3 GET_ENTITY_ROTATION(Entity, int) { return world::rotation; }
    inline void SET_ENTITY_VELOCITY(Entity, Vector3 v) { world::velocity = v; }
    inline void SET_ENTITY_ANGULAR_VELOCITY(Entity, Vector3 v) { world::spin = v; }
    inline void SET_ENTITY_ROTATION(Entity, Vector3 value, int, BOOL) { world::rotation = value; }
}
namespace PED {
    inline void _RESTORE_PED_STAMINA(Ped, float amount) { world::stamina = amount; }
    inline BOOL IS_PED_IN_ANY_VEHICLE(Entity, BOOL, BOOL, BOOL) { return world::inVehicle; }
    inline Vehicle GET_VEHICLE_PED_IS_USING(Ped, BOOL) { return world::inVehicle || world::lastVehicleStillExists ? Vehicle{2,0} : Vehicle{}; }
    inline float VI_GET_PED_VITAL_MAX(Ped, int i) { return 75.f + i; }
    inline void VI_SET_PED_VITAL(Ped, float value, int i) { world::vitals.at(i) = value; }
}
namespace VEHICLE {
    inline float GET_VEHICLE_ENGINE_HEALTH(Vehicle) { return world::engine / 1000.f; }
    inline float GET_VEHICLE_BODY_HEALTH(Vehicle) { return world::body / 1000.f; }
    inline float GET_VEHICLE_PETROL_TANK_HEALTH(Vehicle) { return world::tank / 1000.f; }
    inline BOOL IS_VEHICLE_TYRE_BURST(Vehicle, int i, BOOL) { return world::burst == i; }
    inline void SET_VEHICLE_FIXED(Vehicle) { ++world::fixes; }
    inline void SET_VEHICLE_ENGINE_HEALTH(Vehicle, float v) { world::engine = v; }
    inline void SET_VEHICLE_BODY_HEALTH(Vehicle, float v) { world::body = v; }
    inline void SET_VEHICLE_PETROL_TANK_HEALTH(Vehicle, float v) { world::tank = v; }
    inline void SET_VEHICLE_TYRE_FIXED(Vehicle, int i) { world::tyres.insert(i); }
    inline void SET_VEHICLE_DIRT_LEVEL(Vehicle, float v) { world::dirt = v; }
    inline void SET_VEHICLE_FORWARD_SPEED(Vehicle, float v, BOOL) { world::speed = v; }
}
namespace CLOCK {
    inline int GET_CLOCK_HOURS() { return world::hour; }
    inline int GET_CLOCK_MINUTES() { return world::minute; }
    inline int GET_CLOCK_SECONDS() { return world::second; }
    inline void SET_CLOCK_TIME(int h, int m, int s, BOOL) {
        if (world::clockLocked) return;
        world::hour = h; world::minute = m; world::second = s; ++world::clockWrites;
    }
}
#include "weapons-natives.h"
#include "vehicles-natives.h"

namespace sprintWorld {
    inline float horizontal = 0, vertical = -1;
    inline int requests = 0;
    inline bool gameplay = true, airborne = false, fighting = false, swimming = false, crouching = false;
    inline bool sprinting = false, blockedInput = false;
}
namespace CAM { inline BOOL IS_GAMEPLAY_CAM_RENDERING() { return sprintWorld::gameplay; } }
namespace ENTITY { inline float GET_ENTITY_SPEED(Entity) { return world::speed; } }
namespace PED {
    inline BOOL IS_PED_ON_FOOT(Entity) { return !world::inVehicle; }
    inline BOOL IS_PED_SWIMMING(Entity) { return sprintWorld::swimming; }
    inline BOOL IS_PED_DUCKING(Entity) { return sprintWorld::crouching; }
    inline BOOL IS_PED_CLIMBING(Entity) { return sprintWorld::airborne; }
    inline BOOL IS_PED_RAGDOLL(Entity) { return sprintWorld::airborne; }
    inline BOOL IS_PED_JUMPING(Entity) { return sprintWorld::airborne; }
    inline BOOL IS_PED_FALLING(Entity) { return sprintWorld::airborne; }
    inline BOOL IS_PED_VAULTING(Entity) { return sprintWorld::airborne; }
    inline BOOL IS_PED_IN_MELEE_COMBAT(Entity) { return sprintWorld::fighting; }
    inline BOOL IS_PED_RELOADING(Entity) { return sprintWorld::fighting; }
    inline BOOL IS_PED_SHOOTING(Entity) { return sprintWorld::fighting; }
}
namespace TASK { inline BOOL IS_PED_SPRINTING(Entity) { return sprintWorld::sprinting; } }
namespace aimWorld {
    inline bool aiming = false, gun = true, enemy = true, human = true, player = false, bone = true;
    inline bool lock = true, freeAim = false, cover = false, aimed = true;
    inline Entity locked{3,0};
    inline int status = 2, probes = 0, inputs = 0;
    inline Vector3 joint{.2f,10.f,0,0};
    inline float inputX = 0, inputY = 0, nextX = 0, nextY = 0;
    inline BOOL acquire(Any out, bool found) {
        if (found) *reinterpret_cast<Entity*>(out) = {3,0};
        return found;
    }
}
namespace CAM {
    inline BOOL IS_AIM_CAM_ACTIVE() { return aimWorld::aimed; }
    inline Vector3 GET_FINAL_RENDERED_CAM_COORD() { return {}; }
    inline Vector3 GET_FINAL_RENDERED_CAM_ROT(int) { return {}; }
}
namespace PLAYER {
    inline int GET_PLAYER_INDEX() { return 0; }
    inline BOOL GET_PLAYER_TARGET_ENTITY(int, Any out) {
        if (aimWorld::lock) *reinterpret_cast<Entity*>(out) = aimWorld::locked;
        return aimWorld::lock;
    }
    inline BOOL GET_ENTITY_PLAYER_IS_FREE_AIMING_AT(int, Any out) { return aimWorld::acquire(out, aimWorld::freeAim); }
}
namespace WEAPON { inline BOOL IS_PED_ARMED(Entity, int flags) { return flags == 4 && aimWorld::gun; } }
namespace ENTITY { inline BOOL IS_ENTITY_A_PED(Entity e) { return e.a == 1 || e.a == 3; } }
namespace PED {
    inline BOOL IS_PED_A_PLAYER(Entity) { return aimWorld::player; }
    inline BOOL IS_PED_HUMAN(Entity) { return aimWorld::human; }
    inline BOOL IS_PED_IN_COMBAT(Entity, Entity) { return aimWorld::enemy; }
    inline int GET_PED_BONE_INDEX(Entity, Hash) { return aimWorld::bone ? 8 : -1; }
    inline Vector3 GET_PED_BONE_COORDS(Entity target, Hash id, Vector3) {
        auto v = aimWorld::joint;
        if (target.b == 1) v.x *= -1;
        v.z += id == 0x34C53E77u ? .2f : -.2f;
        return v;
    }
}
namespace SHAPETEST {
    inline int START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE(Vector3, Vector3, int, Entity, int) {
        return ++aimWorld::probes;
    }
    inline int GET_SHAPE_TEST_RESULT(int, Any hit, Any, Any, Any entity, BOOL) {
        *reinterpret_cast<uint64_t*>(hit) = 1;
        *reinterpret_cast<Entity*>(entity) = aimWorld::cover ? Entity{2,0} : aimWorld::locked;
        return aimWorld::status;
    }
}
namespace PAD {
    inline BOOL IS_CONTROL_PRESSED(int, Hash key) { return sprintWorld::blockedInput || (key == 0xF84FA74Fu && aimWorld::aiming); }
    inline float GET_CONTROL_NORMAL(int, Hash key) {
        if (key == 0xA987235Fu) return aimWorld::inputX;
        if (key == 0xD2047988u) return aimWorld::inputY;
        return key == 0x4d8fb4c1u ? sprintWorld::horizontal : key == 0xfda83190u ? sprintWorld::vertical : 0.f;
    }
    inline BOOL SET_CONTROL_VALUE_NEXT_FRAME(int index, Hash key, float value) {
        if (key == 0xA987235Fu || key == 0xD2047988u) {
            ++aimWorld::inputs;
            (key == 0xA987235Fu ? aimWorld::nextX : aimWorld::nextY) = value;
            return TRUE;
        }
        if (index != 0 || key != 0x8ffc75d6u || value != 1.f) return FALSE;
        ++sprintWorld::requests;
        return TRUE;
    }
}
