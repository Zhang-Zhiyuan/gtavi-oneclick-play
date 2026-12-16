using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace LarpManager;

// Keep controller drivers out of the UI process. The probe uses the same
// pinned binary and device selection as the engine, with no axis mixing.
internal static class GyroProbe
{
    internal static GyroOptions TestProfile(GyroOptions options)
    {
        var profile = options.Normalize();
        return profile.Mode == 0 ? profile with { Mode = 1 } : profile;
    }

    // Frame each update separately so a device name or a multi-pad report
    // cannot be mistaken for another message. Only a final frame is a result.
    internal sealed record Reading(string Text, bool Finished);

    internal static async Task<string> CheckAsync(GyroOptions options, CancellationToken token, Action<string> update)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("找不到启动器。"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("--probe-gyro");
        start.ArgumentList.Add("--live");
        GyroRuntime.SetRequest(start, null);
        start.Environment[GyroRuntime.ProbeVariable] = TestProfile(options).Encode();
        start.Environment["SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS"] = "1";
        using var child = Process.Start(start) ?? throw new IOException("无法启动手柄检测。");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(18));
        try
        {
            string? result = null;
            while (await child.StandardOutput.ReadLineAsync(limit.Token) is {} line)
            {
                var reading = JsonSerializer.Deserialize<Reading>(line);
                if (reading == null) continue;
                if (reading.Finished) result = reading.Text;
                else update(reading.Text);
            }
            await child.WaitForExitAsync(limit.Token);
            if (string.IsNullOrWhiteSpace(result)) throw new IOException("手柄检测进程意外结束，请重新连接手柄。");
            if (child.ExitCode != 0) throw new IOException(result);
            return result;
        }
        catch (JsonException ex) { throw new IOException("无法读取体感检测结果，请重新检测。", ex); }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("手柄检测超时，请重新连接手柄。");
        }
        finally
        {
            if (!child.HasExited) child.Kill();
        }
    }

    internal static int Run(bool live = false)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        void Write(string text, bool final) =>
            output.WriteLine(live ? JsonSerializer.Serialize(new Reading(text, final)) : text);
        try
        {
            var profile = TestProfile(GyroOptions.Decode(Environment.GetEnvironmentVariable(GyroRuntime.ProbeVariable)));
            Environment.SetEnvironmentVariable(GyroRuntime.Variable, null);
            Environment.SetEnvironmentVariable(GyroRuntime.ProbeVariable, profile.Encode());
            Write(Detect(profile.Mode, update: live ? text => Write(text, false) : null), true);
            return 0;
        }
        catch (Exception ex) { Write("检测失败。" + ex.Message, true); return 1; }
    }

    internal sealed class Pad(nint handle, string name)
    {
        internal readonly nint Handle = handle;
        internal int Sensor, Samples;
        internal ulong Time;
        internal float Peak, Horizontal, Vertical;
        internal bool Trigger, Paddle, Calibrated;
        int minX, minY, maxX, maxY, triggerNow, triggerPeak;
        bool down, adjusting;

        // Keep the two thresholds aligned with OA_Update in gyro/motion.h.
        // A very light squeeze is visible even if LT has never crossed 35%.
        internal void ReadStick(int lt, short x, short y)
        {
            triggerNow = Math.Clamp(lt, 0, short.MaxValue);
            triggerPeak = Math.Max(triggerNow, triggerPeak);
            down = triggerNow >= (down ? 7209 : 11468);
            if (!down) return;
            if (!Trigger) { minX = maxX = x; minY = maxY = y; }
            Trigger = true;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }

        internal void Preview(bool ready, float dx, float dy)
        {
            Calibrated = ready;
            adjusting = false;
            if (!ready || !(Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1)) return;
            adjusting = Math.Abs(dx) > 0.005f || Math.Abs(dy) > 0.005f;
            Horizontal = Math.Max(Horizontal, Math.Abs(dx));
            Vertical = Math.Max(Vertical, Math.Abs(dy));
        }

        internal void Observe(int status, ulong time, float x, float y, float z)
        {
            Sensor = status;
            if (status <= 0 || time == 0 || time < Time || time - Time > 60_000_000)
            {
                // A previous stream cannot prove that the returning one works.
                Time = 0;
                Samples = 0;
                Peak = Horizontal = Vertical = 0;
                Calibrated = adjusting = false;
            }
            if (status <= 0 || time == Time || !(Math.Abs(x) <= 40 && Math.Abs(y) <= 40 && Math.Abs(z) <= 40)) return;
            Samples++;
            Time = time;
            Peak = Math.Max(Peak, MathF.Sqrt(x*x + y*y + z*z));
        }

        bool Fresh(ulong now) => Samples >= 3 && Time <= now && now - Time <= 60_000_000;

        static int Percent(int raw) => raw < 11468 ? raw * 100 / short.MaxValue : Math.Max(35, raw * 100 / short.MaxValue);

        internal string Live(ulong now, int mode)
        {
            if (Sensor < 0) return name + " · 手柄已断开或无法打开";
            string lt = $"左扳机 {Percent(triggerNow)}%（峰值 {Percent(triggerPeak)}%）";
            string state = Sensor switch
            {
                0 => "无陀螺仪数据，只能读取按键和摇杆",
                _ when !Fresh(now) => "等待陀螺仪数据",
                _ when !Calibrated => "陀螺仪有数据，请松开左扳机并静置 1 秒",
                _ when adjusting => "已校准 · 正在输出体感微调",
                _ when Horizontal > 0.005f || Vertical > 0.005f => "已校准 · 本次已触发体感微调",
                _ when mode == 2 => "已校准 · 轻点后立即再次按住左扳机并转动",
                _ when mode == 3 => "已校准 · 按住左扳机和独立背键并转动",
                _ when !down => "已校准 · 左扳机按至 35% 以上，再转动手柄",
                _ => "已校准 · 保持按住并转动手柄"
            };
            return $"{name} · {lt} · {state}";
        }

        internal string Report(ulong now, int mode = 1)
        {
            bool fresh = Fresh(now);
            bool moved = Horizontal > 0.005f || Vertical > 0.005f;
            string sensor = Sensor switch
            {
                < 0 => "手柄已断开或无法打开",
                0 => "当前模式未提供原始陀螺仪数据",
                _ when !fresh => "陀螺仪数据不足或已中断，请重新连接后再测",
                _ when !moved && Peak < 0.08f => "已收到陀螺仪数据，请转动手柄再测一次",
                _ => $"转动有响应，峰值 {Peak * (180 / MathF.PI):F0}°/秒" + (Sensor == 2 ? "，可按握姿调整" : "，未收到有效的加速度数据")
            };
            if (Sensor < 0) return name + " · " + sensor;
            string detail = "";
            if (Sensor == 0)
            {
                // XInput exposes only the resulting stick value. A physical
                // stick, firmware mapping and other tools can all change it.
                bool changed = Trigger && Math.Max(maxX-minX, maxY-minY) >= 1966;
                detail = changed
                    ? " · 按住左扳机时右摇杆有变化。若未碰摇杆，可能已由手柄或驱动映射体感，无需重复开启。"
                    : " · 可尝试手柄支持的 Switch / NS 模式，或使用手柄自带的体感转右摇杆功能。";
            }
            if (Sensor > 0 && fresh)
            {
                string hint = mode switch { 2 => "轻点一次左扳机，随即再次按住并转动", 3 => "按住左扳机和独立背键并转动", _ => "按住左扳机并转动" };
                detail = " · " + (Calibrated switch
                {
                    false => "校准未完成，请重测时先松开左扳机并静放 1 秒",
                    true when moved => $"已触发体感微调，水平峰值 {Horizontal*100:F1}%，垂直峰值 {Vertical*100:F1}%",
                    true when mode == 3 && !Paddle => "已校准，未检测到独立背键，可改用按住左扳机",
                    _ => "已校准，未触发微调。请" + hint
                });
            }
            string trigger = Trigger ? $"左扳机已响应（峰值 {Percent(triggerPeak)}%）"
                : triggerPeak > 0 ? $"左扳机峰值 {Percent(triggerPeak)}%，未达到 35% 触发线" : "未检测到左扳机按下";
            return name + " · " + trigger + " · " + sensor +
                (Paddle ? " · 独立背键已响应" : "") + detail;
        }
    }

    internal static unsafe string Detect(int mode, string? home = null, Action<string>? update = null)
    {
        var path = GyroRuntime.Ensure(home);
        nint lib = NativeLibrary.Load(path, typeof(GyroProbe).Assembly,
            DllImportSearchPath.System32 | DllImportSearchPath.UseDllDirectoryForDependencies);
        nint Sym(string name) => NativeLibrary.GetExport(lib, name);
        try
        {
            var ready = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_SetMainReady");
            var init = (delegate* unmanaged[Cdecl]<uint, byte>)Sym("SDL_Init");
            var quit = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_Quit");
            var get = (delegate* unmanaged[Cdecl]<int*, uint*>)Sym("SDL_GetGamepads");
            var free = (delegate* unmanaged[Cdecl]<void*, void>)Sym("SDL_free");
            var open = (delegate* unmanaged[Cdecl]<uint, nint>)Sym("SDL_OpenGamepad");
            var close = (delegate* unmanaged[Cdecl]<nint, void>)Sym("SDL_CloseGamepad");
            var name = (delegate* unmanaged[Cdecl]<nint, nint>)Sym("SDL_GetGamepadName");
            var updateGamepads = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_UpdateGamepads");
            var clock = (delegate* unmanaged[Cdecl]<ulong>)Sym("SDL_GetTicksNS");
            var read = (delegate* unmanaged[Cdecl]<nint, ulong*, float*, int>)Sym("OneClick_ReadMotion");
            var preview = (delegate* unmanaged[Cdecl]<nint, float*, int>)Sym("OneClick_TestMotion");
            var pump = (delegate* unmanaged[Cdecl]<void>)Sym("SDL_PumpEvents");
            var axis = (delegate* unmanaged[Cdecl]<nint, int, short>)Sym("SDL_GetGamepadAxis");
            var button = (delegate* unmanaged[Cdecl]<nint, int, byte>)Sym("SDL_GetGamepadButton");
            var joystickEvents = (delegate* unmanaged[Cdecl]<byte, void>)Sym("SDL_SetJoystickEventsEnabled");
            var padEvents = (delegate* unmanaged[Cdecl]<byte, void>)Sym("SDL_SetGamepadEventsEnabled");
            var error = (delegate* unmanaged[Cdecl]<nint>)Sym("SDL_GetError");
            var pads = new Dictionary<uint, Pad>();

            // Switching from XInput to a gyro-capable mode normally registers a
            // new SDL device. Keep state only for IDs that are still present.
            bool RefreshPads()
            {
                bool opened = false;
                int count = 0;
                uint* ids = get(&count);
                if (ids == null) throw new IOException(Marshal.PtrToStringUTF8(error()));
                try
                {
                    var connected = new ReadOnlySpan<uint>(ids, count);
                    foreach (uint id in pads.Keys.ToArray())
                    {
                        if (connected.Contains(id)) continue;
                        if (pads.Remove(id, out var pad) && pad.Handle != 0) close(pad.Handle);
                    }
                    foreach (uint id in connected)
                    {
                        if (pads.TryGetValue(id, out var existing) && existing.Handle != 0) continue;
                        var handle = open(id);
                        opened |= handle != 0;
                        string? title = handle == 0 ? null : Marshal.PtrToStringUTF8(name(handle));
                        string label = string.IsNullOrWhiteSpace(title) ? "未知手柄" : title.Trim().ReplaceLineEndings(" ");
                        pads[id] = new Pad(handle, label) { Sensor = -1 };
                    }
                }
                finally { free(ids); }
                return opened;
            }

            ready();
            try
            {
                if (init(0x2000) == 0) throw new IOException(Marshal.PtrToStringUTF8(error())); // SDL_INIT_GAMEPAD
                joystickEvents(0);
                padEvents(0);
                var timer = Stopwatch.StartNew();
                long scanAt = 0, updateAt = 0, deadline = 5000;
                bool seen = false;
                float* gyro = stackalloc float[3];
                float* stick = stackalloc float[2];
                while (true)
                {
                    pump();
                    updateGamepads();
                    long elapsed = timer.ElapsedMilliseconds;
                    if (elapsed >= scanAt || elapsed >= deadline)
                    {
                        // Leave time to release, calibrate and aim after a hot
                        // plug. Repeated disconnects must not prolong it forever.
                        if (RefreshPads() && update != null) deadline = Math.Min(12000, elapsed + 8000);
                        seen |= pads.Count > 0;
                        scanAt = elapsed + 250;
                    }
                    foreach (var p in pads.Values)
                    {
                        if (p.Handle == 0) continue;
                        ulong time = 0;
                        int status = read(p.Handle, &time, gyro);
                        if (status > 0) p.Observe(status, time, gyro[0], gyro[1], gyro[2]);
                        else p.Observe(status, 0, 0, 0, 0);
                        if (status < 0) continue;
                        bool calibrated = preview(p.Handle, stick) == 1;
                        p.Preview(calibrated, stick[0], stick[1]);
                        p.ReadStick(axis(p.Handle, 4), axis(p.Handle, 2), axis(p.Handle, 3));
                        for (int i = 16; i <= 19; i++) p.Paddle |= button(p.Handle, i) != 0;
                    }
                    if (elapsed >= deadline) break;
                    if (update != null && elapsed >= updateAt)
                    {
                        ulong tick = clock();
                        string state = pads.Count == 0
                            ? seen ? "手柄已断开，等待重新连接" : "等待连接手柄"
                            : string.Join(Environment.NewLine, pads.Values.Select((p, i) =>
                                (pads.Count > 1 ? $"手柄 {i+1} · " : "") + p.Live(tick, mode)));
                        update($"检测中 · 剩余 {(deadline - elapsed + 999) / 1000} 秒{Environment.NewLine}{state}");
                        updateAt = elapsed + 150;
                    }
                    Thread.Sleep(8);
                }
                if (pads.Count == 0)
                    return seen ? "手柄已断开。重新连接后点击「检测手柄」重试。" : "没有检测到游戏手柄。连接后点击「检测手柄」重试。";
                ulong now = clock();
                return string.Join(Environment.NewLine, pads.Values.Select((p, i) =>
                    (pads.Count > 1 ? $"手柄 {i+1} · " : "") + p.Report(now, mode)));
            }
            finally
            {
                foreach (var pad in pads.Values) if (pad.Handle != 0) close(pad.Handle);
                quit();
            }
        }
        finally { NativeLibrary.Free(lib); }
    }
}
