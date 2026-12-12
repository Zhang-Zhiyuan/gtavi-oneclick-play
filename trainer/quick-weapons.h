#pragma once

namespace quickWeapons {
struct Weapon { uint32_t hash; const char* label; };
// Weapon item IDs from the supported build's table. Some text/description IDs have similar names.
constexpr Weapon catalog[] = {
    {0xB46F4EFEu, "Girardi ES18 手枪"},
    {0x5875B5DCu, "Klose K17 手枪"},
    {0x2E40179Cu, "Girardi AZ1200 霰弹枪"},
    {0x9B877501u, "Vom Feuer VF5 冲锋枪"},
    {0x5DD5E66Du, "Kozlov KZ-59 步枪"},
    {0xF6F083A9u, "Fairview FF-50 狙击步枪"}
};
constexpr int count = sizeof(catalog) / sizeof(catalog[0]);
int selected = 0;
struct Request {
    Ped player{};
    const Weapon* weapon = nullptr;
    double elapsed = 0;
};
Request pending;

bool owned(Ped player, uint32_t hash) {
    if (WEAPON::IS_PED_CARRYING_WEAPON(player, hash) || WEAPON::HAS_PED_GOT_WEAPON(player, hash, 0, FALSE)) return true;
    int inventory = INVENTORY::_INVENTORY_GET_INVENTORY_ID_FROM_PED(player);
    return inventory != 0 && inventory != -1 &&
        INVENTORY::_INVENTORY_GET_INVENTORY_ITEM_COUNT_WITH_ITEMID(inventory, hash, FALSE) > 0;
}
void notifyWeapon(const Weapon& weapon, const char* format) {
    char message[192];
    std::snprintf(message, sizeof(message), format, weapon.label);
    notice(message);
}
void choose(void*, int32_t index) {
    if (index >= 0 && index < count) selected = index;
}
void give(void*) {
    if (pending.weapon) return notice("上一把枪还在发放，请稍候。");
    Ped player = currentPlayer();
    if (!player.valid()) return;
    const Weapon& weapon = catalog[selected];
    if (!WEAPON::IS_WEAPON_VALID(weapon.hash)) return notifyWeapon(weapon, "当前游戏版本无法发放 %s。");
    if (owned(player, weapon.hash)) return notifyWeapon(weapon, "当前角色已拥有 %s。");
    if (!quickRequest::weapon(weapon.hash)) return;
    pending = {player, &weapon, 0};
    notifyWeapon(weapon, "已申请领取 %s，正在核对库存。");
}
void shutdown() {
    if (pending.weapon) quickRequest::finishWeapon();
    pending = {};
}
void tick(double dt) {
    if (!pending.weapon) return;
    const Weapon& weapon = *pending.weapon;
    Ped player = currentPlayer();
    if (player != pending.player) {
        shutdown();
        if (player.valid()) notice("角色已切换。请在原角色的库存中核对本次领取。");
        return;
    }
    if (owned(player, weapon.hash)) {
        shutdown();
        return notifyWeapon(weapon, "已确认当前角色拥有 %s，可在武器栏或库存中查看。");
    }
    pending.elapsed += dt;
    if (pending.elapsed >= 8.0) {
        shutdown();
        notifyWeapon(weapon, "尚未在库存中确认 %s。请检查该类枪位是否已满。");
    }
}
bool addControls(const KeroseneApiV1* api, KeroMenu page) {
    selected = 0;
    const char* labels[count];
    for (int i = 0; i < count; ++i) labels[i] = catalog[i].label;
    return api->add_list(api->context, page, "武器", "左右选择要领取的枪。", labels, count, selected, choose, nullptr) &&
        api->add_action(api->context, page, "领取所选武器", "发给当前角色，保留已经携带的武器。", give, nullptr);
}
}
