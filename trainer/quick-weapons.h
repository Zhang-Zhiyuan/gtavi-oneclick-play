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

void notifyWeapon(const Weapon& weapon, const char* format) {
    char message[192];
    std::snprintf(message, sizeof(message), format, weapon.label);
    notice(message);
}
void choose(void*, int32_t index) {
    if (index >= 0 && index < count) selected = index;
}
// The release build handles grants in Favorites / Weapons. Query only the
// player's actual inventory here and never submit a developer command file.
void check(void*) {
    Ped player = currentPlayer();
    if (!player.valid()) return;
    const Weapon& weapon = catalog[selected];
    if (!WEAPON::IS_WEAPON_VALID(weapon.hash)) return notifyWeapon(weapon, "当前游戏版本无法识别 %s。");
    // A locker record alone does not mean the weapon is available on the wheel.
    // A missing inventory handle does not establish that the character has none.
    if (WEAPON::IS_PED_CARRYING_WEAPON(player, weapon.hash))
        return notifyWeapon(weapon, "当前角色正随身携带 %s。");
    if (WEAPON::HAS_PED_GOT_WEAPON(player, weapon.hash, 0, FALSE))
        return notifyWeapon(weapon, "当前角色已拥有 %s，未确认随身携带。");
    const int inventory = INVENTORY::_INVENTORY_GET_INVENTORY_ID_FROM_PED(player);
    const int count = inventory == 0 || inventory == -1 ? -1 :
        INVENTORY::_INVENTORY_GET_INVENTORY_ITEM_COUNT_WITH_ITEMID(inventory, weapon.hash, FALSE);
    if (count < 0) return notifyWeapon(weapon, "随身未查到 %s，暂时无法确认库存。请稍后重试。");
    if (count > 0) return notifyWeapon(weapon, "库存中有 %s 的记录，未确认随身携带。请先检查武器轮盘。");
    notifyWeapon(weapon, "未查到 %s。可到「武器 → 发放武器」领取，枪位满时可能替换原枪。");
}
bool addControls(const KeroseneApiV1* api, KeroMenu page) {
    selected = 0;
    const char* labels[count];
    for (int i = 0; i < count; ++i) labels[i] = catalog[i].label;
    return api->add_list(api->context, page, "武器", "左右选择要核对的枪。", labels, count, selected, choose, nullptr) &&
        api->add_action(api->context, page, "检查武器库存", "常用枪可在「收藏夹 → 武器」领取。枪位满时可能替换原枪。", check, nullptr);
}
}
