using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using LarpManager;

internal static class TrainerSpawnChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        Console.WriteLine("PASS " + detail);
    }
    internal static void Run(string home)
    {
        TrainerCommandFileChecks.Run(home);
        string trainer = Path.Combine(home, "游戏桥测试");
        string folder = Path.Combine(trainer, "mods", "Kerosene");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "lab.run");
        var start = new ProcessStartInfo();
        using var worker = new TrainerSpawns(trainer, start, Guid.NewGuid());
        string name = start.Environment[TrainerSpawns.Variable]!;
        using var map = MemoryMappedFile.OpenExisting(name);
        using var client = map.CreateViewAccessor(0, sizeof(long));
        void Poll(long value) { client.Write(0, value); worker.Poll(_ => { }); }

        const long first = (1L << 36) | (1L << 32) | 0xB46F4EFE;
        Poll(first);
        Check(client.ReadInt64(0) >> 60 == 2 && File.ReadAllText(path).Contains("wfit 0xB46F4EFE 0"),
            "the native menu request reaches the host with the keep-existing-weapons option");
        string delivered = File.ReadAllText(path);
        worker.Poll(_ => { });
        Check(File.ReadAllText(path) == delivered, "polling an acknowledged ticket does not deliver it twice");
        Poll(0);
        Check(!File.Exists(path), "clearing the native menu request releases its host file");
        File.WriteAllText(path, "# my own lab script\n");
        Poll(first + (1L << 36));
        Check(client.ReadInt64(0) >> 60 == 3 && File.ReadAllText(path) == "# my own lab script\n",
            "a user-owned command file is reported as busy and preserved");
        Poll(0);
        Poll((4L << 36) | (1L << 32) | 0xBAADF00D);
        Check(client.ReadInt64(0) >> 60 == 4 && File.ReadAllText(path) == "# my own lab script\n",
            "a request outside the curated catalogue cannot run a command");
        Check(TrainerSpawns.Command((2L << 32) | 0xB46F4EFE) == null, "another command kind cannot dispatch a weapon");
        Check(TrainerSpawns.Command((3L << 32) | 0xB46F4EFE) == null,
            "even a valid weapon cannot request a weapon-replacement operation");

        // Exercise the same event-driven worker the launcher runs for the whole game.
        File.Delete(path);
        using var signal = EventWaitHandle.OpenExisting(name + "-Wake");
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = worker.RunUntilExit(exited.Task, _ => { });
        try
        {
            client.Write(0, first + (5L << 36)); signal.Set();
            Check(SpinWait.SpinUntil(() => client.ReadInt64(0) >> 60 == 2, 3000) && File.Exists(path),
                "a menu signal wakes the running game worker to deliver the selection");
            client.Write(0, 0L); signal.Set();
            Check(SpinWait.SpinUntil(() => !File.Exists(path), 3000), "completion wakes the worker to release the file");
        }
        finally { exited.SetResult(); running.GetAwaiter().GetResult(); }
    }
}
