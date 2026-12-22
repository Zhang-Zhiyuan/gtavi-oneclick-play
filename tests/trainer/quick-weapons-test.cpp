#include "kerosene_addon.h"
#include "types.h"
#include "weapons-natives.h"
#include <cassert>
#include <cstdio>
#include <string>

namespace {
Ped player{11, 22};
std::string message;
void notice(const char* text) { message = text; }
Ped currentPlayer() {
    if (!player.valid()) notice("加载或切换角色。");
    return player;
}
#include "../../trainer/quick-weapons.h"
KeroIntFn selectWeapon;
KeroActionFn confirm;
}

int main() {
    KeroseneApiV1 api{};
    api.add_list = [](void*, KeroMenu page, const char* label, const char*, const char* const* options,
                      uint32_t n, int32_t initial, KeroIntFn fn, void*) -> KeroItem {
        assert(page == 2 && std::string(label) == "武器" && n == 6 && initial == 0);
        assert(std::string(options[0]) == "Girardi ES18 手枪" && std::string(options[5]).find("FF-50") != std::string::npos);
        selectWeapon = fn;
        return 1;
    };
    api.add_action = [](void*, KeroMenu page, const char* label, const char*, KeroActionFn fn, void*) -> KeroItem {
        assert(page == 2 && std::string(label) == "检查武器库存");
        confirm = fn;
        return 2;
    };
    assert(quickWeapons::addControls(&api, 2) && selectWeapon && confirm);

    selectWeapon(nullptr, 1);
    selectWeapon(nullptr, 1000);
    confirm(nullptr);
    assert(message.find("Klose K17") != std::string::npos && message.find("可能替换") != std::string::npos);
    weaponWorld::stored.insert(0x5875B5DCu);
    confirm(nullptr);
    assert(message.find("库存中有 Klose K17") != std::string::npos && message.find("已拥有") == std::string::npos);
    const int queries = weaponWorld::queries;
    for (int invalid : {0, -1}) {
        weaponWorld::inventory = invalid;
        confirm(nullptr);
        assert(message.find("无法确认库存") != std::string::npos && message.find("领取") == std::string::npos);
    }
    assert(weaponWorld::queries == queries);
    weaponWorld::inventory = -22; // Inventory IDs can have their high bit set.
    confirm(nullptr);
    assert(message.find("库存中有") != std::string::npos);
    weaponWorld::countUnavailable = true;
    confirm(nullptr);
    assert(message.find("无法确认库存") != std::string::npos);
    weaponWorld::countUnavailable = false;
    weaponWorld::inventory = 17;
    selectWeapon(nullptr, 2);
    const uint32_t shotgun = 0x2E40179Cu;
    weaponWorld::stored.insert(shotgun);
    weaponWorld::got.insert(shotgun);
    weaponWorld::carried.insert(shotgun);
    confirm(nullptr);
    assert(message.find("正随身携带 Girardi AZ1200") != std::string::npos);
    weaponWorld::carried.clear();
    confirm(nullptr);
    assert(message.find("已拥有 Girardi AZ1200") != std::string::npos);
    weaponWorld::got.clear();
    confirm(nullptr);
    assert(message.find("库存中有 Girardi AZ1200") != std::string::npos);
    weaponWorld::stored.clear();
    weaponWorld::valid = false;
    confirm(nullptr);
    assert(message.find("无法识别") != std::string::npos);
    weaponWorld::valid = true;
    player = {};
    confirm(nullptr);
    assert(message == "加载或切换角色。");
    std::puts("Weapon picker, native inventory sources, missing slots, invalid models and character transitions passed.");
}
