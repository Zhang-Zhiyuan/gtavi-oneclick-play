using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace LarpManager;

internal sealed class TrainerSpawns : IDisposable
{
    internal const string Variable = "GTAVI_ONECLICK_TRAINER_SESSION";
    const long ResultMask = 0x7000000000000000L;
    const long Submitted = 0x2000000000000000L, Occupied = 0x3000000000000000L, Failed = 0x4000000000000000L;
    static readonly uint[] Weapons = [0xB46F4EFE, 0x5875B5DC, 0x2E40179C, 0x9B877501, 0x5DD5E66D, 0xF6F083A9];
    readonly MemoryMappedFile map;
    readonly MemoryMappedViewAccessor view;
    readonly EventWaitHandle wake;
    readonly TrainerCommandFile file;
    long lastTicket;

    internal TrainerSpawns(string trainerFolder, ProcessStartInfo start, Guid session)
    {
        file = new TrainerCommandFile(trainerFolder);
        file.Clear();
        string name = @"Local\GTAVI-OneClick-Trainer-" + session.ToString("N");
        map = MemoryMappedFile.CreateNew(name, sizeof(long));
        try
        {
            view = map.CreateViewAccessor(0, sizeof(long));
            try { wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-Wake"); }
            catch { view.Dispose(); throw; }
        }
        catch { map.Dispose(); throw; }
        start.Environment[Variable] = name;
    }

    // A single aligned word contains the action and its acknowledgement. A late
    // result must never overwrite cancellation or the player's next choice.
    unsafe ref long Slot => ref *(long*)view.SafeMemoryMappedViewHandle.DangerousGetHandle();
    internal static string? Command(long ticket)
    {
        uint id = (uint)ticket;
        int kind = (int)(ticket >> 32) & 15;
        if (kind == 1 && Weapons.Contains(id)) return $"wfit 0x{id:X8} 0";
        return null;
    }
    internal void Poll(Action<string> log)
    {
        long word = Interlocked.Read(ref Slot);
        long ticket = word & ~ResultMask;
        if (ticket == lastTicket) return;
        file.Clear();
        if (ticket == 0 || (word & ResultMask) != 0) { lastTicket = 0; return; }
        long result = Failed;
        string? command = Command(ticket);
        try
        {
            if (command != null && Interlocked.Read(ref Slot) == ticket)
                result = file.Publish(command) ? Submitted : Occupied;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log("修改器操作失败。" + ex.Message); }
        lastTicket = ticket;
        if (command != null) log($"修改器 {command} · " + (result == Submitted ? "已提交" : result == Occupied ? "已有命令文件" : "提交失败"));
        if (Interlocked.CompareExchange(ref Slot, ticket | result, ticket) != ticket)
            file.Clear();
    }
    internal async Task RunUntilExit(Task exited, Action<string> log)
    {
        var gate = new object();
        bool stopped = false;
        var registration = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) =>
        {
            lock (gate)
            {
                if (stopped) return;
                try { Poll(log); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    long word = Interlocked.Read(ref Slot);
                    if (word != 0 && (word & ResultMask) == 0)
                        Interlocked.CompareExchange(ref Slot, word | Failed, word);
                    log("修改器操作失败。" + ex.Message);
                }
            }
        }, null, Timeout.Infinite, false);
        try { await exited.ConfigureAwait(false); }
        finally
        {
            lock (gate) stopped = true;
            registration.Unregister(null);
        }
    }
    public void Dispose()
    {
        try { file.Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Retry at the next launch. */ }
        finally { wake.Dispose(); view.Dispose(); map.Dispose(); }
    }
}
