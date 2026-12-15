// Public SDL virtual devices only. Run under a test desktop on Windows.
// Pass "off" to verify the disabled path in a separate process.
#define WIN32_LEAN_AND_MEAN
#define SDL_MAIN_HANDLED
#include <windows.h>
#include <SDL3/SDL.h>
#include <SDL3/SDL_main.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
extern int SDLCALL OneClick_ReadMotion(SDL_Gamepad*,Uint64*,float*);
#define CHECK(x, text) do { if (!(x)) { fprintf(stderr,"FAIL %s (line %d) %s\n",text,__LINE__,SDL_GetError()); exit(1); } puts("PASS " text); } while (0)

static int attempts;
static bool SDLCALL EnableLater(void *userdata, bool on)
{
    (void)userdata;
    return !on || ++attempts > 1;
}

static SDL_JoystickID attach(const char *name, bool imu)
{
    SDL_VirtualJoystickSensorDesc sensors[] = {{SDL_SENSOR_GYRO,200},{SDL_SENSOR_ACCEL,200}};
    SDL_VirtualJoystickDesc desc;
    SDL_INIT_INTERFACE(&desc);
    desc.name = name;
    if (strcmp(name, "Delayed")==0) desc.SetSensorsEnabled = EnableLater;
    desc.type = SDL_JOYSTICK_TYPE_GAMEPAD;
    desc.naxes = SDL_GAMEPAD_AXIS_COUNT;
    desc.nbuttons = SDL_GAMEPAD_BUTTON_COUNT;
    desc.nsensors = imu ? 2 : 0;
    desc.sensors = imu ? sensors : NULL;
    return SDL_AttachVirtualJoystick(&desc);
}

static void send(SDL_Joystick *j, int ms, Sint16 lt, float yaw)
{
    float gyro[] = {0,yaw,0}, gravity[] = {0,9.81f,0};
    Uint64 until = SDL_GetTicks() + ms;
    do {
        if (!SDL_SetJoystickVirtualAxis(j,SDL_GAMEPAD_AXIS_LEFT_TRIGGER,lt) ||
            !SDL_SendJoystickVirtualSensorData(j,SDL_SENSOR_GYRO,SDL_GetTicksNS(),gyro,3) ||
            !SDL_SendJoystickVirtualSensorData(j,SDL_SENSOR_ACCEL,SDL_GetTicksNS(),gravity,3)) {
            fprintf(stderr,"virtual input failed: %s\n",SDL_GetError());
            exit(1);
        }
        SDL_UpdateGamepads();
        SDL_Delay(4);
    } while (SDL_GetTicks() < until);
}

int main(int argc, char **argv)
{
    const bool enabled = argc < 2 || strcmp(argv[1],"off") != 0;
    SDL_SetMainReady();
    SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS","1");
    SDL_SetHint("SDL_TIMER_RESOLUTION","0");
    if (enabled && !SDL_getenv("ONECLICK_GYRO")) SDL_SetHint("ONECLICK_GYRO","1,100,80,14,1,0,0");
    CHECK(SDL_Init(SDL_INIT_GAMEPAD),"init gamepads only");
    SDL_SetGamepadEventsEnabled(false);
    SDL_SetJoystickEventsEnabled(false);
    SDL_JoystickID a = attach("Test IMU",true), b = attach("Test Standard",false);
    SDL_Gamepad *pad = SDL_OpenGamepad(a), *other = SDL_OpenGamepad(b);
    CHECK(pad && other,"open virtual gamepads with and without sensors");
    SDL_Joystick *j = SDL_GetGamepadJoystick(pad);
    SDL_UpdateGamepads();
    CHECK(SDL_GamepadSensorEnabled(pad,SDL_SENSOR_GYRO)==enabled,"sensor enabled only on demand");
    Uint64 time = 0;
    float v[3] = {0};
    CHECK(!OneClick_ReadMotion(other,&time,v),"ordinary pad reports no gyro");
    CHECK(OneClick_ReadMotion(pad,&time,v)==1 && !time,"zero buffer before first reading is not live data");
    SDL_SetJoystickVirtualAxis(SDL_GetGamepadJoystick(other),SDL_GAMEPAD_AXIS_RIGHTX,12345);
    SDL_SetJoystickVirtualAxis(j,SDL_GAMEPAD_AXIS_LEFTX,7777);
    SDL_SetJoystickVirtualButton(j,SDL_GAMEPAD_BUTTON_SOUTH,true);
    HWND previous = GetForegroundWindow();
    Uint64 shown = SDL_GetTicks();
    HWND wnd = CreateWindowW(L"STATIC",L"SDL Motion QA",WS_POPUP,0,0,32,32,NULL,NULL,NULL,NULL);
    if (!wnd) return 2;
    ShowWindow(wnd,SW_SHOW);
    if (!IsWindowVisible(wnd)) ShowWindow(wnd,SW_SHOW);
    BOOL requested = SetForegroundWindow(wnd);
    // Foreground changes can be delivered asynchronously across input queues.
    while (GetForegroundWindow()!=wnd && SDL_GetTicks()-shown<90) {
        SDL_PumpEvents();
        SDL_Delay(3);
    }
    printf("Focus requested %d, visible %d, active %d\n", (int)requested,
           (int)IsWindowVisible(wnd), (int)(GetActiveWindow()==wnd));
#ifdef QA_SIMULATE_FOREGROUND
    const bool foreground = GetActiveWindow() == wnd;
#else
    const bool foreground = GetForegroundWindow() == wnd;
#endif
    printf("Test window foreground %d\n", (int)foreground);
    if (!foreground && argc>1 && strcmp(argv[1],"foreground")==0) {
        DestroyWindow(wnd);
        fprintf(stderr,"FAIL no foreground focus\n");
        return 1;
    }
    send(j,670,SDL_MIN_SINT16,0);
    CHECK(OneClick_ReadMotion(pad,&time,v)==2 && time!=0,"received fresh gyro and gravity from virtual device");
    send(j,20,SDL_MIN_SINT16,-0.5f);
    CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)==0,"released LT prevents motion");
    send(j,50,SDL_MAX_SINT16,-0.5f);
    CHECK(OneClick_ReadMotion(pad,&time,v)==2 && v[1]==-0.5f,"probe receives real angular rate");
    CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_LEFTX)==7777 &&
          SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_LEFT_TRIGGER)>32000 &&
          SDL_GetGamepadButton(pad,SDL_GAMEPAD_BUTTON_SOUTH),"original left stick trigger and button survive");
    CHECK(SDL_GetGamepadAxis(other,SDL_GAMEPAD_AXIS_RIGHTX)==12345,"motion never affects second controller");
    Sint16 x = SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX);
    printf("Right stick X after turn %d\n",(int)x);
    if (enabled && foreground) {
        CHECK(x>9000 && x<24000,"LT with right turn reaches SDL right stick");
        SDL_SetJoystickVirtualAxis(j,SDL_GAMEPAD_AXIS_RIGHTX,12000);
        send(j,25,SDL_MAX_SINT16,-0.5f);
        CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)>x,"stick and gyro mix");
        SDL_Delay(70);
        SDL_UpdateGamepads();
        CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)==12000,"lost sensor restores physical stick");
        send(j,22,SDL_MAX_SINT16,-0.5f);
        CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)==12000,"no rearming held trigger");
        send(j,12,SDL_MIN_SINT16,-0.5f);
        send(j,40,SDL_MAX_SINT16,0.5f);
        CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)<12000,"fresh press rearms opposite turn");
        if (previous && GetForegroundWindow()==wnd && IsWindow(previous)) SetForegroundWindow(previous);
        DestroyWindow(wnd);
        printf("Window shown %llu ms, original foreground restored %d\n",
               (unsigned long long)(SDL_GetTicks()-shown), (int)(previous && GetForegroundWindow()==previous));
        wnd = NULL;
        SetActiveWindow(NULL);
        send(j,30,SDL_MAX_SINT16,0.5f);
        CHECK(SDL_GetGamepadAxis(pad,SDL_GAMEPAD_AXIS_RIGHTX)==12000,"background has no motion");
    } else {
        CHECK(!x,"disabled or background has no motion");
    }
    if (wnd) {
        if (previous && GetForegroundWindow()==wnd && IsWindow(previous)) SetForegroundWindow(previous);
        DestroyWindow(wnd);
    }
    if (argc > 1 && strcmp(argv[1],"foreground")==0)
        CHECK(foreground, "test received foreground focus");
    float first[3] = {0,0.6f,0}, zero[3] = {0};
    for (int i=0;i<3;++i) {
        if (!SDL_SendJoystickVirtualSensorData(j,SDL_SENSOR_GYRO,SDL_GetTicksNS(),i==2 ? zero : first,3)) return 1;
    }
    SDL_UpdateGamepads();
    OneClick_ReadMotion(pad,&time,v);
    CHECK(SDL_fabsf(v[1]-0.4f)<0.0001f, "three IMU samples contribute to the same report");
    CHECK(SDL_GetGamepadSensorData(pad,SDL_SENSOR_GYRO,v,3) && v[1]==0, "public SDL sensor API keeps the original last sample");
    SDL_Delay(130);
    SDL_SendJoystickVirtualSensorData(j,SDL_SENSOR_GYRO,SDL_GetTicksNS(),first,3);
    SDL_UpdateGamepads();
    CHECK(OneClick_ReadMotion(pad,&time,v)==1,"expired accelerometer data no longer advertises gravity");
    CHECK(SDL_DetachVirtualJoystick(a),"hot unplug");
    SDL_UpdateGamepads();
    CHECK(OneClick_ReadMotion(pad,&time,v)<0,"disconnected controller no longer supplies motion");
    SDL_CloseGamepad(pad);
    SDL_JoystickID newID = attach("Delayed",true);
    SDL_Gamepad *again = SDL_OpenGamepad(newID);
    CHECK(again && newID!=a && OneClick_ReadMotion(again,&time,v)==0,"replug starts with a fresh device, first enable can fail");
    for (int i=0;i<10;i++) {
        SDL_UpdateGamepads();
        OneClick_ReadMotion(again,&time,v);
    }
    CHECK(attempts==1,"no repeated sensor enable in a tight loop");
    SDL_Delay(1050);
    SDL_UpdateGamepads();
    CHECK(OneClick_ReadMotion(again,&time,v)==1 && attempts==2 && !time,"retry succeeds without retaining previous samples");
    send(SDL_GetGamepadJoystick(again),40,SDL_MAX_SINT16,-0.6f);
    CHECK(OneClick_ReadMotion(again,&time,v)==2 && time && SDL_GetGamepadAxis(again,SDL_GAMEPAD_AXIS_RIGHTX)==0,
          "reconnected controller provides live samples while held LT stays inactive");
    SDL_CloseGamepad(again);
    SDL_DetachVirtualJoystick(newID);
    SDL_CloseGamepad(other);
    SDL_DetachVirtualJoystick(b);
    SDL_Quit();
    return 0;
}
