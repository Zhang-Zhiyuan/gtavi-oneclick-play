using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LarpManager;

// Exercise the optional DLL and the real diagnostic loop. All generated input
// belongs to SDL virtual controllers in this test process only.
internal static unsafe class GyroDeviceChecks
{
    // SDL_VirtualJoystickDesc from the pinned x64 SDL 3.4 headers.
    [StructLayout(LayoutKind.Explicit, Size = 136)]
    struct Device
    {
        [FieldOffset(0)] public uint Version;
        [FieldOffset(4)] public ushort Type;
        [FieldOffset(8)] public ushort Vendor;
        [FieldOffset(10)] public ushort Product;
        [FieldOffset(12)] public ushort Axes;
        [FieldOffset(14)] public ushort Buttons;
        [FieldOffset(22)] public ushort Sensors;
        [FieldOffset(40)] public nint Name;
        [FieldOffset(56)] public nint SensorInfo;
        [FieldOffset(64)] public nint Slot;
        [FieldOffset(72)] public delegate* unmanaged[Cdecl]<nint, void> Update;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Sensor { public int Type; public float Hz; }
    static delegate* unmanaged[Cdecl]<nint, int, short, byte> axis;
    static delegate* unmanaged[Cdecl]<nint, int, byte, byte> button;
    static delegate* unmanaged[Cdecl]<nint, int, ulong, float*, int, byte> sensor;
    static readonly nint[] sticks = new nint[5];
    static readonly Stopwatch timer = new();
    static int mode;
    static bool inputError;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Supply(nint slot)
    {
        nint j = sticks[(int)slot];
        if (j == 0 || !timer.IsRunning) return;
        long ms = timer.ElapsedMilliseconds;
        // #1 performs the selected gesture; #2 only holds LT; #3 keeps the
        // trigger down during calibration; #4 has no sensors at all.
        bool tap = slot == 1 && mode == 2 && ms >= 1200 && ms < 1290;
        bool held = slot == 3 || tap || ms >= 1420;
        bool paddle = slot == 1 && mode == 3 && ms >= 1420;
        if (axis(j,4,held ? short.MaxValue : short.MinValue) == 0 ||
            button(j,16,paddle ? (byte)1 : (byte)0) == 0) inputError = true;
        if (slot == 4) return;
        bool moved = ms >= 1550 && ms < 4100;
        float* rate = stackalloc float[3] { moved ? 0.3f : 0, moved ? -0.5f : 0, 0 };
        float* up = stackalloc float[3] { 0,9.81f,0 };
        // Slot 2 only has right-side gyro, no gravity sensor.
        var stamp = (ulong)timer.Elapsed.Ticks * 100;
        if (sensor(j,slot == 2 ? 6 : 2, stamp, rate, 3) == 0 ||
            slot != 2 && sensor(j,1,stamp,up,3) == 0) inputError = true;
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Failed: " + label);
        Console.WriteLine($"PASS gesture {mode} {label}");
    }

    internal static void Run(string home)
    {
        if (!GyroRuntime.Available)
        {
            Check(LarpManager.Program.Main(["--probe-gyro"]) == 2 &&
                LarpManager.Program.Main(["--probe-gyro", "--live"]) == 2,
                "neither command-line probe can start in a standard build");
            return;
        }
        for (mode = 1; mode <= 3; mode++) Test(home);
    }

    static uint AddReceiver(nint lib, ushort product, string name)
    {
        var attach = (delegate* unmanaged[Cdecl]<Device*,uint>)NativeLibrary.GetExport(lib, "SDL_AttachVirtualJoystick");
        var title = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            Device desc = new() { Version = (uint)sizeof(Device), Type=1, Vendor=0xFFFF, Product=product,
                Name=title, Axes=6, Buttons=16 };
            return attach(&desc);
        }
        finally { Marshal.FreeCoTaskMem(title); }
    }

    static void Test(string home)
    {
        string dll = GyroRuntime.Ensure(home);
        var options = new GyroOptions { Mode=mode };
        Environment.SetEnvironmentVariable(GyroRuntime.ProbeVariable, options.Encode());
        Environment.SetEnvironmentVariable(GyroRuntime.Variable, null);
        var lib = NativeLibrary.Load(dll);
        nint Sym(string name) => NativeLibrary.GetExport(lib, name);
        var ready = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_SetMainReady");
        var init = (delegate* unmanaged[Cdecl]<uint,byte>)Sym("SDL_Init");
        var quit = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_Quit");
        var attach = (delegate* unmanaged[Cdecl]<Device*,uint>)Sym("SDL_AttachVirtualJoystick");
        var open = (delegate* unmanaged[Cdecl]<uint,nint>)Sym("SDL_OpenJoystick");
        axis = (delegate* unmanaged[Cdecl]<nint,int,short,byte>)Sym("SDL_SetJoystickVirtualAxis");
        button = (delegate* unmanaged[Cdecl]<nint,int,byte,byte>)Sym("SDL_SetJoystickVirtualButton");
        sensor = (delegate* unmanaged[Cdecl]<nint,int,ulong,float*,int,byte>)Sym("SDL_SendJoystickVirtualSensorData");
        try
        {
            ready();
            Check(init(0x2000) != 0,"SDL initialized");
            Sensor* sensors = stackalloc Sensor[2];
            for (int i=1;i<=4;i++)
            {
                sensors[0] = new Sensor { Type=i == 2 ? 6 : 2, Hz=120 };
                sensors[1] = new Sensor { Type=1, Hz=120 };
                nint title = Marshal.StringToCoTaskMemUTF8("QA Motion " + i);
                try
                {
                    Device device = new() { Version=(uint)sizeof(Device), Type=1, Vendor=0xFFFF, Product=(ushort)i, Axes=6, Buttons=21,
                        Name=title, SensorInfo=(nint)sensors, Sensors=(ushort)(i==4 ? 0 : i==2 ? 1 : 2),
                        Slot=i, Update=&Supply };
                    uint id = attach(&device);
                    if (id != 0) sticks[i] = open(id);
                    if (sticks[i]==0)
                    {
                        var error = (delegate* unmanaged[Cdecl]<nint>)Sym("SDL_GetError");
                        throw new IOException($"Cannot open virtual controller {i}. " + Marshal.PtrToStringUTF8(error()));
                    }
                }
                finally { Marshal.FreeCoTaskMem(title); }
            }
            // Change a fifth device's mode during detection. The original
            // joystick ID and name should disappear from the returned list.
            uint old = AddReceiver(lib, 50, "First receiver");
            using var stop = new ManualResetEventSlim();
            var swap = Task.Factory.StartNew(() =>
            {
                if (stop.Wait(650)) return false;
                var detach = (delegate* unmanaged[Cdecl]<uint,byte>)Sym("SDL_DetachVirtualJoystick");
                return old != 0 && detach(old) != 0 && AddReceiver(lib, 51, "New receiver") != 0;
            }, TaskCreationOptions.LongRunning);
            inputError = false;
            timer.Restart();
            string[] lines;
            var live = new List<string>();
            try { lines = GyroProbe.Detect(mode, home, mode == 1 ? live.Add : null).Split(Environment.NewLine); }
            finally { stop.Set(); swap.GetAwaiter().GetResult(); }
            Check(swap.Result && lines.Any(x=>x.Contains("New receiver")) && !lines.Any(x=>x.Contains("First receiver")),
                "device replacement during detection uses the new controller only");
            string Pad(int id) => lines.Single(x => x.Contains("QA Motion " + id + " ·", StringComparison.Ordinal));
            foreach (string line in lines.Where(x=>x.Contains("QA Motion "))) Console.WriteLine(line);
            Check(!inputError, "no missing input reports");
            Check(Pad(1).Contains("已触发体感微调") && Pad(1).Contains("左扳机已响应"), "selected gesture generates stick motion");
            if (mode == 1)
            {
                string[] DeviceLines(int id) => live.SelectMany(text => text.Split(Environment.NewLine))
                    .Where(line => line.Contains($"QA Motion {id} ·")).ToArray();
                var primary = DeviceLines(1);
                Check(primary.Any(t => t.Contains("左扳机 0%") && t.Contains("静置")) &&
                    primary.Any(t => t.Contains("左扳机 100%") && t.Contains("正在输出")) &&
                    primary.Last().Contains("本次已触发"), "live probe distinguishes calibration, active output and prior output");
                Check(DeviceLines(3).All(t => !t.Contains("正在输出")) &&
                    DeviceLines(4).Any(t => t.Contains("左扳机 100%") && t.Contains("无陀螺仪数据")),
                    "held trigger during calibration and ordinary controller cannot show live gyro output");
                Check(live.Last().Contains("New receiver") && !live.Last().Contains("First receiver"),
                    "live view retires a disconnected receiver");
            }
            Check(Pad(1).Contains("独立背键已响应") == (mode==3), "independent paddle state");
            Check(Pad(2).Contains("未收到有效的加速度数据") && Pad(2).Contains("已触发体感微调") == (mode==1),
                "standalone right gyro and single LT gating");
            Check(Pad(3).Contains("校准未完成") && !Pad(3).Contains("已触发体感微调"), "held LT blocks calibration");
            Check(Pad(4).Contains("未提供") && Pad(4).Contains("左扳机已响应"), "ordinary controller retains trigger");
        }
        finally
        {
            timer.Reset();
            Array.Clear(sticks);
            quit();
            NativeLibrary.Free(lib);
            Environment.SetEnvironmentVariable(GyroRuntime.ProbeVariable, null);
        }
    }
}
