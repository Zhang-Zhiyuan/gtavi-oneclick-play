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
namespace quickRequest {
bool available = true;
uint32_t submitted = 0;
int writes = 0, cleanups = 0;
bool weapon(uint32_t id) {
    if (!available) { notice("正在处理其他请求。"); return false; }
    submitted = id;
    ++writes;
    return true;
}
void finishWeapon() { ++cleanups; }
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
        assert(page == 2 && std::string(label) == "领取所选武器");
        confirm = fn;
        return 2;
    };
    assert(quickWeapons::addControls(&api, 2) && selectWeapon && confirm);

    selectWeapon(nullptr, 1);
    selectWeapon(nullptr, 1000);
    assert(quickRequest::writes == 0);
    confirm(nullptr);
    const uint32_t k17 = 0x5875B5DCu;
    assert(quickRequest::submitted == k17 && message.find("正在核对库存") != std::string::npos);
    selectWeapon(nullptr, 2);
    confirm(nullptr);
    assert(quickRequest::writes == 1 && message.find("请稍候") != std::string::npos);
    quickWeapons::tick(0.5);
    assert(quickRequest::cleanups == 0);
    weaponWorld::stored.insert(k17);
    quickWeapons::tick(0.5);
    assert(quickRequest::cleanups == 1 && message.find("已确认当前角色拥有 Klose K17") != std::string::npos);

    const uint32_t shotgun = 0x2E40179Cu;
    weaponWorld::carried.insert(shotgun);
    confirm(nullptr);
    assert(quickRequest::writes == 1 && message.find("已拥有") != std::string::npos);
    weaponWorld::carried.clear();
    weaponWorld::got.insert(shotgun);
    confirm(nullptr);
    assert(quickRequest::writes == 1);
    weaponWorld::got.clear();
    weaponWorld::valid = false;
    confirm(nullptr);
    assert(quickRequest::writes == 1 && message.find("无法发放") != std::string::npos);
    weaponWorld::valid = true;
    quickRequest::available = false;
    confirm(nullptr);
    quickWeapons::tick(10.0);
    assert(quickRequest::cleanups == 1 && message == "正在处理其他请求。");

    quickRequest::available = true;
    confirm(nullptr);
    quickWeapons::tick(7.9);
    assert(quickRequest::cleanups == 1);
    quickWeapons::tick(0.2);
    assert(quickRequest::cleanups == 2 && message.find("尚未在库存中确认") != std::string::npos);
    confirm(nullptr);
    player = {33, 44};
    weaponWorld::stored.insert(shotgun);
    quickWeapons::tick(0.1);
    assert(quickRequest::cleanups == 3 && message.find("角色已切换") != std::string::npos);
    weaponWorld::stored.clear();
    confirm(nullptr);
    player = {};
    quickWeapons::tick(0.1);
    assert(quickRequest::cleanups == 4 && message == "加载或切换角色。");
    confirm(nullptr);
    assert(quickRequest::writes == 4);
    player = {11, 22};
    confirm(nullptr);
    quickWeapons::shutdown();
    quickWeapons::shutdown();
    assert(quickRequest::cleanups == 5);
    std::puts("Weapon picker, inventory readback, duplicate, timeout, transition, queue and shutdown checks passed.");
}
