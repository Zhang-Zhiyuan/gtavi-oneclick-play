// GTAVI OneClick, MIT. Per-controller motion filter. SDL device coordinates:
// +X to the right, +Y up, +Z towards the player. Angular rates are rad/s.
#ifndef ONECLICK_MOTION_H
#define ONECLICK_MOTION_H

typedef struct {
    int mode;             // 1: LT, 2: double LT, 3: LT with a native paddle
    int horizontal;       // 0: gravity, 1: yaw, 2: roll
    int damping;          // 0: quick, 1: balanced, 2: steady
    float gain, vertical, offset;
    bool invert_x, invert_y;
} OAGyroConfig;

typedef struct {
    Uint64 last_sample, rest_since, tap_start;
    int samples;
    bool calibrated, down, latched, blocked, waiting;
    float bias[3], mean[3], up_y, up_z;
    float filtered[2], out[2];
} OAGyroState;

static void OA_Clear(OAGyroState *s)
{
    s->filtered[0] = s->filtered[1] = s->out[0] = s->out[1] = 0;
}

static void OA_Calibrate(OAGyroState *s, Uint64 sample, const float *gyro, bool idle)
{
    for (int i = 0; i < 3; ++i) {
        if (SDL_fabsf(gyro[i]) > 0.065f ||
            (s->samples && SDL_fabsf(gyro[i] - s->mean[i]) > 0.020f)) {
            idle = false;
        }
    }
    if (!idle) {
        s->samples = 0;
        return;
    }
    if (!s->samples) s->rest_since = sample;
    ++s->samples;
    for (int i = 0; i < 3; ++i) s->mean[i] += (gyro[i] - s->mean[i]) / s->samples;
    if (sample - s->rest_since >= 600000000ULL && s->samples >= 12) {
        // A sustained slow pan can look as steady as a biased sensor. After
        // initial calibration track only small changes in the resting bias.
        if (s->calibrated) {
            float change = 0.f;
            for (int i = 0; i < 3; ++i) {
                float d = s->mean[i] - s->bias[i];
                change += d*d;
            }
            if (change > 0.005f * 0.005f) {
                s->samples = 0;
                return;
            }
        }
        for (int i = 0; i < 3; ++i) {
            s->bias[i] += (s->mean[i] - s->bias[i]) * (s->calibrated ? 0.15f : 1.0f);
        }
        s->calibrated = true;
        s->samples = 0;
    }
}

// Observe the physical trigger every poll even when the IMU is slower.
// Never let a held trigger arm a returning window or a reconnected device.
static void OA_Update(OAGyroState *s, const OAGyroConfig *c, Uint64 now, Uint64 sample,
                      const float *gyro, const float *accel, int lt, bool paddle, bool foreground)
{
    bool held = lt >= (s->down ? 7209 : 11468); // engage at 35%, release below 22%
    bool valid = c->mode && foreground && sample && sample <= now && now - sample <= 60000000ULL;
    for (int i = 0; i < 3; ++i) {
        if (!(SDL_fabsf(gyro[i]) <= 40.f)) valid = false;  // also rejects NaN
    }
    if (!valid || (s->last_sample && (sample < s->last_sample || sample - s->last_sample > 60000000ULL))) {
        s->last_sample = s->tap_start = 0;
        s->latched = s->waiting = false;
        // Do not forget the lower release threshold on successive unfocused
        // polls. Partially easing an analog trigger is not a release.
        s->down = s->blocked = lt >= 7209;
        s->samples = 0;
        OA_Clear(s);
        return;
    }
    if (!held) {
        s->blocked = s->latched = false;
        if (s->down && s->waiting && now - s->tap_start > 260000000ULL) s->waiting = false;
    } else if (!s->down) {
        s->latched = s->waiting && now - s->tap_start <= 420000000ULL;
        s->waiting = c->mode == 2 && !s->latched && !s->blocked && s->calibrated;
        s->tap_start = now;
    }
    s->down = held;
    const bool active = held && !s->blocked && s->calibrated &&
        (c->mode == 1 || (c->mode == 2 && s->latched) || (c->mode == 3 && paddle));
    if (!active) OA_Clear(s);
    if (sample == s->last_sample) return;
    const float dt = s->last_sample ? SDL_clamp((sample - s->last_sample) * 1e-9f, 0.0005f, 0.032f) : 0.005f;
    s->last_sample = sample;
    OA_Calibrate(s, sample, gyro, lt < 2500);
    // Project rotation onto gravity in the Y/Z plane. Ignore acceleration
    // spikes, and keep the last good orientation if accelerometer data stops.
    if (!s->up_y && !s->up_z) s->up_y = 1;
    if (accel && c->horizontal == 0) {
        const float yz = SDL_sqrtf(accel[1]*accel[1] + accel[2]*accel[2]);
        const float g2 = yz*yz + accel[0]*accel[0];
        if (yz > 3 && g2 >= 64 && g2 <= 139) {
            const float a = s->calibrated ? dt/(dt+0.22f) : 1;
            s->up_y += (accel[1]/yz - s->up_y)*a;
            s->up_z += (accel[2]/yz - s->up_z)*a;
        }
    }
    if (!active) return;

    const float yaw = gyro[1] - s->bias[1], roll = gyro[2] - s->bias[2];
    float x = c->horizontal == 1 ? yaw : c->horizontal == 2 ? roll : yaw*s->up_y + roll*s->up_z;
    float y = (gyro[0] - s->bias[0]) * c->vertical;
    float speed = SDL_sqrtf(x*x + y*y);
    float noise = c->damping == 0 ? 0.006f : c->damping == 2 ? 0.021f : 0.012f;
    if (speed <= noise) {
        OA_Clear(s);
        return;
    }
    float tau = c->damping == 0 ? 0.003f : c->damping == 2 ? 0.021f : 0.010f;
    float alpha = dt / (dt + tau / (1 + speed * 4));
    // On reversal an old high speed must not overpower a small correction.
    if (x * s->filtered[0] <= 0) s->filtered[0] = 0;
    if (y * s->filtered[1] <= 0) s->filtered[1] = 0;
    s->filtered[0] += (x - s->filtered[0]) * alpha;
    s->filtered[1] += (y - s->filtered[1]) * alpha;
    x = s->filtered[0];
    y = s->filtered[1];
    speed = SDL_sqrtf(x*x + y*y);
    // Radial compensation, ramped just above the noise floor. Large stick
    // deflections keep priority. Never rescale the physical stick at rest.
    float motion = SDL_max(0.f, speed - noise);
    float extent = SDL_min(1.f, motion * 0.68f * c->gain);
    float offset = c->offset * SDL_min(1.f, motion / 0.022f);
    float scale = (offset + (1 - offset)*extent) / SDL_max(speed, 0.0001f);
    s->out[0] = (c->invert_x ? x : -x) * scale;
    s->out[1] = (c->invert_y ? y : -y) * scale;
}

static Sint16 OA_Mix(Sint16 raw, float delta)
{
    if (!delta) return raw;
    float room = SDL_max(0.f, 1 - SDL_fabsf((float)raw) / 32767.f);
    return (Sint16)SDL_clamp(raw + delta*room*32767.f, -32768.f, 32767.f);
}
#endif
