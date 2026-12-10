using System.IO.Compression;
using System.Security.Cryptography;

namespace LarpManager;

internal static class StoryTrainer
{
    internal const string Version = "0.10.1-alpha";
    internal const string LaunchVariable = "LARP_ONECLICK_KEROSENE";
    const string PackageUrl = "https://github.com/ACDevkit/Kerosene/releases/download/v0.10.1-alpha/Kerosene-0.10.1-alpha-larp.zip";
    const string PackageHash = "eae4d5c6810efa65087279b0241fba6a45cdfaa9b43cee0549d60d37d0fef537";
    const int PackageBytes = 2720281;
    const string PluginHash = "f04c2167785f5db2a87c5d74abf32a1324bbd65ec05a0ca7735394cdb024fbdd";
    const string HostHash = "becfed30ab81b0c15228c0e2239da8719f4ddd421baacf4a21e88857a420dd36";
    static readonly HttpClient Downloads = new() { MaxResponseContentBufferSize = PackageBytes, Timeout = TimeSpan.FromSeconds(90) };

    internal readonly record struct State(bool Installed, bool Enabled, bool Healthy);
    internal static string Folder(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "kerosene");
    internal static bool Enabled(string root) => File.Exists(Path.Combine(Folder(root), "enabled"));

    static bool FilesMatch(string dir)
    {
        bool Matches(string file, string hash)
        {
            var path = Path.Combine(dir, "mods", file);
            LocalFiles.NoLinks(path);
            return File.Exists(path) && LocalFiles.Hash(path) == hash;
        }
        var locale = Path.Combine(dir, "mods", "Kerosene", "locales", "zh-CN.ini");
        LocalFiles.NoLinks(locale);
        return Matches("Kerosene.asi", PluginHash) && Matches("ViceHook.dll", HostHash) && File.Exists(locale);
    }

    internal static State Read(string root)
    {
        var dir = Folder(root);
        var receipt = Path.Combine(dir, "package.txt");
        LocalFiles.NoLinks(receipt);
        if (!Directory.Exists(dir)) return default;
        var package = File.Exists(receipt) ? File.ReadAllText(receipt).Trim() : "";
        if (!package.StartsWith("Kerosene ", StringComparison.Ordinal))
            throw new IOException("修改器目录中有其他文件，启动器无法接管该目录。");
        bool healthy;
        try { healthy = package == "Kerosene " + Version &&
            !File.Exists(Path.Combine(dir, "repair.pending")) && FilesMatch(dir); }
        catch (IOException) { healthy = false; }
        catch (UnauthorizedAccessException) { healthy = false; }
        return new(true, Enabled(root), healthy);
    }

    static string CompatibleEngine(string root)
    {
        var original = Path.Combine(root, "bin", "larp.exe");
        string engine = File.Exists(original) ? ManagedRuntime.EnginePath(root, original, "60") : original;
        if (!ManagedRuntime.IsEngine(root, engine))
            throw new IOException("此修改器需要启动器配套的 NVIDIA 或 AMD 版 LARP v1.3.0。");
        return engine;
    }

    static void CheckOtherHosts(string root, string engine)
    {
        var folders = new[] { Path.Combine(root, "mods"), Path.Combine(root, "bin", "mods"),
            Path.Combine(Path.GetDirectoryName(engine)!, "mods"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", "mods") };
        foreach (var dir in folders)
            foreach (var name in new[] { "ViceHook.dll", "Kerosene.asi", TrainerQuickTools.FileName })
                if (File.Exists(Path.Combine(dir, name)))
                    throw new IOException("检测到另一份 " + Path.Combine(dir, name) + "。同名组件只能加载一份，可停用启动器里的修改器。");
    }

    internal static void ConfigureLaunch(string root, System.Diagnostics.ProcessStartInfo start)
    {
        if (!Enabled(root) || !ManagedRuntime.IsEngine(root, start.FileName)) return;
        if (!Read(root).Healthy) throw new IOException("故事模式修改器文件不完整，请先修复或停用修改器。");
        CheckOtherHosts(root, start.FileName);
        start.Environment[LaunchVariable] = "1";
    }

    internal static void SetEnabled(string root, bool on)
    {
        using var guard = LocalFiles.Lock(root);
        var state = Read(root);
        if (!state.Installed) throw new IOException("请先安装故事模式修改器。");
        var flag = Path.Combine(Folder(root), "enabled");
        LocalFiles.NoLinks(flag);
        if (on)
        {
            if (!state.Healthy) throw new IOException("请先修复修改器文件。");
            CheckOtherHosts(root, CompatibleEngine(root));
            LocalFiles.Text(flag, "1\n");
        }
        else File.Delete(flag);
    }

    // Called with the install lock held, while no engine is using the private mod directory.
    internal static void PrepareForLaunch(string root, System.Diagnostics.ProcessStartInfo start)
    {
        if (start.Environment.TryGetValue(LaunchVariable, out var on) && on == "1" && ManagedRuntime.IsEngine(root, start.FileName))
            TrainerQuickTools.Ensure(Folder(root));
    }

    static bool PackageMod(string name) => name is "mods/Kerosene.asi" or "mods/ViceHook.dll" ||
        (name.StartsWith("mods/Kerosene/", StringComparison.Ordinal) && Path.GetExtension(name) is ".ini" or ".png" or ".txt");

    internal static async Task Install(string root, IProgress<WorkProgress> progress, CancellationToken token, HttpClient? client = null)
    {
        using var guard = LocalFiles.Lock(root);
        var engine = CompatibleEngine(root);
        var before = Read(root);
        if (before.Installed) LocalFiles.RequireStopped(root);
        if (!before.Installed || before.Enabled) CheckOtherHosts(root, engine);
        progress.Report(new("正在下载 Kerosene " + Version + "…", -1));
        var bytes = await (client ?? Downloads).GetByteArrayAsync(PackageUrl, token).ConfigureAwait(false);
        if (bytes.Length != PackageBytes || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(PackageHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Kerosene 下载文件与发布版本的 SHA-256 不符。");

        var target = Folder(root);
        var stage = Path.Combine(root, LocalFiles.PrivateFolder, "kerosene-stage-" + Guid.NewGuid().ToString("N"));
        LocalFiles.NoLinks(stage);
        Directory.CreateDirectory(stage);
        try
        {
            progress.Report(new("正在校验并安装修改器…", -1));
            using var archive = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
            var files = archive.Entries.Where(e => e.Name.Length > 0 && PackageMod(e.FullName)).ToArray();
            foreach (var entry in files)
            {
                token.ThrowIfCancellationRequested();
                var file = LocalFiles.Inside(stage, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                entry.ExtractToFile(file);
            }
            if (!FilesMatch(stage)) throw new InvalidDataException("修改器组件校验失败。");
            token.ThrowIfCancellationRequested();
            var settings = Path.Combine("mods", "Kerosene", "settings.ini");
            const string defaults = "language=zh-CN\nmenu_key=Home\n";
            string receipt = "Kerosene " + Version + "\n";
            if (!before.Installed)
            {
                TrainerQuickTools.Ensure(stage);
                LocalFiles.Text(Path.Combine(stage, settings), defaults);
                LocalFiles.Text(Path.Combine(stage, "package.txt"), receipt);
                LocalFiles.Text(Path.Combine(stage, "enabled"), "1\n");
                Directory.Move(stage, target);
            }
            else
            {
                TrainerQuickTools.Ensure(target, repair: true);
                // After an interrupted repair the next launch offers repair or disable.
                var pending = Path.Combine(target, "repair.pending");
                LocalFiles.Text(pending, "1\n");
                foreach (var entry in files)
                {
                    token.ThrowIfCancellationRequested();
                    var name = entry.FullName;
                    LocalFiles.CopyAtomic(LocalFiles.Inside(stage, name), LocalFiles.Inside(target, name));
                }
                if (!File.Exists(Path.Combine(target, settings))) LocalFiles.Text(Path.Combine(target, settings), defaults);
                LocalFiles.Text(Path.Combine(target, "package.txt"), receipt);
                File.Delete(pending);
            }
        }
        finally { SaveManager.RemoveTree(stage); }
    }
}
