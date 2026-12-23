#include <cassert>
#include <limits>
#include "../../trainer/quick-tools.cpp"

namespace {
KeroPadStateV1 pad{};
uint32_t menu = 0;
KeroseneApiV1 api{};
void frames(int count = 20, double dt = .04) {
    while (count--) padSprint::update(&api, dt);
}
void center() {
    pad.left_x = pad.left_y = 0;
    frames(2);
    pad.left_y = 1.f;
}
}

int main() {
    using namespace sprintWorld;
    api.size = sizeof api;
    api.get_state = [](void*) { return menu; };
    api.pad_state = [](void*, KeroPadStateV1* out) -> int32_t {
        assert(out->size == sizeof(*out));
        *out = pad;
        return KEROSENE_OK;
    };
    pad.connected = 1;
    padSprint::configure(&api, false);
    center(); frames();
    assert(!requests);
    padSprint::configure(&api, true);
    frames(); // The game regained focus while the stick was already held.
    assert(!requests);
    center(); frames(1, .1); frames(1, .025); // Slow frame before the rising edge.
    assert(!requests);
    pad.left_y = .65f; frames(1); pad.left_y = 1; frames(1, .1); frames(1, .025);
    assert(!requests); // Dropping below the activation threshold resets the hold.
    for (int fps : {10, 15, 20, 30, 60, 120, 240}) {
        center();
        const double dt = 1. / fps;
        frames(1, dt);
        int intervals = 0;
        while (!requests && intervals < fps) {
            frames(1, dt);
            ++intervals;
        }
        assert(requests == 1 && intervals * dt >= .12 - 1e-8 && intervals * dt <= .12 + dt + 1e-8);
        frames(6, 0); frames();
        assert(requests == 1); // Paused ticks cannot extend or repeat a pulse.
        requests = 0;
    }
    center(); pad.left_y = .55f; frames();
    pad.left_y = 1; frames(2);
    assert(!requests);
    frames(30);
    assert(requests > 0 && requests <= 5);
    requests = 0;
    pad.left_y = .65f; frames(); pad.left_y = 1; frames();
    assert(!requests);
    center(); pad.left_y = .75f; vertical = -.78f; frames();
    assert(requests > 0);
    requests = 0;
    center(); pad.left_x = .68f; pad.left_y = .68f;
    horizontal = .70f; vertical = -.70f;
    frames(16, 1./120.);
    assert(requests > 0);
    requests = 0;
    horizontal = 0; vertical = -1;
    for (bool* lock : {&world::inVehicle, &world::switchingCharacter, &world::fadedOut, &world::dead,
                       &airborne, &fighting, &swimming, &crouching, &sprinting, &blockedInput}) {
        center(); *lock = true; frames(); *lock = false; frames();
        assert(!requests);
    }
    for (auto bit : {KEROSENE_PAD_L3, KEROSENE_PAD_A, KEROSENE_PAD_LB, KEROSENE_PAD_RB}) {
        center(); pad.buttons = bit; frames(); pad.buttons = 0; frames();
        assert(!requests);
    }
    for (float* trigger : {&pad.left_trigger, &pad.right_trigger}) {
        center(); *trigger = .5f; frames(); *trigger = 0; frames();
        assert(!requests);
    }
    center(); pad.connected = 0; frames(); pad.connected = 1; frames();
    center(); gameplay = false; frames(); gameplay = true; frames();
    center(); menu = KEROSENE_STATE_MENU_OPEN; frames(); menu = 0; frames();
    center(); vertical = 1; frames(); vertical = -1; frames();
    center(); world::speed = 0; frames(); world::speed = 4; frames();
    center(); frames(1, .7); frames();
    center(); pad.left_y = std::numeric_limits<float>::quiet_NaN(); frames();
    assert(!requests);
    center(); frames(4); sprinting = true; frames(); sprinting = false; frames();
    assert(requests == 1);
    // Switch back to native click in the middle of a gesture. No stale pulse
    // should be sent on disable or after a restart with a fully tilted stick.
    center(); frames(2);
    padSprint::configure(&api, false);
    frames(); center(); frames();
    assert(requests == 1);
    padSprint::configure(&api, true);
    frames();
    assert(requests == 1);
    center(); frames(4);
    assert(requests == 2);
    padSprint::configure(nullptr, false);
    center(); frames(); assert(requests == 2);
    std::puts("Controller sprint dwell at 10-240 FPS, hitches, pause, direction, single pulse, release, manual overrides, input and scene guards passed.");
}
