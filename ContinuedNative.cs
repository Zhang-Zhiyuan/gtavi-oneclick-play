using System.Diagnostics;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    const string ContinuedNativeRunner = @"native\vodka-native.exe";
    static readonly string[] ContinuedNativeFiles =
    [
        ContinuedNativeRunner, @"native\hustler.exe", @"native\hustler_game.dll",
        @"native\shadermaker.exe", @"native\packtool.exe"
    ];

    // Match Continued's process/native.rs. The helper checks the actual D3D12 feature set
    // before preparing any shaders. Keep Legacy independent of all five optional files.
    internal string? ContinuedNativeIssue(VodkaBuild? build, GraphicsCard? card)
    {
        if (Engine != "continued") return "此渲染器仅适用于 Vodka Continued。";
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19045))
            return "Native 需要 Windows 10 22H2 或更高版本，请使用 Legacy。";
        if (card == null || card.Platform == GpuPlatform.Nvidia && !Hardware.SupportsDlss(card.Name) ||
            card.Platform == GpuPlatform.Amd && !Regex.IsMatch(card.Name, @"\bRadeon\s+RX\s*9\d{3}\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return "Native 需要 GeForce RTX 或 Radeon RX 9000 系列，其他显卡请使用 Legacy。";
        if (build == null || ReleaseInfo.CompareVersions(build.Tag, "v1.1.4") < 0)
            return "请先部署包含 Native 的 Vodka Continued 1.1.4 或更新正式版。";
        try
        {
            var path = BuildPath(build);
            if (ContinuedNativeFiles.All(file => HasBytes(Path.Combine(path, file))) && HasBytes(Path.Combine(path, Inventory)))
                return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return "Native 组件不完整或无法读取，请校验并修复 Vodka Continued，或切换至 Legacy。";
    }

    internal bool IsContinuedNativeCommand(VodkaBuild build, ProcessStartInfo start) =>
        Engine == "continued" && start.ArgumentList.Count >= 3 &&
        start.ArgumentList[0] == "play" && start.ArgumentList[2] == "--hosted" &&
        string.Equals(start.FileName, Path.Combine(BuildPath(build), ContinuedNativeRunner), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(start.WorkingDirectory, BuildPath(build), StringComparison.OrdinalIgnoreCase) &&
        start.Environment.TryGetValue("VODKA_NATIVE_ROOT", out var native) &&
        string.Equals(native, Path.Combine(CacheFor(build), "native"), StringComparison.OrdinalIgnoreCase);

    // MFG 1.8.1 derives its UI location from the game EXE. The hosted helper publishes
    // a new generation in 'current' only after it has finished preparing the shaders.
    static string? NativeGeneration(string nativeRoot)
    {
        string current = Path.Combine(nativeRoot, "current");
        LocalFiles.NoLinks(current);
        if (!File.Exists(current)) return null;
        if (new FileInfo(current).Length > 1024) throw new InvalidDataException("Native 版本记录过大。");
        string? id = File.ReadLines(current).FirstOrDefault();
        if (id?.Length != 32 || !Guid.TryParseExact(id, "N", out _))
            throw new InvalidDataException("Native 版本目录无效。");
        string generation = LocalFiles.Inside(nativeRoot, id);
        return HasBytes(Path.Combine(generation, "larp.exe")) ? generation : null;
    }

    // Capture this before the upstream helper can switch the current generation.
    internal string? ContinuedMenuSource(VodkaBuild build)
    {
        if (Engine != "continued") return null;
        try
        {
            var current = NativeGeneration(Path.Combine(CacheFor(build), "native"));
            if (build.Rollback == null || current != null &&
                (File.Exists(Path.Combine(current, "MFG-Unlocker", MfgMenu)) || File.Exists(Path.Combine(current, MfgMenu))))
                return current;
            return NativeGeneration(Path.Combine(CacheFor(build.Rollback), "native"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return null; }
    }

    internal static string? PrepareContinuedNativeMenu(string nativeRoot, string? trainerKey, string? source = null,
        IReadOnlySet<string>? hookKeys = null)
    {
        try
        {
            var generation = NativeGeneration(nativeRoot);
            if (generation == null) return null;
            if (source != null && !source.Equals(generation, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var name in new[] { MfgMenu, MfgLayout })
                {
                    string file = Path.Combine(generation, "MFG-Unlocker", name);
                    LocalFiles.NoLinks(file);
                    // A root INI is an import queued by MFG. Leave either existing form alone.
                    if (File.Exists(file) || File.Exists(Path.Combine(generation, name))) continue;
                    string prior = Path.Combine(source, "MFG-Unlocker", name);
                    LocalFiles.NoLinks(prior);
                    if (new FileInfo(prior) is not { Exists:true, Length: > 0 and <= 1048576 }) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.Copy(prior, file, overwrite:false);
                }
            }
            return PrepareMfgMenu(generation, trainerKey, useModFolder:true, hookKeys);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "无法设置 Native 插帧菜单，保留原文件。" + ex.Message;
        }
    }

    void ConfigureContinuedNative(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card,
        string game, string console, string budget)
    {
        if (ContinuedNativeIssue(build, card) is {} issue) throw new IOException(issue);
        string path = BuildPath(build);
        Dictionary<string, string> inventory;
        try
        {
            inventory = new(LocalFiles.Read<Dictionary<string, string>>(Path.Combine(path, Inventory)), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or ArgumentException)
        {
            throw new InvalidDataException("Native 安装清单异常，请校验并修复 Vodka Continued。", ex);
        }
        foreach (string relative in ContinuedNativeFiles)
            if (!inventory.TryGetValue(relative, out var digest) ||
                !string.Equals(LocalFiles.Hash(Path.Combine(path, relative)), digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Native 组件已变化，请校验并修复 Vodka Continued。" + relative);

        // Hosted play inherits the shared data, controls, graphics, frame-generation and
        // mods environment. Standalone play and --mods would use a separate player profile.
        string native = Path.Combine(CacheFor(build), "native");
        foreach (var name in new[] { "cache", "current", "current.new", "session.lock" })
            LocalFiles.NoLinks(Path.Combine(native, name));
        start.FileName = Path.Combine(path, ContinuedNativeRunner);
        var env = start.Environment;
        env["VODKA_NATIVE_ROOT"] = native;
        env["LARP_CONSOLE"] = console == "series-x" ? "series-x" : "series-s";
        if (budget != "default") env["LARP_STREAM_BUDGET_MB"] = budget;
        var args = start.ArgumentList;
        args.Clear();
        args.Add("play");
        args.Add(game);
        args.Add("--hosted");
        if (card.Platform == GpuPlatform.Nvidia) args.Add("--nvidia");
        if (!env.ContainsKey("LARP_LAZY_PIPELINES")) args.Add("--warmup-learned");
        if (input == "pad") args.Add("--controller-only=" + env["LARP_PROMPTS"]);
    }
}
