using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    internal sealed class InvalidSetupConfig(string path, Exception? inner = null)
        : IOException($"无法读取 Anachronic 准备配置「{path}」。", inner);

    // The verified ZIP contains the setup tools. Get Ready creates larp.exe and
    // render.pack locally, after the player has chosen a game and accepted the licences.
    static readonly string[] AnachronicFiles = [
        "Anachronic.exe", @"bin\hustler.exe", @"bin\hustler_game.dll",
        @"bin\shadermaker.exe", @"bin\texturepacker.exe"
    ];
    static readonly string[] AnachronicPreparedFiles = [
        "larp.exe", "render.pack", @"D3D12\D3D12Core.dll", @"dlss\nvngx_dlss.dll", @"dlss\nvngx_dlssd.dll",
        @"streamline\sl.interposer.dll", @"streamline\sl.common.dll", @"streamline\sl.dlss.dll",
        @"streamline\sl.dlss_g.dll", @"streamline\sl.pcl.dll", @"streamline\sl.reflex.dll",
        @"streamline\nvngx_dlss.dll", @"streamline\nvngx_dlssg.dll"
    ];

    static JsonObject AnachronicConfig(string path)
    {
        LocalFiles.NoLinks(path);
        if (!File.Exists(path)) return new();
        if (new FileInfo(path).Length > 1024 * 1024)
            throw new InvalidSetupConfig(path);
        try
        {
            var config = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidSetupConfig(path);
            _ = config.Count; // Materialize before use so duplicate keys are reported here.
            return config;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        { throw new InvalidSetupConfig(path, ex); }
    }

    static bool SameAnachronicGame(JsonObject config, string game) =>
        config["game"] is JsonValue value && value.TryGetValue<string>(out var saved) &&
        Path.IsPathFullyQualified(saved) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(saved)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)), StringComparison.OrdinalIgnoreCase);

    internal bool AnachronicPrepared(VodkaBuild build, string game)
    {
        if (Engine != "anachronic" || !LocalFiles.GameExists(game)) return false;
        try
        {
            string dir = BuildPath(build);
            var config = AnachronicConfig(Path.Combine(dir, "launcher.json"));
            return SameAnachronicGame(config, game) &&
                config["accepted"] is JsonValue accepted && accepted.TryGetValue<bool>(out bool yes) && yes &&
                config["made"] is JsonValue made && made.TryGetValue<string>(out var version) && version == build.Tag.TrimStart('v') &&
                AnachronicPreparedFiles.All(file => HasBytes(Path.Combine(dir, "bin", file)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        { return false; }
    }

    // Only called for a user-initiated setup. Never sign the user up for a licence,
    // mark preparation complete, or pass a play command to the upstream launcher.
    internal ProcessStartInfo AnachronicSetup(VodkaBuild build, string game, bool recoverInvalidConfig = false)
    {
        if (Engine != "anachronic" || Installed()?.Id != build.Id || !VerifyInstalled(build, default))
            throw new IOException("Anachronic 安装文件已变化，请先校验并修复。");
        RequireStopped();
        if (!LocalFiles.GameExists(game) || Overlap(Root, game))
            throw new IOException("请确认游戏本体目录，并与 Anachronic 组件目录分开放置。");
        string dir = BuildPath(build);
        string launcher = Path.Combine(dir, "Anachronic.exe");
        string? knownLauncher = build.Tag switch
        {
            "v1.0.4" => "9b41ca7ccc1a751d835b133d0a2a7f57e9947f0b1c14947252ade764da6f50d3",
            "v1.0.3" => "fdfbf1de519aa895df7f1a72dc5c532365a13dbc60d1d0c5b77e8f153f88e892",
            _ => null
        };
        if (knownLauncher != null && LocalFiles.Hash(launcher) != knownLauncher)
            throw new IOException("Anachronic 首次准备工具校验失败，请先修复安装。");
        string path = Path.Combine(dir, "launcher.json");
        JsonObject config;
        try { config = AnachronicConfig(path); }
        catch (InvalidSetupConfig) when (recoverInvalidConfig)
        {
            // Only an explicit recovery can replace malformed JSON. Keep the original
            // in place until the new config is ready and preserve it in the same folder.
            string unique = path + "." + Guid.NewGuid().ToString("N");
            string temp = unique + ".tmp";
            config = new JsonObject { ["game"] = Path.GetFullPath(game) };
            LocalFiles.Save(temp, config);
            try
            {
                LocalFiles.NoLinks(path);
                File.Replace(temp, path, unique + ".invalid");
            }
            finally { File.Delete(temp); }
        }
        if (!SameAnachronicGame(config, game))
        {
            config["game"] = Path.GetFullPath(game);
            config["made"] = "";
            LocalFiles.Save(path, config);
        }
        return new ProcessStartInfo(launcher) { WorkingDirectory = dir, UseShellExecute = false };
    }

    // These optional libraries have the exact same pins in Anachronic 1.0.3 and 1.0.4's
    // shadermaker and VODKA 0.9.2. Never trust a sibling DLL based on its name.
    static readonly (string File, string Digest)[] AnachronicMfg = [
        ("MFGUnlocker.dll", "ae31d1d40ad47c017e7a61c94b40ee828475ebc544bf4a84711c70b7fa46db7c")
    ];
    static readonly (string File, string Digest)[] AnachronicFsr = [
        ("amd_fidelityfx_loader_dx12.dll", "e2191d3c0828be45eb8affd4e3ec0378f2293adc345b772a7170edcf3b021ecb"),
        ("amd_fidelityfx_upscaler_dx12.dll", "aad4fccccb29084a655f9a4f9f613bd22c8c03fb4a0f8840148cc6543b4ccace"),
        ("amd_fidelityfx_framegeneration_dx12.dll", "e6843252f58b0341a0d80f6a20bc0d840643ee95bc48c22cac08745344577bb6")
    ];

    string AnachronicLibrary(string bin, string folder, string name, (string File, string Digest)[] files)
    {
        bool Verified(string dir) => files.All(item =>
        {
            string file = Path.Combine(dir, item.File);
            return HasBytes(file) && LocalFiles.Hash(file) == item.Digest;
        });
        string own = Path.Combine(bin, folder);
        if (Verified(own)) return own;
        if (Path.GetDirectoryName(Root) is string parent)
        {
            try
            {
                var sibling = new VodkaRuntime(Path.Combine(parent, "Vodka"), feed);
                if (sibling.Installed() is {} other)
                {
                    string shared = Path.Combine(sibling.BuildPath(other), folder);
                    if (Verified(shared)) return shared;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { /* A missing or damaged optional installation is not a source of libraries. */ }
        }
        throw new IOException($"未找到可校验的 {name}。请在 Anachronic 的 Runtimes 中安装该组件，或关闭对应选项。");
    }

    void ConfigureAnachronic(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card)
    {
        if (Unsupported(card, Engine) is {} issue) throw new IOException(issue);
        var env = start.Environment;
        if (!AnachronicPrepared(build, env["LARP_GAME_DIR"]!))
            throw new IOException("请在 Anachronic 的 Get Ready 中完成准备，关闭该窗口后从一键玩启动。");
        string bin = Path.GetDirectoryName(start.FileName)!;
        // The locally prepared native player accepts launch arguments directly.
        // Keep the manager's own LARP_DATA_DIR and LARP_CACHE_DIR for both consoles.
        env["LARP_CONSOLE"] = start.ArgumentList[start.ArgumentList.IndexOf("--console") + 1];
        int budget = start.ArgumentList.IndexOf("--stream-budget");
        if (budget >= 0) env["LARP_STREAM_BUDGET_MB"] = start.ArgumentList[budget + 1];
        start.ArgumentList.Clear();
        start.ArgumentList.Add("-skipToIIS");
        env.Remove("LARP_SHADER_REPLACE");
        env.Remove("LARP_STREAMLINE_DIR");
        // The native player's session.rs emits its FPS samples under larp_gpu::host.
        env["LARP_LOG"] = "warn,larp_gpu::host=info,hustler_pc::mods=info,hustler_pc::render=info,hustler_input::mnk=info";
        // These are private hand-off flags between preparation subprocesses.
        env.Remove("HUSTLER_AFTER");
        env.Remove("HUSTLER_COLLECTS");
        env["NO_COLOR"] = "1";
        env["LARP_DSTORAGE_CACHE_GB"] = "15";
        env["LARP_MNK"] = input == "pad" ? "0" : "1";
        if (env["LARP_PERF_OVERLAY"] == "medium") env["LARP_PERF_OVERLAY"] = "full";
        env["LARP_PC_DLSS"] = "1";
        env["LARP_DLSS_PATH"] = Path.Combine(bin, "dlss");
        env["LARP_PC_STREAMLINE"] = "1";
        env["LARP_PC_STREAMLINE_PATH"] = Path.Combine(bin, "streamline");
        if (!env.TryGetValue("LARP_UPSCALER", out var upscaler)) upscaler = VodkaProfile.Values(Root).GetValueOrDefault("upscaler");
        env["LARP_FSR_PATH"] = upscaler == "fsr" || env.TryGetValue("LARP_FRAME_GENERATOR", out var generator) && generator == "fsr"
            ? AnachronicLibrary(bin, "fsr", "AMD FSR 2.4.0", AnachronicFsr) : Path.Combine(bin, "fsr");

        // INT8 and the MFG provider are mutually exclusive. Override any stale
        // F10 values, including when changing from a Turing to a newer GPU.
        env["LARP_DLSS_INT8"] = "off";
        bool unlock = env.ContainsKey("LARP_MFG_UNLOCKER") && Hardware.SupportsCommunityDlssFg(card.Name);
        env["LARP_FG_UNLOCK"] = unlock ? "on" : "off";
        if (unlock)
        {
            string folder = AnachronicLibrary(bin, "mfg", "MFG-Unlocker 1.7.3", AnachronicMfg);
            env["LARP_PC_FG_HELPER"] = env["LARP_MFG_UNLOCKER"] = Path.Combine(folder, "MFGUnlocker.dll");
        }
        else env.Remove("LARP_MFG_UNLOCKER");
    }
}
