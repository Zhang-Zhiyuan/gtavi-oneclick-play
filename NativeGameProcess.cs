using System.Diagnostics;

namespace LarpManager;

// Continued supervises a game process in <native root>\<generation>\larp.exe.
// A renderer restart may replace that process while the supervisor stays alive.
internal sealed class NativeGameProcess(string root) : IDisposable
{
    Process? current;
    int rejected;
    long retry;
    internal static bool Matches(string root, string? file) =>
        file != null && Path.GetFileName(file).Equals("larp.exe", StringComparison.OrdinalIgnoreCase) &&
        Path.GetDirectoryName(file) is {} dir && Guid.TryParseExact(Path.GetFileName(dir), "N", out _) &&
        string.Equals(Path.GetDirectoryName(dir), root, StringComparison.OrdinalIgnoreCase);

    internal bool Owns(int pid)
    {
        if (pid <= 0 || pid == rejected && Environment.TickCount64 < retry) return false;
        Process? candidate = null;
        try
        {
            if (current?.Id == pid && !current.HasExited) return true;
            candidate = Process.GetProcessById(pid);
            if (!candidate.HasExited && Matches(root, LocalFiles.ProcessImagePath(candidate)) && !candidate.HasExited)
            {
                current?.Dispose();
                current = candidate;
                candidate = null;
                return true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { candidate?.Dispose(); }
        rejected = pid;
        retry = Environment.TickCount64 + 750;
        return false;
    }

    public void Dispose() => current?.Dispose();
}
