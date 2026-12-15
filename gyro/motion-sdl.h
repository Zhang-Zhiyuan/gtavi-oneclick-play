// Modified SDL 3.4.20 integration for GTAVI OneClick. Included inside
// SDL_gamepad.c, under the same joystick lock as polling and axis reads.
static int OA_Sensor(SDL_Gamepad *pad, SDL_SensorType type)
{
    SDL_Joystick *j = pad->joystick;
    for (int i = 0; i < j->nsensors; ++i) {
        if (j->sensors[i].type == type &&
            (j->sensors[i].enabled || SDL_SetGamepadSensorEnabled(pad, type, true))) {
            return i + 1;
        }
    }
    return -1;
}

static void OA_Open(SDL_Gamepad *pad, bool gravity)
{
    // Sensor indices are per open joystick. Prefer a unified controller
    // sensor and never combine different halves of a detachable controller.
    const SDL_SensorType gyros[] = { SDL_SENSOR_GYRO, SDL_SENSOR_GYRO_R, SDL_SENSOR_GYRO_L };
    const SDL_SensorType accels[] = { SDL_SENSOR_ACCEL, SDL_SENSOR_ACCEL_R, SDL_SENSOR_ACCEL_L };
    for (int i = 0; i < 3; ++i) {
        pad->oa_gyro = OA_Sensor(pad, gyros[i]);
        if (pad->oa_gyro > 0) {
            pad->oa_accel = gravity ? OA_Sensor(pad, accels[i]) : -1;
            return;
        }
    }
}

// Opening sensors can transiently fail during pairing. Retry at most once
// per second for this pad. No repeated I/O for ordinary pads without an IMU.
static bool OA_Ready(SDL_Gamepad *pad, bool gravity)
{
    SDL_Joystick *j = pad->joystick;
    if (!j->attached) return false;
    if (pad->oa_gyro > 0 && pad->oa_gyro <= j->nsensors && j->sensors[pad->oa_gyro - 1].enabled) return true;
    Uint64 now = SDL_GetTicksNS();
    if (now >= pad->oa_retry) {
        pad->oa_retry = now + 1000000000ULL;
        OA_Open(pad, gravity);
        return pad->oa_gyro > 0;
    }
    return false;
}

static const float *OA_Gravity(SDL_Gamepad *pad, Uint64 now)
{
    if (pad->oa_accel < 1 || pad->oa_accel > pad->joystick->nsensors) return NULL;
    SDL_JoystickSensorInfo *a = &pad->joystick->sensors[pad->oa_accel - 1];
    if (!a->enabled || !a->oa_samples.time || now - a->oa_samples.time > 100000000ULL) return NULL;
    const float *v = OA_Average(&a->oa_samples);
    const float yz = v[1]*v[1] + v[2]*v[2], g2 = v[0]*v[0] + yz;
    return yz > 9.f && g2 >= 64.f && g2 <= 139.f ? v : NULL;
}

// A timestamp of zero means no complete sample was received.
__declspec(dllexport) int SDLCALL OneClick_ReadMotion(SDL_Gamepad *pad, Uint64 *time, float *gyro)
{
    int result = -1;
    SDL_LockJoysticks();
    CHECK_GAMEPAD_MAGIC(pad, -1);
    *time = 0;
    if (pad->joystick->attached) {
        result = 0;
        if (OA_Ready(pad, true)) {
            OASamples *g = &pad->joystick->sensors[pad->oa_gyro - 1].oa_samples;
            *time = g->time;
            SDL_memcpy(gyro, OA_Average(g), sizeof(g->value));
            result = OA_Gravity(pad, SDL_GetTicksNS()) ? 2 : 1;
        }
    }
    SDL_UnlockJoysticks();
    return result;
}

static OAGyroConfig OA_Config(const char *key)
{
    OAGyroConfig config = { 0 };
    int mode, gain, vertical, offset, damping, horizontal, flags;
    const char *raw = SDL_GetHint(key);
    if (raw && SDL_sscanf(raw, "%d,%d,%d,%d,%d,%d,%d", &mode, &gain, &vertical, &offset,
                          &damping, &horizontal, &flags) == 7 &&
        mode >= 1 && mode <= 3 && gain >= 50 && gain <= 200 && vertical >= 50 && vertical <= 150 &&
        offset >= 0 && offset <= 30 && damping >= 0 && damping <= 2 &&
        horizontal >= 0 && horizontal <= 2 && flags >= 0 && flags <= 3) {
        config.mode = mode;
        config.gain = gain * 0.01f;
        config.vertical = vertical * 0.01f;
        config.offset = offset * 0.01f;
        config.damping = damping;
        config.horizontal = horizontal;
        config.invert_x = (flags & 1) != 0;
        config.invert_y = (flags & 2) != 0;
    }
    return config;
}

// Common input and filtering path. The diagnostic gets a separate state
// that is never consulted by SDL_GetGamepadAxis.
static void OA_Step(SDL_Gamepad *pad, OAGyroState *state, const OAGyroConfig *config, bool foreground)
{
    OASamples *g = &pad->joystick->sensors[pad->oa_gyro - 1].oa_samples;
    bool paddle = false;
    if (config->mode == 3) {
        for (int i = SDL_GAMEPAD_BUTTON_RIGHT_PADDLE1; i <= SDL_GAMEPAD_BUTTON_LEFT_PADDLE2; ++i)
            paddle |= SDL_GetGamepadButton(pad, (SDL_GamepadButton)i);
    }
    const int lt = SDL_GetGamepadAxis(pad, SDL_GAMEPAD_AXIS_LEFT_TRIGGER);
    const Uint64 now = SDL_GetTicksNS();
    OA_Update(state, config, now, g->time, OA_Average(g), OA_Gravity(pad, now), lt, paddle, foreground);
}

__declspec(dllexport) int SDLCALL OneClick_TestMotion(SDL_Gamepad *pad, float *output)
{
    static OAGyroConfig test;
    int ready = 0;
    SDL_LockJoysticks();
    CHECK_GAMEPAD_MAGIC(pad, -1);
    output[0] = output[1] = 0;
    if (!test.mode) test = OA_Config("ONECLICK_GYRO_PROBE");
    if (test.mode && OA_Ready(pad, true)) {
        OA_Step(pad, &pad->oa_probe, &test, true);
        ready = pad->oa_probe.calibrated;
        output[0] = OA_Mix(0, pad->oa_probe.out[0]) / 32767.f;
        output[1] = OA_Mix(0, pad->oa_probe.out[1]) / 32767.f;
    } else {
        SDL_zero(pad->oa_probe);
    }
    SDL_UnlockJoysticks();
    return ready;
}

static void OA_Poll(void)
{
    static bool initialized;
    static OAGyroConfig config;
    SDL_LockJoysticks();
    if (!initialized) {
        config = OA_Config("ONECLICK_GYRO");
        initialized = true;
    }
    if (config.mode) {
        for (SDL_Gamepad *pad = SDL_gamepads; pad; pad = pad->next) {
            const int before = pad->oa_gyro;
            const bool enabled = OA_Ready(pad, config.horizontal == 0);
            if (before != pad->oa_gyro) {
                SDL_Log("OneClick gyro: gamepad %u, %s", pad->joystick->instance_id,
                    enabled ? "release LT and hold still to calibrate" : "sensor unavailable, stick only");
            }
            if (!enabled) {
                SDL_zero(pad->oa_state);
                continue;
            }
            DWORD pid = 0;
            HWND window = GetForegroundWindow();
            if (window) GetWindowThreadProcessId(window, &pid);
            const bool ready = pad->oa_state.calibrated;
            OA_Step(pad, &pad->oa_state, &config, pid == GetCurrentProcessId());
            if (!ready && pad->oa_state.calibrated) SDL_Log("OneClick gyro: gamepad %u ready", pad->joystick->instance_id);
        }
    }
    SDL_UnlockJoysticks();
}
