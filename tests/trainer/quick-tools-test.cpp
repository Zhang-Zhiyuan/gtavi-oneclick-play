#include <cassert>
#include <map>
#include <string>
#include "../../trainer/quick-tools.cpp"

struct Action { KeroActionFn call; void* user; };
std::map<std::string, Action> actions;
std::map<uint32_t, KeroEventFn> events;
std::string pageTitle, lastNotice, lastLog;
std::map<KeroItem, std::string> rows;
KeroItem sequence = 0;
size_t pageLimit = 128;
KeroIntFn picker = nullptr;

int main() {
    KeroseneAddonInfoV1 info{};
    assert(kerosene_addon_info(&info) == KEROSENE_BAD_ARG);
    info.size = sizeof(info);
    assert(kerosene_addon_info(&info) == KEROSENE_OK && std::string(info.id) == "gtavi.oneclick.quicktools");
    KeroseneApiV1 api{};
    api.size = sizeof(api);
    assert(kerosene_addon_init(&api) == KEROSENE_UNSUPPORTED_ABI);
    api.abi_major = KEROSENE_ADDON_ABI_MAJOR;
    api.log = [](void*, int32_t, const char* text) { lastLog = text; };
    api.notify = [](void*, const char* text) { lastNotice = text; };
    assert(kerosene_addon_init(&api) == KEROSENE_ERROR && actions.empty());
    api.game_build = 1794606036;
    api.menu_create = [](void*, const char* name) -> KeroMenu { pageTitle = name; return 1; };
    api.add_action = [](void*, KeroMenu menu, const char* label, const char*, KeroActionFn fn, void* user) -> KeroItem {
        if (rows.size() >= pageLimit) return 0;
        assert(menu == 1 && fn && actions.emplace(label, Action{fn, user}).second);
        rows[++sequence] = label; return sequence;
    };
    api.add_header = [](void*, KeroMenu, const char* label) -> KeroItem { rows[++sequence] = label; return sequence; };
    api.add_list = [](void*, KeroMenu, const char* label, const char*, const char* const*, uint32_t n, int32_t, KeroIntFn choose, void*) -> KeroItem {
        assert(n == 4 && rows.size() < pageLimit);
        picker = choose; rows[++sequence] = label; return sequence;
    };
    api.item_remove = [](void*, KeroItem item) -> int32_t { actions.erase(rows.at(item)); rows.erase(item); return KEROSENE_OK; };
    api.subscribe = [](void*, uint32_t type, KeroEventFn fn, void*) -> int32_t { events[type] = fn; return 1; };
    assert(kerosene_addon_init(&api) == KEROSENE_OK && pageTitle == info.name && actions.size() == 9);
    auto use = [](const char* key) { auto a = actions.at(key); a.call(a.user); };

    using namespace world;
    inStory = false;
    use("出行整备"); use("清除当前通缉"); use("清晨 07:00");
    assert(health == 22 && wanted == 4 && clockWrites == 0);
    inStory = true;
    use("出行整备");
    assert(health == 150 && stamina == 100 && fixes == 0);
    for (int i = 0; i < 6; ++i) assert(vitals[i] == 75.f + i);
    use("清除当前通缉");
    assert(wanted == 0);
    use("检修并清洗座驾"); use("停车并扶正座驾");
    assert(fixes == 0 && speed == 40 && lastNotice.find("先坐进") != std::string::npos);
    inVehicle = true; use("出行整备"); use("检修并清洗座驾");
    assert(fixes == 2 && engine == 1000 && body == 1000 && tank == 1000 && dirt == 0);
    assert(tyres.size() == 8 && *tyres.begin() == 0 && *tyres.rbegin() == 7);
    use("停车并扶正座驾");
    assert(speed == 0 && rotation.x == 0 && rotation.y == 0 && rotation.z == 75);
    use("还原调整前的时间"); assert(clockWrites == 0);
    hour = -1; use("日落 19:00"); assert(clockWrites == 0);
    hour = 16;
    use("清晨 07:00"); assert(hour == 7 && minute == 0 && second == 0);
    use("正午 12:00"); assert(hour == 12);
    use("日落 19:00"); assert(hour == 19);
    use("午夜 00:00"); assert(hour == 0);
    inStory = false; use("还原调整前的时间"); assert(clockWrites == 4);
    inStory = true; use("还原调整前的时间"); assert(hour == 16 && minute == 32 && second == 41);
    use("还原调整前的时间"); assert(clockWrites == 5);
    hour = 10; use("正午 12:00"); use("还原调整前的时间"); assert(hour == 10);
    KeroEventV1 e{};
    for (auto type : {KEROSENE_EVENT_MENU_OPENED, KEROSENE_EVENT_MENU_CLOSED}) {
        e.type = type; events.at(type)(nullptr, &e);
        assert(lastLog == (type == KEROSENE_EVENT_MENU_OPENED ? "In-game menu opened" : "In-game menu closed"));
    }
    for (size_t limit : {8, 9}) {
        actions.clear(); rows.clear(); pageLimit = limit;
        assert(kerosene_addon_init(&api) == KEROSENE_OK && rows.size() <= pageLimit && picker);
        picker(nullptr, 2); use("应用所选时段"); assert(hour == 19);
        use("还原调整前的时间"); assert(hour == 10);
    }
    std::puts("All nine menu actions, vehicle and player guards, time restoration, and menu events passed.");
}
