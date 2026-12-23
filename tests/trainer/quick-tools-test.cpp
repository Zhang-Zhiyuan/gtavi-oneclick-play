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
struct Picker { KeroIntFn choose; void* user; };
std::map<std::string, Picker> pickers;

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
    api.add_list = [](void*, KeroMenu, const char* label, const char*, const char* const*, uint32_t n, int32_t, KeroIntFn choose, void* user) -> KeroItem {
        if (rows.size() >= pageLimit) return 0;
        assert(n > 1 && choose);
        pickers[label] = {choose, user}; rows[++sequence] = label; return sequence;
    };
    api.register_tick = [](void*, KeroTickFn fn, void*) -> int32_t { assert(fn); return KEROSENE_OK; };
    api.post_job = [](void*, const char*, KeroJobFn, void*) -> int32_t { return KEROSENE_OK; };
    api.item_remove = [](void*, KeroItem item) -> int32_t { actions.erase(rows.at(item)); rows.erase(item); return KEROSENE_OK; };
    api.subscribe = [](void*, uint32_t type, KeroEventFn fn, void*) -> int32_t { events[type] = fn; return 1; };
    assert(kerosene_addon_init(&api) == KEROSENE_OK && pageTitle == info.name && actions.size() == 11 && rows.size() == 13);
    auto use = [](const char* key) { auto a = actions.at(key); a.call(a.user); };

    using namespace world;
    for (bool* transition : {&fadedOut, &switchingCharacter}) {
        *transition = true;
        inVehicle = true;
        for (const auto& entry : actions) use(entry.first.c_str());
        assert(health == 22 && stamina == 10 && wanted == 4 && clockWrites == 0 && fixes == 0 && speed == 40);
        *transition = false;
        inVehicle = false;
    }
    inStory = false;
    use("出行整备"); use("清除当前通缉"); use("清晨 07:00");
    assert(health == 22 && wanted == 4 && clockWrites == 0);
    inStory = true;
    dead = true; use("出行整备"); use("清除当前通缉"); use("正午 12:00");
    assert(health == 22 && wanted == 4 && clockWrites == 0); dead = false;
    use("出行整备");
    assert(health == 150 && stamina == 100 && fixes == 0);
    for (int i = 0; i < 6; ++i) assert(vitals[i] == 75.f + i);
    wantedLocked = true; use("清除当前通缉"); assert(wanted == 4 && lastNotice.find("仍显示") != std::string::npos);
    wantedLocked = false; use("清除当前通缉");
    assert(wanted == 0);
    use("清除当前通缉"); assert(lastNotice.find("没有通缉") != std::string::npos);
    use("检修并清洗座驾"); use("停车并扶正座驾");
    assert(fixes == 0 && speed == 40 && lastNotice.find("先坐进") != std::string::npos);
    // A dismounted player's last vehicle can still exist and be returned by the game.
    lastVehicleStillExists = true;
    use("出行整备"); use("检修并清洗座驾"); use("停车并扶正座驾");
    assert(fixes == 0 && speed == 40 && rotation.x == 20 && lastNotice.find("先坐进") != std::string::npos);
    health = 22; healthLocked = true; stamina = 0;
    use("出行整备");
    assert(health == 22 && stamina == 100 && lastNotice.find("生命值暂未恢复到上限") != std::string::npos);
    healthLocked = false; maxHealth = 0;
    use("出行整备");
    assert(health == 22 && lastNotice.find("生命值暂未恢复到上限") != std::string::npos);
    maxHealth = 150;
    inVehicle = true; use("出行整备"); use("检修并清洗座驾");
    assert(fixes == 2 && engine == 1000 && body == 1000 && tank == 1000 && dirt == 0);
    assert(tyres.size() == 8 && *tyres.begin() == 0 && *tyres.rbegin() == 7);
    engine = 750;
    tick(nullptr, .3);
    assert(repair.vehicle.valid() && lastNotice.find("正在检修") != std::string::npos);
    engine = 1000;
    tick(nullptr, .1);
    assert(!repair.vehicle.valid() && lastNotice.find("检修完成") != std::string::npos);
    use("检修并清洗座驾");
    burst = 2; tick(nullptr, 1.3); burst = -1;
    assert(!repair.vehicle.valid() && lastNotice.find("暂未确认") != std::string::npos);
    use("出行整备");
    tank = .5f; tick(nullptr, 1.3);
    assert(!repair.vehicle.valid() && lastNotice.find("暂未确认") != std::string::npos);
    use("检修并清洗座驾");
    inVehicle = false; lastNotice.clear(); tick(nullptr, .4);
    assert(!repair.vehicle.valid() && lastNotice.empty());
    inVehicle = true;
    use("停车并扶正座驾");
    assert(speed == 0 && rotation.x == 0 && rotation.y == 0 && rotation.z == 75);
    assert(velocity.x == 0 && velocity.y == 0 && velocity.z == 0 && spin.x == 0 && spin.y == 0 && spin.z == 0);
    use("还原调整前的时间"); assert(clockWrites == 0);
    hour = -1; use("日落 19:00"); assert(clockWrites == 0);
    hour = 16;
    clockLocked = true; use("午夜 00:00"); assert(hour == 16 && lastNotice.find("没有应用") != std::string::npos);
    use("还原调整前的时间"); assert(lastNotice.find("尚未使用") != std::string::npos); clockLocked = false;
    use("清晨 07:00"); assert(hour == 7 && minute == 0 && second == 0);
    use("正午 12:00"); assert(hour == 12);
    use("日落 19:00"); assert(hour == 19);
    use("午夜 00:00"); assert(hour == 0);
    switchingCharacter = true; use("还原调整前的时间"); assert(hour == 0 && clockWrites == 4);
    switchingCharacter = false;
    inStory = false; use("还原调整前的时间"); assert(clockWrites == 4);
    inStory = true; clockLocked = true; use("还原调整前的时间"); assert(hour == 0 && lastNotice.find("已保留") != std::string::npos);
    clockLocked = false; use("还原调整前的时间"); assert(hour == 16 && minute == 32 && second == 41);
    use("还原调整前的时间"); assert(clockWrites == 5);
    hour = 10; use("正午 12:00"); use("还原调整前的时间"); assert(hour == 10);
    KeroEventV1 e{};
    for (auto type : {KEROSENE_EVENT_MENU_OPENED, KEROSENE_EVENT_MENU_CLOSED}) {
        e.type = type; events.at(type)(nullptr, &e);
        assert(lastLog == (type == KEROSENE_EVENT_MENU_OPENED ? "In-game menu opened" : "In-game menu closed"));
    }
    events.at(KEROSENE_EVENT_MENU_OPENED)(nullptr, nullptr);
    assert(lastLog == "In-game menu closed");
    for (size_t limit = 8; limit <= 13; ++limit) {
        kerosene_addon_shutdown();
        lastLog.clear();
        for (auto type : {KEROSENE_EVENT_MENU_OPENED, KEROSENE_EVENT_MENU_CLOSED}) {
            e.type = type;
            events.at(type)(nullptr, &e);
        }
        assert(lastLog.empty());
        actions.clear(); rows.clear(); pickers.clear(); pageLimit = limit;
        assert(kerosene_addon_init(&api) == KEROSENE_OK && rows.size() <= limit);
        assert(actions.count("检查武器库存") && actions.count("生成所选载具") && pickers.count("武器") && pickers.count("车型"));
        if (limit < 13) {
            auto time = pickers.at("时间");
            time.choose(time.user, 2); use("应用所选时段"); assert(hour == 19);
            time.choose(time.user, 4); use("应用所选时段"); assert(hour == 10);
            auto care = pickers.at("角色与座驾");
            care.choose(care.user, 1); world::wanted = 3; use("执行所选操作"); assert(!world::wanted);
        } else assert(actions.size() == 11 && pickers.size() == 2);
    }
    kerosene_addon_shutdown();
    // Exercise the same environment read used by both engine workers on each launch.
    api.get_state = [](void*) -> uint32_t { return 0; };
    api.pad_state = [](void*, KeroPadStateV1*) -> int32_t { return KEROSENE_OK; };
    for (const wchar_t* request : {L"1", L"", L"1", L"0", L"10"}) {
        assert(SetEnvironmentVariableW(L"GTAVI_ONECLICK_PAD_SPRINT", *request ? request : nullptr));
        actions.clear(); rows.clear(); pickers.clear();
        assert(kerosene_addon_init(&api) == KEROSENE_OK);
        assert(padSprint::enabled == (std::wstring(request) == L"1"));
        kerosene_addon_shutdown();
        assert(!padSprint::enabled);
    }
    std::puts("Controller sprint on, native click, re-enable and invalid requests passed across add-on restarts.");
    std::puts("Story tools, weapon and vehicle controls, page limits 8-13, menu events and late callbacks after shutdown passed.");
}
