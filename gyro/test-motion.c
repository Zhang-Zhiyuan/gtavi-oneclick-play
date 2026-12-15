// Deterministic filter tests, independent of Windows, SDL and wall-clock time.
#include <math.h>
#include <stdint.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
typedef uint64_t Uint64;
typedef int16_t Sint16;
#define SDL_max(a,b) ((a) > (b) ? (a) : (b))
#define SDL_min(a,b) ((a) < (b) ? (a) : (b))
#define SDL_clamp(a,b,c) SDL_min(SDL_max((a),(b)),(c))
#define SDL_fabsf fabsf
#define SDL_sqrtf sqrtf
#include "motion.h"

#define CHECK(x, text) do { if (!(x)) { fprintf(stderr,"FAIL %s (line %d)\n", text, __LINE__); exit(1); } puts("PASS " text); } while (0)
static Uint64 now;
static const float rest[3] = {0.008f, -0.006f, 0.004f};
static const float turn[3] = {0.008f, -0.5f, 0.004f};
static const float top[3] = {0,9.81f,0};
static const float flat[3] = {0,0,9.81f};
static OAGyroConfig cfg = {1,0,1,1,0.8f,0.14f,false,false};
static void step(OAGyroState *s,int lt,const float *gyro,const float *acc,bool paddle,bool focused)
{
    now += 5000000;
    OA_Update(s,&cfg,now,now,gyro,acc,lt,paddle,focused);
}
static void repeat(OAGyroState *s,int n,int lt,const float *gyro,const float *acc)
{
    for (int i=0;i<n;i++) step(s,lt,gyro,acc,false,true);
}
static float move(void)
{
    OAGyroState s={.calibrated=true};
    step(&s,32767,turn,NULL,false,true);
    return s.out[0];
}
int main(void)
{
    OAGyroState s={0};
    repeat(&s,160,32767,turn,top);
    CHECK(!s.calibrated && !s.out[0],"cannot arm while moving or holding LT on connect");
    repeat(&s,110,0,rest,top);
    CHECK(!s.calibrated,"short idle period ignored");
    repeat(&s,30,0,rest,top);
    CHECK(s.calibrated && !s.out[0] && fabsf(s.bias[0]-rest[0])<0.0001f,"stationary bias calibration");
    repeat(&s,20,32767,rest,top);
    CHECK(!s.out[0] && !s.out[1],"bias does not drift");
    repeat(&s,4,0,turn,top);
    repeat(&s,4,11467,turn,top);
    CHECK(!s.out[0],"partial press below 35 percent ignored");
    repeat(&s,6,11468,turn,top);
    CHECK(s.out[0]>0.3f && fabsf(s.out[1])<0.0001f,"right yaw maps to right stick only");
    repeat(&s,1,7210,turn,top);
    CHECK(s.out[0]>0,"trigger hysteresis");
    OA_Update(&s,&cfg,now,now,turn,top,7208,false,true);
    CHECK(!s.out[0],"release clears immediately without a new IMU sample");
    repeat(&s,8,32000,turn,top);
    step(&s,32000,turn,top,false,false);
    CHECK(!s.out[0],"focus loss clears output");
    repeat(&s,4,32000,turn,top);
    CHECK(!s.out[0],"refocus requires releasing trigger");
    repeat(&s,1,0,turn,top);
    repeat(&s,8,32000,turn,top);
    CHECK(s.out[0]>0,"release rearms");
    OA_Update(&s,&cfg,now+61000000,now,turn,top,32767,false,true);
    now+=61000000;
    CHECK(!s.out[0],"stale data cannot stick");
    repeat(&s,1,0,turn,top);
    const float noisy[3] = {rest[0],0.001f,rest[2]}, invalid[3] = {NAN,0.5f,0};
    repeat(&s,5,32767,noisy,top);
    CHECK(!s.out[0],"small tremor suppressed");
    repeat(&s,5,32767,turn,top);
    repeat(&s,1,32767,invalid,top);
    CHECK(!s.out[0] && !s.out[1],"NaN resets output");
    repeat(&s,3,0,rest,top);
    const float up[3] = {0.65f,rest[1],rest[2]};
    repeat(&s,4,32767,up,top);
    CHECK(s.out[1]<0 && !s.out[0],"pitch up has SDL negative Y");
    cfg.invert_y=true;
    repeat(&s,2,32767,up,top);
    CHECK(s.out[1]>0,"pitch inversion");
    cfg.invert_y=false;
    repeat(&s,1,0,turn,top);
    cfg.mode=2;
    repeat(&s,60,32767,turn,top);
    CHECK(!s.out[0],"single press and long brake do not aim in double mode");
    repeat(&s,2,0,turn,top);
    repeat(&s,6,32767,turn,top);
    CHECK(!s.out[0],"long first press cannot prime double tap");
    repeat(&s,12,0,turn,top);
    repeat(&s,8,32767,turn,top);
    CHECK(s.out[0]>0,"quick second press latches");
    repeat(&s,1,0,turn,top);
    CHECK(!s.out[0],"double tap clears on release");
    repeat(&s,4,32767,turn,top);
    repeat(&s,90,0,turn,top);
    repeat(&s,4,32767,turn,top);
    CHECK(!s.out[0],"expired second press ignored");
    cfg.mode=3;
    step(&s,32767,turn,top,true,true);
    CHECK(s.out[0]>0,"independent paddle plus LT");
    step(&s,32767,turn,top,false,true);
    CHECK(!s.out[0],"releasing paddle clears motion");
    cfg.mode=1;
    OAGyroState b={0};
    repeat(&b,130,0,rest,flat);
    const float twist[3]={rest[0],rest[1],-0.4f};
    repeat(&b,6,32767,twist,flat);
    CHECK(b.out[0]>0 && !s.out[0],"gravity projection and independent pad state");
    cfg.horizontal=1;
    repeat(&b,1,32767,twist,flat);
    CHECK(!b.out[0],"explicit yaw ignores roll");
    cfg.horizontal=2;
    repeat(&b,3,32767,twist,NULL);
    CHECK(b.out[0]>0,"explicit roll works without gravity sensor");
    cfg.horizontal=0;
    float base=move();
    CHECK(base>0,"missing accelerometer falls back to yaw");
    cfg.invert_x=true;
    CHECK(move()==-base,"horizontal inversion");
    cfg.invert_x=false;
    cfg.gain=2;
    CHECK(move()>base,"higher sensitivity");
    cfg.gain=1;
    cfg.damping=2;
    CHECK(move()<base,"steady preset reduces initial twitch");
    cfg.damping=1;
    cfg.offset=0;
    CHECK(move()<base,"dead zone compensation");
    CHECK(OA_Mix(2500,0)==2500 && OA_Mix(32767,-1)==32767 && OA_Mix(-32768,1)==-32768,"stick priority at extremes and exact pass-through at rest");
    CHECK(OA_Mix(4000,0.3f)>4000 && OA_Mix(-2000,0.3f)>0,"physical stick and gyro combine");
    cfg=(OAGyroConfig){1,0,1,1,0.8f,0.14f,false,false};
    s=(OAGyroState){.calibrated=true};
    repeat(&s,10,32000,turn,top);
    step(&s,32000,turn,top,false,false);
    step(&s,9500,turn,top,false,false);
    step(&s,9500,turn,top,false,true);
    repeat(&s,10,32000,turn,top);
    CHECK(!s.out[0],"partial LT release cannot rearm across focus loss");
    step(&s,0,turn,top,false,true);
    repeat(&s,10,32000,turn,top);
    now += 75000000ULL;
    step(&s,32000,turn,top,false,true);
    CHECK(!s.out[0],"polling gap cannot bypass 60 ms stale protection");
    step(&s,0,turn,top,false,true);
    repeat(&s,20,32000,turn,top);
    const float correct[3]={0,0.15f,0};
    step(&s,32000,correct,top,false,true);
    CHECK(s.out[0]<0,"small reversal wins immediately over prior swing");
    OAGyroState low={0};
    const float slow[3]={0,0.04f,0};
    repeat(&low,130,0,rest,top);
    repeat(&low,1100,0,slow,top);
    repeat(&low,20,32767,rest,top);
    CHECK(!low.out[0] && !low.out[1],"slow movement while not aiming does not become idle drift");
    for (int hz=30;hz<=1000;hz+=5) {
        OAGyroState k={0};
        Uint64 tick=1000000000ULL/hz;
        for(int i=0;i<hz;++i) {
            now+=tick;
            OA_Update(&k,&cfg,now,now,rest,NULL,0,false,true);
        }
        for(int i=0;i<=hz/5;++i) {
            now+=tick;
            OA_Update(&k,&cfg,now,now,turn,NULL,32767,false,true);
        }
        if(!k.calibrated || fabsf(k.out[0]-0.42187f)>0.002f) {
            fprintf(stderr,"inconsistent result at %d Hz, %f\n",hz,k.out[0]); return 1;
        }
    }
    CHECK(true,"calibration and sustained sensitivity across 30 to 1000 Hz");
    cfg.mode=0;
    CHECK(!move(),"disabled gyro is inert");
    return 0;
}
