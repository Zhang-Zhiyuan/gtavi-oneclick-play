#pragma once
#include "types.h"
#include <set>
#include <type_traits>

namespace vehicleWorld {
    inline Vector3 playerPosition{10, 20, 1, 0}, vehiclePosition{};
    inline bool occupied = false, groundKnown = true, sdkAccepts = true, wrongModel = false;
    inline float ground = 1.f, heading = 1.25f;
    inline bool highProbeOnly = false;
    inline bool waterKnown = false, highWaterOnly = false;
    inline float waterHeight = 0.f;
    inline int blockedPositions = 0;
    inline uint64_t requested = 0, createdKey = 0;
    inline int loads = 0, releases = 0, waits = 0, readyAfter = 0, creates = 0, visible = 0;
    inline void (*onWait)() = nullptr;
    inline void (*duringCreate)() = nullptr;
}
namespace ENTITY {
    inline Vector3 GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(Entity, Vector3 offset) {
        auto p = vehicleWorld::playerPosition;
        return {p.x + offset.x, p.y + offset.y, p.z + offset.z, 0};
    }
    inline Vector3 GET_ENTITY_COORDS(Entity e, BOOL) {
        return e.a == 2 ? vehicleWorld::vehiclePosition : vehicleWorld::playerPosition;
    }
    inline float GET_ENTITY_HEADING(Entity) { return vehicleWorld::heading; }
    inline BOOL IS_ENTITY_A_VEHICLE(Entity e) { return e.a == 2; }
    inline void SET_ENTITY_VISIBLE(Entity, BOOL on) { vehicleWorld::visible += !!on; }
}
namespace WATER {
    inline BOOL GET_WATER_HEIGHT_NO_WAVES(Vector3 point, Any out) {
        *reinterpret_cast<float*>(out) = vehicleWorld::waterHeight;
        return vehicleWorld::waterKnown && (!vehicleWorld::highWaterOnly || point.z >= 40.f);
    }
}
namespace MISC {
    inline BOOL IS_POSITION_OCCUPIED(Vector3, float, BOOL, BOOL, BOOL, BOOL, BOOL, Entity, BOOL) {
        if (vehicleWorld::blockedPositions > 0) { --vehicleWorld::blockedPositions; return TRUE; }
        return vehicleWorld::occupied;
    }
    inline BOOL GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD(Vector3 point, Any out, Any) {
        *reinterpret_cast<float*>(out) = vehicleWorld::ground;
        return vehicleWorld::groundKnown && (!vehicleWorld::highProbeOnly || point.z == 1000.f);
    }
}
namespace vh {
    template<class R, class... Args> inline R invoke(uint64_t native, uint64_t key, Args...) {
        using namespace vehicleWorld;
        if constexpr (std::is_void_v<R>) {
            if (native == 0x9db903cf05d701c5ULL) { requested = key; ++loads; }
            if (native == 0xd742b065b5269106ULL) ++releases;
        } else return native == 0x622a2e49ed7c4747ULL && requested == key && waits >= readyAfter;
    }
    template<class R> inline R invoke(uint64_t, Entity) {
        return vehicleWorld::wrongModel ? 0 : vehicleWorld::createdKey;
    }
}
inline void scriptWait(unsigned long) {
    ++vehicleWorld::waits;
    if (vehicleWorld::onWait) vehicleWorld::onWait();
}
inline BOOL spawnVehicle(uint64_t key, Vector3 point, float, Vehicle* out) {
    using namespace vehicleWorld;
    ++creates;
    if (duringCreate) duringCreate();
    if (!sdkAccepts) return FALSE;
    createdKey = key;
    vehiclePosition = point;
    *out = {2,0};
    return TRUE;
}
