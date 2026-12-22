#include "kerosene_addon.h"
#include "natives.h"
#include "vehicles-natives.h"
#include <cassert>
#include <cmath>
#include <cstdio>
#include <limits>
#include <string>

namespace {
std::string lastNotice;
int submitted = 0;
bool acceptJob = true;
KeroJobFn queued = nullptr;
void* queuedArg = nullptr;
void notice(const char* text) { lastNotice = text; }
Ped currentPlayer() {
    return world::inStory && !world::switchingCharacter && !world::fadedOut && !world::dead
        ? PLAYER::PLAYER_PED_ID() : Ped{};
}
#include "../../trainer/quick-vehicles.h"

void run() {
    const auto fn = queued;
    void* arg = queuedArg;
    queued = nullptr;
    assert(fn);
    fn(arg);
}
}

int main() {
    using namespace quickVehicles;
    using namespace vehicleWorld;
    KeroseneApiV1 mock{};
    mock.log = [](void*, int32_t, const char*) {};
    mock.post_job = [](void*, const char*, KeroJobFn fn, void* arg) -> int32_t {
        ++submitted;
        if (!acceptJob) return KEROSENE_QUEUE_FULL;
        queued = fn; queuedArg = arg; return KEROSENE_OK;
    };
    api = &mock;
    Vector3 spot{};
    blockedPositions = 4;
    assert(findSpace(PLAYER::PLAYER_PED_ID(), spot) && spot.x == 17 && spot.y == 16);
    waterKnown = true; waterHeight = 1.5f;
    assert(!findSpace(PLAYER::PLAYER_PED_ID(), spot));
    highWaterOnly = true;
    assert(!findSpace(PLAYER::PLAYER_PED_ID(), spot));
    waterHeight = .5f; // A bridge over water remains a valid surface.
    assert(findSpace(PLAYER::PLAYER_PED_ID(), spot));
    waterHeight = std::numeric_limits<float>::quiet_NaN();
    assert(!findSpace(PLAYER::PLAYER_PED_ID(), spot));
    waterKnown = highWaterOnly = false;
    world::lastVehicleStillExists = true;
    world::switchingCharacter = true;
    spawn(nullptr);
    assert(!queued);
    world::switchingCharacter = false;
    acceptJob = false; spawn(nullptr); acceptJob = true;
    assert(submitted == 1 && !pending && lastNotice.find("队列") != std::string::npos);
    choose(nullptr, modelCount);
    spawn(nullptr); choose(nullptr, modelCount-1); spawn(nullptr);
    assert(submitted == 2 && pending == &models[0]);
    readyAfter = 2;
    duringCreate = []{ tick(30.); assert(pending); spawn(nullptr); };
    run(); duringCreate = nullptr;
    assert(waits == 2 && loads == 1 && releases == 1 && creates == 1 && submitted == 2 && visible == 1);
    assert(!pending && createdKey == models[0].key && lastNotice.find("Banshee") != std::string::npos);
    const Vector3 first = vehiclePosition;
    spawn(nullptr); run();
    assert(createdKey == models[modelCount-1].key && distanceSquared(first, vehiclePosition) > 16.f);
    assert(lastNotice.find("摩托车") != std::string::npos);
    occupied = true; spawn(nullptr); run(); occupied = false;
    assert(creates == 2 && lastNotice.find("空间不足") != std::string::npos);
    ground = 1000; spawn(nullptr); run(); ground = 1.f;
    assert(creates == 2);
    groundKnown = false; spawn(nullptr); run(); groundKnown = true;
    assert(!pending && creates == 2 && loads == releases && lastNotice.find("平地") != std::string::npos);
    ground = std::numeric_limits<float>::quiet_NaN(); spawn(nullptr); run(); ground = 1.f;
    assert(!pending && creates == 2);
    heading = std::numeric_limits<float>::quiet_NaN(); spawn(nullptr); run(); heading = 1.25f;
    assert(!pending && creates == 2 && lastNotice.find("朝向") != std::string::npos);
    playerPosition.x = std::numeric_limits<float>::infinity(); spawn(nullptr); run(); playerPosition.x = 10;
    assert(creates == 2);
    spawn(nullptr); tick(16);
    assert(!pending && lastNotice.find("超时") != std::string::npos);
    run(); assert(creates == 2);
    readyAfter = waits + 101; spawn(nullptr); run();
    assert(!pending && creates == 2 && lastNotice.find("加载超时") != std::string::npos);
    readyAfter = waits + 10;
    onWait = []{ world::fadedOut = true; }; spawn(nullptr); run();
    assert(!pending && creates == 2 && lastNotice.find("取消") != std::string::npos);
    world::fadedOut = false; onWait = nullptr; readyAfter = 0;
    wrongModel = true; spawn(nullptr); run(); wrongModel = false;
    assert(!pending && visible == 2 && lastNotice.find("未确认") != std::string::npos);
    sdkAccepts = false; spawn(nullptr); run(); sdkAccepts = true;
    assert(!pending && visible == 2 && lastNotice.find("未确认") != std::string::npos);
    highProbeOnly = true; spawn(nullptr); run(); highProbeOnly = false;
    assert(!pending && visible == 3 && creates == 5 && std::fabs(vehiclePosition.z - 1.8f) < .001f);
    duringCreate = []{ world::switchingCharacter = true; };
    spawn(nullptr); run(); duringCreate = nullptr; world::switchingCharacter = false;
    assert(!pending && visible == 3 && lastNotice.find("角色已切换") != std::string::npos);
    spawn(nullptr); shutdown(); run();
    assert(!pending && !lastSpawn.valid() && loads == releases && creates == 6);
    std::puts("Vehicle selection, async SDK spawning, model identity/release, placement, duplicate requests, transition and timeout passed.");
}
