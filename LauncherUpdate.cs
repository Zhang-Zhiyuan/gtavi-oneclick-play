using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LarpManager;

internal sealed record LauncherOffer(string Tag, long AssetId, long Bytes, string Sha256, DateTimeOffset Checked)
{
    internal bool Valid => LauncherUpdate.VersionOf(Tag) != null && AssetId >= 0 && Bytes is > 0 and <= GitHubReleases.MaxAsset &&
        GitHubReleases.ValidHash(Sha256);
    internal bool IsNewer => LauncherUpdate.VersionOf(Tag) > LauncherUpdate.Current;
}

internal sealed class LauncherUpdate(Releases releases)
{
    internal const string Asset = "GTAVI-OneClick-Play-win-x64.exe";
    internal const string Page = "https://github.com/" + GitHubReleases.Launcher + "/releases/latest";
    internal static readonly Version Current = typeof(LauncherUpdate).Assembly.GetName().Version!;
    static string CachedExe(string home) => Path.Combine(home, "launcher-update", Asset);
    string Index => Path.Combine(releases.Home, "launcher-release.json");
    internal static Version? VersionOf(string? tag)
    {
        if (tag == null || tag.Length is < 6 or > 42 || tag[0] != 'v' || !Version.TryParse(tag.AsSpan(1), out var result) ||
            result.Build < 0 || tag != "v" + result) return null;
        return new Version(result.Major, result.Minor, result.Build, Math.Max(0, result.Revision));
    }
    internal static bool Recent(DateTimeOffset checkedAt)
    {
        var age = DateTimeOffset.UtcNow - checkedAt;
        return age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(15);
    }
    internal LauncherOffer? Cached()
    {
        try { var item = LocalFiles.Read<LauncherOffer>(Index); return item.Valid ? item : null; }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }
    internal async Task<LauncherOffer> Check(CancellationToken ct)
    {
        var result = await releases.Feed.Find(GitHubReleases.Launcher, false, t => VersionOf(t) != null,
            (t, n) => VersionOf(t) != null && n == Asset, ct).ConfigureAwait(false);
        var item = new LauncherOffer(result.Tag, result.Id, result.Bytes, result.Sha256, DateTimeOffset.UtcNow);
        ct.ThrowIfCancellationRequested();
        LocalFiles.Save(Index,item);
        return item;
    }

    static Version InstalledVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        if (info.ProductName != "GTAVI 一键玩" || info.OriginalFilename != "GTAVI 一键玩.dll" ||
            !Version.TryParse(info.FileVersion, out var version))
            throw new InvalidDataException("文件不是 GTAVI 一键玩 Windows 启动器。");
        return version;
    }
    internal async Task<string> Download(LauncherOffer offer, IProgress<WorkProgress> progress, CancellationToken ct)
    {
        if (!offer.Valid || !offer.IsNewer) throw new InvalidDataException("当前没有可安装的新版启动器。");
        string dest = CachedExe(releases.Home);
        LocalFiles.NoLinks(dest);
        if (File.Exists(dest) && new FileInfo(dest).Length == offer.Bytes)
        {
            using var cached = File.OpenRead(dest);
            if (Convert.ToHexString(await SHA256.HashDataAsync(cached, ct).ConfigureAwait(false)).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase) &&
                InstalledVersion(dest) == VersionOf(offer.Tag)) return dest;
        }
        var file = new GitHubAsset(offer.Tag, false, default, Asset, offer.AssetId, offer.Bytes, offer.Sha256, "");
        await releases.Feed.Download(GitHubReleases.Launcher, file, dest, progress, ct).ConfigureAwait(false);
        if (InstalledVersion(dest) != VersionOf(offer.Tag)) throw new InvalidDataException("启动器文件版本与 Release 标签不一致。");
        return dest;
    }

    static string EventName(string nonce, string phase) => @"Local\GTAVI-OneClick-" + nonce + "-" + phase;
    static string ErrorFile => Path.Combine(LocalFiles.UserFolder, "launcher-update", "last-error.txt");
    static Process Start(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("未能启动更新程序。");
    }
    static bool Signalled(EventWaitHandle signal, Process process, CancellationToken ct, int seconds)
    {
        var elapsed = Stopwatch.StartNew();
        do
        {
            ct.ThrowIfCancellationRequested();
            if (signal.WaitOne(100)) return true;
            if (process.HasExited) return false;
        } while (elapsed.Elapsed < TimeSpan.FromSeconds(seconds));
        return false;
    }
    // The helper must open the original process and prepare its replacement before the GUI exits.
    internal static void HandOff(string cached, LauncherOffer offer, CancellationToken ct)
    {
        if (!offer.Valid || !offer.IsNewer || !string.Equals(cached, CachedExe(LocalFiles.UserFolder), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("待更新启动器的路径或版本无效。");
        LocalFiles.NoLinks(cached);
        using var image = File.OpenRead(cached);
        if (image.Length != offer.Bytes || !Convert.ToHexString(SHA256.HashData(image)).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase) ||
            InstalledVersion(cached) != VersionOf(offer.Tag)) throw new InvalidDataException("启动器文件在安装前发生了变化。");
        string nonce = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(nonce,"ready"));
        using var commit = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(nonce,"commit"));
        using var parent = Process.GetCurrentProcess();
        var started = DateTime.UtcNow;
        ct.ThrowIfCancellationRequested();
        using var helper = Start(cached, "--apply-launcher-update", parent.Id.ToString(CultureInfo.InvariantCulture),
            parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), nonce, offer.Sha256);
        if (!Signalled(ready,helper,ct,90))
        {
            string message = File.Exists(ErrorFile) && File.GetLastWriteTimeUtc(ErrorFile) >= started.AddSeconds(-1)
                ? File.ReadAllText(ErrorFile) : "更新准备失败，请检查启动器目录的写入权限。";
            throw new IOException(message);
        }
        ct.ThrowIfCancellationRequested();
        commit.Set();
    }

    internal static int Apply(string[] args)
    {
        if (args is not ["--apply-launcher-update", var id, var began, var nonce, var digest] ||
            !int.TryParse(id, out int pid) || !long.TryParse(began, out long ticks) || !Guid.TryParseExact(nonce,"N",out _) ||
            !GitHubReleases.ValidHash(digest)) return 2;
        bool committed = false;
        string? stage = null, old = null, target = null, original = null;
        Mutex? guard = null;
        bool ownsGuard = false;
        try
        {
            string cached = Environment.ProcessPath!;
            if (!string.Equals(cached, CachedExe(LocalFiles.UserFolder), StringComparison.OrdinalIgnoreCase)) return 2;
            using var ready = EventWaitHandle.OpenExisting(EventName(nonce,"ready"));
            using var commit = EventWaitHandle.OpenExisting(EventName(nonce,"commit"));
            using var parent = Process.GetProcessById(pid);
            if (parent.StartTime.ToUniversalTime().Ticks != ticks) return 2;
            target = parent.MainModule!.FileName;
            LocalFiles.NoLinks(target);
            LocalFiles.NoLinks(cached);
            if (InstalledVersion(target) >= Current || InstalledVersion(cached) != Current) throw new IOException("本机版本已变化，请重新检查更新。");
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant())));
            guard = new Mutex(false, @"Local\GTAVI-OneClick-update-" + key);
            try { ownsGuard=guard.WaitOne(0); }
            catch (AbandonedMutexException) { ownsGuard=true; }
            if (!ownsGuard) throw new IOException("已有另一个启动器正在更新此文件。");
            original = LocalFiles.Hash(target);
            string prefix = Path.Combine(Path.GetDirectoryName(target)!, ".gtavi-update-" + nonce);
            string temporary = prefix + ".tmp";
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stage = temporary;
                using var input = File.OpenRead(cached);
                input.CopyTo(output);
                output.Flush(true);
            }
            if (!LocalFiles.Hash(stage).Equals(digest,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("待安装的启动器校验失败。");
            ready.Set();
            if (!commit.WaitOne(TimeSpan.FromSeconds(30))) return 3;
            committed = true;
            if (!parent.WaitForExit(60000)) throw new IOException("旧启动器仍在运行，更新尚未安装。");
            if (LocalFiles.Hash(target) != original) throw new IOException("启动器文件已被其他程序更改。");
            old = prefix + ".previous";
            File.Replace(stage,target,old,true);
            using var opened = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(nonce,"opened"));
            using var next = Start(target,"--launcher-updated",nonce,Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (!Signalled(opened,next,CancellationToken.None,75))
            {
                if (!next.HasExited)
                    throw new IOException("新版仍在启动，已保留旧版副本 " + old);
                throw new IOException("新版主窗口未能打开。");
            }
            File.Delete(old);
            return 0;
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            if (committed && target != null && original != null)
            {
                try
                {
                    if (!ImageRunning(target) && RestoreOriginal(target,original,old,digest))
                    {
                        using var restored = Start(target);
                        message += " 已重新打开原版启动器。";
                    }
                }
                catch (Exception restoreError) { message += " 旧版副本保存在 " + old + "。" + restoreError.Message; }
            }
            try { LocalFiles.Text(ErrorFile,message); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (committed) System.Windows.MessageBox.Show(message,"启动器更新",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
            return 1;
        }
        finally
        {
            if (ownsGuard) guard!.ReleaseMutex();
            guard?.Dispose();
            try { if (stage != null && File.Exists(stage)) File.Delete(stage); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
    internal static bool RestoreOriginal(string target, string previousHash, string? backup, string expectedHash)
    {
        LocalFiles.NoLinks(target);
        string? current;
        try { current=LocalFiles.Hash(target); }
        catch (FileNotFoundException) { current=null; }
        if (string.Equals(current,previousHash,StringComparison.OrdinalIgnoreCase)) return true;
        if (current!=null && !current.Equals(expectedHash,StringComparison.OrdinalIgnoreCase)) return false;
        if (backup==null || !File.Exists(backup)) return false;
        LocalFiles.NoLinks(backup);
        if (!LocalFiles.Hash(backup).Equals(previousHash,StringComparison.OrdinalIgnoreCase)) return false;
        // If a different installation reappears, never overwrite it on the missing-file path.
        if (current==null) File.Move(backup,target,overwrite:false);
        else File.Replace(backup,target,null,true);
        return true;
    }
    static bool ImageRunning(string path)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            using (p)
                try { if (string.Equals(LocalFiles.ProcessImagePath(p),path,StringComparison.OrdinalIgnoreCase)) return true; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { return true; }
        return false;
    }
    internal static void Opened(string nonce, int helperId)
    {
        if (!Guid.TryParseExact(nonce,"N",out _)) return;
        string cached = CachedExe(LocalFiles.UserFolder);
        Process? helper = null;
        try
        {
            using var signal = EventWaitHandle.OpenExisting(EventName(nonce,"opened"));
            helper = Process.GetProcessById(helperId);
            if (!string.Equals(helper.MainModule?.FileName,cached,StringComparison.OrdinalIgnoreCase)) { helper.Dispose(); return; }
            signal.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { helper?.Dispose(); return; }
        _ = Task.Run(() =>
        {
            using var worker = helper;
            try
            {
                if (!worker.WaitForExit(90000)) return;
                LocalFiles.NoLinks(cached);
                if (File.Exists(cached) && LocalFiles.Hash(cached) == LocalFiles.Hash(Environment.ProcessPath!)) File.Delete(cached);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
    }
}
