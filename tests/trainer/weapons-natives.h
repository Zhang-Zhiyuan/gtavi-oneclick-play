#pragma once
#include <set>
namespace weaponWorld {
    inline bool valid = true;
    inline int inventory = 17;
    inline std::set<Hash> carried, got, stored;
}
namespace WEAPON {
    inline BOOL IS_WEAPON_VALID(Hash) { return weaponWorld::valid; }
    inline BOOL IS_PED_CARRYING_WEAPON(Entity, Hash hash) { return weaponWorld::carried.count(hash) != 0; }
    inline BOOL HAS_PED_GOT_WEAPON(Entity, Hash hash, int, BOOL) { return weaponWorld::got.count(hash) != 0; }
}
namespace INVENTORY {
    inline int _INVENTORY_GET_INVENTORY_ID_FROM_PED(Entity) { return weaponWorld::inventory; }
    inline int _INVENTORY_GET_INVENTORY_ITEM_COUNT_WITH_ITEMID(int, Hash hash, BOOL) { return int(weaponWorld::stored.count(hash)); }
}
