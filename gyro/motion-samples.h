// GTAVI OneClick. A single Switch report can carry three samples. Preserve
// the mean of the samples received since the previous poll. SDL itself still
// returns its unmodified latest sample through SDL_GetGamepadSensorData.
#ifndef ONECLICK_SAMPLES_H
#define ONECLICK_SAMPLES_H
typedef struct {
    Uint64 time;
    int count;
    float sum[3], value[3];
} OASamples;

static inline void OA_Receive(OASamples *s, Uint64 now, const float *data, int count)
{
    if (count != 3 || !(SDL_fabsf(data[0]) <= 40.f && SDL_fabsf(data[1]) <= 40.f && SDL_fabsf(data[2]) <= 40.f)) {
        s->time = 0;
        s->count = 0;
        return;
    }
    if (now - s->time > 60000000ULL || s->count >= 32) s->count = 0;
    for (int i = 0; i < 3; ++i) s->sum[i] = s->count ? s->sum[i] + data[i] : data[i];
    ++s->count;
    s->time = now;
}

static inline const float *OA_Average(OASamples *s)
{
    if (s->count) {
        for (int i = 0; i < 3; ++i) s->value[i] = s->sum[i] / s->count;
        s->count = 0;
    }
    return s->value;
}
#endif
