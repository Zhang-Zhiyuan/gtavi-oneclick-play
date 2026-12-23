#include "kerosene_addon.h"
#include "natives.h"
#include <cstdio>
#include <cmath>
#include <cwchar>
#include <windows.h>

namespace {
const KeroseneApiV1* host = nullptr;
constexpr uint32_t supportedBuild = 1794606036; // Xbox Series 1.0.2.1, the SDK's build.
struct ClockTime {
    int hour, minute, second;
    bool valid() const { return hour >= 0 && hour < 24 && minute >= 0 && minute < 60 && second >= 0 && second < 60; }
    int seconds() const { return (hour * 60 + minute) * 60 + second; }
};
ClockTime previousTime{};
bool canRestoreTime = false;

void notice(const char* text) { host->notify(host->context, text); }
Ped currentPlayer() {
    // A live ped can remain valid while the game is loading or switching characters.
    if (CAM::IS_SCREEN_FADED_OUT() || STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS()) {
        notice("请等待加载或角色切换完成后再使用快捷工具。");
        return {};
    }
    Ped p = PLAYER::PLAYER_PED_ID();
    if (p.valid() && ENTITY::DOES_ENTITY_EXIST(p) && !ENTITY::IS_ENTITY_DEAD(p)) return p;
    notice("请先进入故事模式并取得角色控制权。");
    return {};
}
#include "quick-weapons.h"
#include "quick-vehicles.h"
#include "quick-sprint.h"
#include "quick-aim.h"

Vehicle currentVehicle(Ped p) {
    // The game can return the previous vehicle's valid handle after the player gets out.
    if (!PED::IS_PED_IN_ANY_VEHICLE(p, FALSE, FALSE, FALSE)) return {};
    Vehicle v = PED::GET_VEHICLE_PED_IS_USING(p, FALSE);
    return v.valid() && ENTITY::DOES_ENTITY_EXIST(v) ? v : Vehicle{};
}
bool restoreVitals(Ped p) {
    int maximum = ENTITY::GET_ENTITY_MAX_HEALTH(p, FALSE);
    if (maximum > 0) ENTITY::SET_ENTITY_HEALTH(p, maximum, Entity{}, FALSE, FALSE);
    PED::_RESTORE_PED_STAMINA(p, 100.f);
    for (int i = 0; i < 6; ++i) {
        float value = PED::VI_GET_PED_VITAL_MAX(p, i);
        if (value > 0) PED::VI_SET_PED_VITAL(p, value, i);
    }
    return maximum > 0 && ENTITY::GET_ENTITY_HEALTH(p) >= maximum;
}
struct RepairCheck {
    Ped player{};
    Vehicle vehicle{};
    double elapsed = 0;
};
RepairCheck repair;
void service(Ped p, Vehicle v) {
    VEHICLE::SET_VEHICLE_FIXED(v);
    VEHICLE::SET_VEHICLE_ENGINE_HEALTH(v, 1000.f);
    VEHICLE::SET_VEHICLE_BODY_HEALTH(v, 1000.f);
    VEHICLE::SET_VEHICLE_PETROL_TANK_HEALTH(v, 1000.f);
    for (int tyre = 0; tyre < 8; ++tyre) VEHICLE::SET_VEHICLE_TYRE_FIXED(v, tyre);
    VEHICLE::SET_VEHICLE_DIRT_LEVEL(v, 0.f);
    repair = {p, v, 0};
}
void checkRepair(double dt) {
    if (!repair.vehicle.valid()) return;
    if (CAM::IS_SCREEN_FADED_OUT() || STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS() ||
        !(PLAYER::PLAYER_PED_ID() == repair.player) || !ENTITY::DOES_ENTITY_EXIST(repair.player) ||
        ENTITY::IS_ENTITY_DEAD(repair.player) || !(currentVehicle(repair.player) == repair.vehicle)) {
        repair = {};
        return;
    }
    // On 1.0.2.1 the setters take 1000 but the getters return 1.0 at full
    // health. They can still report the old damage on the frame of the repair.
    repair.elapsed += dt;
    if (repair.elapsed < .25) return;
    const Vehicle v = repair.vehicle;
    auto full = [](float value) { return std::isfinite(value) && value >= .999f; };
    bool ok = full(VEHICLE::GET_VEHICLE_ENGINE_HEALTH(v)) && full(VEHICLE::GET_VEHICLE_BODY_HEALTH(v)) &&
        full(VEHICLE::GET_VEHICLE_PETROL_TANK_HEALTH(v));
    for (int i = 0; ok && i < 8; ++i) ok = !VEHICLE::IS_VEHICLE_TYRE_BURST(v, i, FALSE);
    if (!ok && repair.elapsed < 1.25) return;
    repair = {};
    notice(ok ? "座驾检修完成，引擎、车身、油箱和轮胎状态正常。" :
        "已执行检修，暂未确认座驾完全修复。请停车后检查。");
}
void tripPrep(void*) {
    Ped p = currentPlayer();
    if (!p.valid()) return;
    bool healthRestored = restoreVitals(p);
    Vehicle v = currentVehicle(p);
    if (v.valid()) service(p, v);
    if (!healthRestored)
        return notice(v.valid() ? "已补充耐力，正在检修座驾。生命值暂未恢复到上限。" : "已补充耐力，生命值暂未恢复到上限。");
    notice(v.valid() ? "角色生命和耐力已恢复，正在检修座驾。" : "角色生命和耐力已恢复。");
}
void clearWanted(void*) {
    Ped p = currentPlayer();
    if (!p.valid()) return;
    if (PLAYER::GET_PLAYER_WANTED_LEVEL(p) == 0) return notice("当前没有通缉。");
    PLAYER::CLEAR_PLAYER_WANTED_LEVEL(p);
    notice(PLAYER::GET_PLAYER_WANTED_LEVEL(p) == 0 ? "已清除当前通缉。" : "已请求清除通缉，游戏当前仍显示通缉星级。");
}
void serviceCar(void*) {
    Ped p = currentPlayer();
    if (!p.valid()) return;
    Vehicle v = currentVehicle(p);
    if (!v.valid()) return notice("请先坐进需要检修的载具。");
    service(p, v);
    notice("正在检修座驾并清洗车身。");
}
void rightCar(void*) {
    Ped p = currentPlayer();
    if (!p.valid()) return;
    Vehicle v = currentVehicle(p);
    if (!v.valid()) return notice("请先坐进需要扶正的载具。");
    Vector3 angle = ENTITY::GET_ENTITY_ROTATION(v, 2);
    VEHICLE::SET_VEHICLE_FORWARD_SPEED(v, 0.f, FALSE);
    ENTITY::SET_ENTITY_VELOCITY(v, Vector3{});
    ENTITY::SET_ENTITY_ANGULAR_VELOCITY(v, Vector3{});
    ENTITY::SET_ENTITY_ROTATION(v, Vector3{0, 0, angle.z, 0}, 2, TRUE);
    notice("载具已停稳并扶正。");
}
ClockTime readClock() { return {CLOCK::GET_CLOCK_HOURS(), CLOCK::GET_CLOCK_MINUTES(), CLOCK::GET_CLOCK_SECONDS()}; }
bool applyClock(ClockTime target) {
    CLOCK::SET_CLOCK_TIME(target.hour, target.minute, target.second, FALSE);
    ClockTime actual = readClock();
    // A running clock may tick during readback, including across midnight.
    return actual.valid() && (actual.seconds() - target.seconds() + 86400) % 86400 <= 2;
}
void setHour(void* user) {
    if (!currentPlayer().valid()) return;
    ClockTime before = readClock();
    if (!before.valid()) return notice("未能读取游戏时钟。");
    const int hour = *static_cast<const int*>(user);
    if (!applyClock({hour, 0, 0})) return notice("游戏没有应用所选时段，请稍后重试。");
    if (!canRestoreTime) { previousTime = before; canRestoreTime = true; }
    char message[100];
    std::snprintf(message, sizeof(message), "游戏时间已设为 %02d:00。", hour);
    notice(message);
}
void restoreTime(void*) {
    if (!canRestoreTime) return notice("本次游玩尚未使用快捷工具调整时间。");
    if (!currentPlayer().valid()) return;
    if (!applyClock(previousTime)) return notice("游戏暂未还原时间，原时刻已保留，可再次尝试。");
    canRestoreTime = false;
    notice("已还原首次使用时间预设前的时刻。");
}
struct Tool { const char* label; const char* detail; KeroActionFn apply; void* arg; };
int hours[] = {7, 12, 19, 0};
const Tool tools[] = {
    {"出行整备", "恢复生命、耐力和体能状态，乘车时一并检修和清洗座驾。", tripPrep, nullptr},
    {"清除当前通缉", "清除本次通缉。任务或其他通缉选项仍可再次设置星级。", clearWanted, nullptr},
    {"检修并清洗座驾", "修复当前载具的引擎、车身、油箱和轮胎，并清洗车身。", serviceCar, nullptr},
    {"停车并扶正座驾", "将当前载具停下，保留朝向并将车身扶正。", rightCar, nullptr},
    {"清晨 07:00", "将游戏时钟设为清晨。", setHour, &hours[0]},
    {"正午 12:00", "将游戏时钟设为正午。", setHour, &hours[1]},
    {"日落 19:00", "将游戏时钟设为日落。", setHour, &hours[2]},
    {"午夜 00:00", "将游戏时钟设为午夜。", setHour, &hours[3]},
    {"还原调整前的时间", "恢复首次使用时间预设之前的时、分、秒。", restoreTime, nullptr}
};
struct ToolGroup { const Tool* first; int count; int selected; };
bool addPicker(const KeroseneApiV1* api, KeroMenu page, ToolGroup& group, const char* label, const char* action) {
    const char* names[5]{};
    for (int i = 0; i < group.count; ++i) names[i] = group.first[i].label;
    group.selected = 0;
    auto choose = [](void* ptr, int32_t i) {
        auto& g = *static_cast<ToolGroup*>(ptr);
        if (i >= 0 && i < g.count) g.selected = i;
    };
    auto apply = [](void* ptr) {
        auto& g = *static_cast<ToolGroup*>(ptr);
        auto& t = g.first[g.selected];
        t.apply(t.arg);
    };
    return api->add_list(api->context, page, label, "左右选择。", names, group.count, 0, choose, &group) &&
        api->add_action(api->context, page, action, "执行上方所选项目。", apply, &group);
}
bool addExistingTools(const KeroseneApiV1* api, KeroMenu page) {
    KeroItem buttons[sizeof(tools) / sizeof(tools[0])]{};
    for (size_t i = 0; i < sizeof(tools) / sizeof(tools[0]); ++i) {
        auto& t = tools[i];
        buttons[i] = api->add_action(api->context, page, t.label, t.detail, t.apply, t.arg);
        if (buttons[i]) continue;
        // Even the host's minimum of one page and eight rows fits every operation.
        for (size_t j = 0; j < i; ++j) api->item_remove(api->context, buttons[j]);
        static ToolGroup care{tools, 4, 0}, time{tools + 4, 5, 0};
        return addPicker(api, page, care, "角色与座驾", "执行所选操作") &&
               addPicker(api, page, time, "时间", "应用所选时段");
    }
    return true;
}
void tick(void*, double dt) {
    if (!host) return;
    padSprint::update(host, dt);
    aimFollow::update(host, dt);
    checkRepair(dt);
    quickVehicles::tick(dt);
}
void menuEvent(void*, const KeroEventV1* event) {
    // The host can deliver a queued menu notification after shutdown.
    if (!host || !event) return;
    if (event->type == KEROSENE_EVENT_MENU_OPENED) host->log(host->context, 0, "In-game menu opened");
    if (event->type == KEROSENE_EVENT_MENU_CLOSED) host->log(host->context, 0, "In-game menu closed");
}
}

extern "C" KEROSENE_EXPORT int32_t KEROSENE_CALL kerosene_addon_info(KeroseneAddonInfoV1* info) {
    if (!info || info->size < sizeof(*info)) return KEROSENE_BAD_ARG;
    info->abi_major = KEROSENE_ADDON_ABI_MAJOR;
    info->abi_minor = KEROSENE_ADDON_ABI_MINOR;
    std::snprintf(info->id, sizeof(info->id), "gtavi.oneclick.quicktools");
    std::snprintf(info->name, sizeof(info->name), "一键玩快捷工具");
    std::snprintf(info->version, sizeof(info->version), "1.5.1");
    return KEROSENE_OK;
}

extern "C" KEROSENE_EXPORT int32_t KEROSENE_CALL kerosene_addon_init(const KeroseneApiV1* api) {
    if (!api || !KEROSENE_API_HAS(api, subscribe) || api->abi_major != KEROSENE_ADDON_ABI_MAJOR)
        return KEROSENE_UNSUPPORTED_ABI;
    if (api->game_build != supportedBuild) {
        api->log(api->context, 1, "Quick tools require Xbox Series 1.0.2.1");
        return KEROSENE_ERROR;
    }
    host = api;
    wchar_t requested[2]{};
    padSprint::configure(api, GetEnvironmentVariableW(L"GTAVI_ONECLICK_PAD_SPRINT", requested, 2) == 1 &&
        requested[0] == L'1');
    wchar_t part[8]{};
    DWORD n = GetEnvironmentVariableW(L"GTAVI_ONECLICK_AIM_FOLLOW", part, 8);
    aimFollow::configure(n == 4 && !std::wcscmp(part, L"head") ? aimFollow::Part::head :
        n == 5 && !std::wcscmp(part, L"chest") ? aimFollow::Part::chest : aimFollow::Part::off);
    canRestoreTime = false;
    repair = {};
    void* c = api->context;
    KeroMenu page = api->menu_create(c, "一键玩快捷工具");
    if (!page) return KEROSENE_ERROR;
    if (!quickWeapons::addControls(api, page) || !quickVehicles::addControls(api, page) ||
        !addExistingTools(api, page) || api->register_tick(c, tick, nullptr) != KEROSENE_OK) return KEROSENE_ERROR;
    api->subscribe(c, KEROSENE_EVENT_MENU_OPENED, menuEvent, nullptr);
    api->subscribe(c, KEROSENE_EVENT_MENU_CLOSED, menuEvent, nullptr);
    return KEROSENE_OK;
}

extern "C" KEROSENE_EXPORT void KEROSENE_CALL kerosene_addon_shutdown() {
    padSprint::configure(nullptr, false);
    aimFollow::configure(aimFollow::Part::off);
    repair = {};
    quickVehicles::shutdown();
    host = nullptr;
}
