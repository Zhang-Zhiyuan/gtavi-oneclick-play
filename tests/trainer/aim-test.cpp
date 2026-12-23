#include <cassert>
#include <limits>
#include "../../trainer/quick-tools.cpp"

int main() {
    using namespace aimWorld;
    using aimFollow::Part;
    static uint32_t menu = 0;
    static KeroPadStateV1 pad{};
    KeroseneApiV1 api{};
    api.size = sizeof api;
    api.get_state = [](void*) { return menu; };
    api.pad_state = [](void*, KeroPadStateV1* out) -> int32_t {
        assert(out->size == sizeof(*out));
        *out = pad;
        return KEROSENE_OK;
    };
    ULONGLONG now = 1000;
    auto frame = [&](double dt = .032, unsigned elapsedMs = 32) {
        inputs = probes = 0;
        nextX = nextY = 0;
        now += elapsedMs;
        aimFollow::update(&api, dt, now);
        assert(!sprintWorld::requests);
        assert(probes <= 1 && inputs <= 2);
        assert(std::hypot(nextX, nextY) <= .650001f);
        return inputs;
    };
    aiming = true;
    assert(!frame() && !probes);
    aimFollow::configure(Part::head);
    inputX = .8f; // Still moving the stick to find a target.
    assert(!frame());
    inputX = 0;
    assert(frame() == 2 && nextX > 0 && nextY < 0);
    lock = false;
    inputX = nextX; inputY = nextY;
    assert(frame() == 2); // Own previous frame, keep the same target.
    inputX = -.8f;
    assert(!frame());
    inputX = inputY = 0;
    freeAim = true;
    assert(!frame(.25) && !frame()); // Manual takeover survives stutters.
    aiming = false; assert(!frame()); aiming = true;
    assert(frame() == 2);
    pad.connected = 1; pad.right_y = .7f;
    assert(!frame()); pad.right_y = 0; assert(!frame());
    aiming = false; assert(!frame()); aiming = true;
    aimFollow::configure(Part::chest);
    assert(frame() == 2 && nextY > 0);
    // The SDK reports only 100 ms for the 687 ms gap recorded in a live trial.
    freeAim = false;
    assert(frame(.1, 100)); // ordinary 10 fps
    assert(!frame(.1, 687) && !probes && !aimFollow::motion.target.valid());
    assert(!frame() && !probes); // an old target cannot carry across the gap
    freeAim = true;
    assert(frame() && nextX > 0);
    pad.right_x = .6f;
    assert(!frame(.1, 687)); // manual takeover on the first resumed frame
    pad.right_x = 0;
    assert(!frame() && !probes);
    aiming = false; assert(!frame()); aiming = true;
    assert(frame());
    lock = true;
    locked = {3,1}; assert(frame() && nextX < 0); // new game lock inside the cone
    locked = {1,0}; assert(!frame() && !probes); // never pull past a non-enemy
    locked = {3,0}; assert(frame() && nextX > 0);
    lock = false;
    cover = true; assert(!frame() && probes == 1); cover = false;
    freeAim = false; assert(!frame()); freeAim = true;
    status = 1; assert(!frame()); status = 2;
    menu = KEROSENE_STATE_MENU_OPEN; assert(!frame()); menu = 0;
    for (bool* flag : { &gun, &human, &enemy, &bone, &aimed, &world::inStory, &sprintWorld::gameplay }) {
        assert(frame()); *flag = false; assert(!frame()); *flag = true;
    }
    for (bool* flag : { &player, &world::inVehicle, &world::fadedOut, &world::dead,
                        &world::switchingCharacter, &sprintWorld::fighting, &sprintWorld::airborne }) {
        assert(frame()); *flag = true; assert(!frame()); *flag = false;
    }
    assert(!frame(0) && !frame(.2) && !frame(std::numeric_limits<double>::quiet_NaN()));
    joint.y = 101; assert(!frame() && !probes);
    joint.y = 1; assert(!frame());
    joint.y = 10; joint.x = -4; assert(!frame());
    joint.x = std::numeric_limits<float>::quiet_NaN(); assert(!frame());
    joint.x = 0; joint.z = .2f; assert(!frame() && probes == 1); // Centered.
    joint.x = .02f; assert(!frame()); // gentle sway stays quiet
    joint.x = .03f; assert(frame() == 1 && nextX > 0);
    joint.x = .02f; assert(frame() == 1 && nextX > 0);
    joint.x = -.02f; assert(!frame()); // no tiny reversal
    joint.x = 1.f; joint.z = 1.2f;
    assert(frame() == 2 && nextX > 0 && nextY < 0);
    assert(std::fabs(std::hypot(nextX, nextY) - .65f) < .00001f);
    pad.right_x = std::numeric_limits<float>::quiet_NaN();
    assert(!frame() && !probes); pad.right_x = 0;
    aiming = false; assert(!frame()); aiming = true;
    joint.x = -1; joint.z = .5f;
    for (int fps : {10, 15, 30, 60, 120, 240})
        assert(frame(1. / fps) == 2 && nextX < 0 && nextY < 0);
    aimFollow::Error err;
    assert(aimFollow::errorTo({}, {0,0,3.14f,0}, {.01f,-9,0,0}, err) && std::abs(err.right) < .005f);
    aimFollow::configure(Part::off);
    assert(!frame() && !probes);
    std::puts("Aim follow checks passed");
}
