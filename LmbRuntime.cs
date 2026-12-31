using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    // 0.9 ships a setup tool. Only that tool creates the native runner and
    // texture packs, in this build's folder, after the player selects a source.
    const string LmbNativeRunner = "larp.exe";
    static readonly string[] LmbProcesses =
        ["larp", "larp-launcher", "larp-convert", "larp-baker", "larp-shader-baker", "scarlett-gut"];
    static readonly string[] LmbNativeFiles = [
        "larp-launcher.exe", "release-manifest.json", "SDL3.dll", @"D3D12\D3D12Core.dll",
        "dstorage.dll", "dstoragecore.dll", @"tools\larp_hal.dll", @"tools\larp_runtime.dll",
        @"tools\larp-convert.exe", @"tools\larp-baker.exe", @"tools\larp-shader-baker.exe",
        @"tools\scarlett-gut.exe", @"tools\sga_157_detours.json",
        @"bin\fsr\amd_fidelityfx_loader_dx12.dll", @"bin\fsr\amd_fidelityfx_upscaler_dx12.dll",
        @"bin\fsr\amd_fidelityfx_framegeneration_dx12.dll", @"bin\streamline\nvngx_dlss.dll",
        @"bin\streamline\nvngx_dlssg.dll", @"bin\streamline\nvngx_dlssd.dll",
        @"bin\streamline\sl.interposer.dll", @"bin\streamline\sl.dlss_g.dll"
    ];

    internal ProcessStartInfo LmbSetup(VodkaBuild build, string game)
    {
        if (!NativeSetup(Engine, build.Tag) || Installed()?.Id != build.Id || !VerifyInstalled(build, default))
            throw new IOException("LMB 安装文件已变化，请先校验并修复。");
        RequireStopped();
        if (!LocalFiles.GameExists(game) || Overlap(Root, game))
            throw new IOException("请先选择游戏本体目录，并与 LMB 安装目录分开放置。");
        string dir = BuildPath(build);
        string launcher = Path.Combine(dir, "larp-launcher.exe");
        if (build.Tag == "v0.9.1" && LocalFiles.Hash(launcher) !=
            "22da406d3a7934779545ca958ecbd1629ed62e6a6fe1b2ec9bc4bd47d9199b88")
            throw new IOException("LMB 准备工具校验失败，请先修复安装。");
        var setup = new ProcessStartInfo(launcher) { WorkingDirectory = dir, UseShellExecute = false };
        foreach (var key in setup.Environment.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            setup.Environment.Remove(key);
        return setup;
    }

    internal bool LmbPrepared(VodkaBuild build, string game)
    {
        if (!NativeSetup(Engine, build.Tag) || !LocalFiles.GameExists(game)) return false;
        try { return LmbReady(BuildPath(build), game, verify:false); }
        catch (Exception ex) when (LmbSetupError(ex)) { return false; }
    }

    static bool LmbSetupError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or
        InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException;

    static bool LmbReady(string dir, string game, bool verify)
    {
        bool Nonempty(string name, long limit = long.MaxValue)
        {
            string path = Path.Combine(dir, name);
            return HasBytes(path) && new FileInfo(path).Length <= limit;
        }
        if (!Nonempty(LmbNativeRunner) || !Nonempty("larp_hal.dll") || !Nonempty("larp_runtime.dll") ||
            !Nonempty("larp-manifest.json", 16 << 20) || !Nonempty("larp-manifest.sha256", 1024) ||
            !Nonempty("moonshot-setup.json", 16 << 20)) return false;
        string manifest = Path.Combine(dir, "larp-manifest.json");
        var checksum = File.ReadAllText(Path.Combine(dir,"larp-manifest.sha256")).Split((char[]?)null,
            StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!LocalFiles.Hash(manifest).Equals(checksum, StringComparison.OrdinalIgnoreCase)) return false;
        using var receipt = JsonDocument.Parse(File.ReadAllBytes(manifest));
        using var setup = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "moonshot-setup.json")));
        var journal = setup.RootElement;
        var record = receipt.RootElement;
        if (!record.GetProperty("schema_version").TryGetInt32(out int schema) || schema != 1 ||
            !record.GetProperty("flags").GetProperty("direct_boot").GetBoolean() ||
            !journal.GetProperty("schema_version").TryGetInt32(out int version) || version != 1 ||
            journal.TryGetProperty("pending", out var pending) && pending.ValueKind != JsonValueKind.Null) return false;
        var source = journal.GetProperty("source");
        var where = source.GetProperty("dir").GetString();
        if (where == null || !Path.IsPathFullyQualified(where) ||
            !string.Equals(LocalFiles.BasePath(where), LocalFiles.BasePath(game), StringComparison.OrdinalIgnoreCase)) return false;
        string? titleHash = record.GetProperty("input_sha256").GetProperty("title_exe").GetString();
        var output = record.GetProperty("output_sha256");
        var conversion = journal.GetProperty("conversion");
        string? runtimeHash = output.GetProperty("larp_runtime.dll").GetString();
        if (titleHash == null || runtimeHash == null || source.GetProperty("exe_sha256").GetString() != titleHash ||
            conversion.GetProperty("runtime_sha256").GetString() != runtimeHash ||
            conversion.GetProperty("source_exe_sha256").GetString() != titleHash) return false;
        if (verify)
        {
            // Hash large files on the launch worker, never in the WPF refresh path.
            if (LocalFiles.Hash(Path.Combine(game, LocalFiles.GameExe)) != titleHash) return false;
            foreach (string file in new[] { LmbNativeRunner, "larp_hal.dll", "larp_runtime.dll" })
                if (LocalFiles.Hash(Path.Combine(dir,file)) != output.GetProperty(file).GetString()) return false;
            string tools = Path.Combine(dir,"tools");
            bool Matches(string file, string? expected)
            {
                string path = Path.Combine(tools, file);
                return HasBytes(path) && LocalFiles.Hash(path) == expected;
            }
            if (!Matches("larp_hal.dll", output.GetProperty("larp_hal.dll").GetString()) ||
                !(Matches("larp_runtime.dll", runtimeHash) || Matches("larp_runtime_znver5.dll", runtimeHash))) return false;
        }
        return LmbTextures(dir, game);
    }

    // LMB's native_setup/pack_header.rs records the source size and UTC FILETIME
    // in each 128-byte header. A count alone cannot distinguish stale packs.
    static bool LmbTextures(string dir, string game)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint };
        string packs = Path.Combine(dir, "packs");
        int count = 0;
        Span<byte> header = stackalloc byte[128];
        foreach (string file in Directory.EnumerateFiles(game, "*.ttpf", options))
        {
            string path = LocalFiles.Inside(packs, Path.ChangeExtension(Path.GetRelativePath(game,file), ".txp"));
            LocalFiles.NoLinks(path);
            var source = new FileInfo(file);
            using var input = File.OpenRead(path);
            input.ReadExactly(header);
            if (!header.StartsWith("NVTXP001\x01\0\0\0"u8) || !header[96..].ContainsAnyExcept((byte)0) ||
                BinaryPrimitives.ReadInt64LittleEndian(header[24..]) != source.Length ||
                BinaryPrimitives.ReadInt64LittleEndian(header[32..]) != source.LastWriteTimeUtc.ToFileTimeUtc() ||
                BinaryPrimitives.ReadInt64LittleEndian(header[80..]) != input.Length) return false;
            count++;
        }
        return count != 0;
    }

    void ConfigureNativeLmb(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card)
    {
        string dir = BuildPath(build);
        var env = start.Environment;
        string game = env["LARP_GAME_DIR"]!;
        const string prepare = "请在 LMB 的 Native Setup 选择当前游戏目录，并完成 Prepare to Play 和全部纹理包准备。";
        try
        {
            if (!LmbReady(dir, game, verify:true)) throw new InvalidDataException(prepare);
        }
        catch (Exception ex) when (LmbSetupError(ex))
        { throw new IOException(prepare,ex); }

        // Native direct boot has no "run --execute" parser. With LARP_CONFIG unset
        // it reads the title settings.ini and menu_style.ini under LARP_DATA_DIR.
        string console = start.ArgumentList[start.ArgumentList.IndexOf("--console") + 1];
        int budget = start.ArgumentList.IndexOf("--stream-budget");
        string menu = Path.Combine(Path.GetDirectoryName(Path.Combine(Root, LocalFiles.Picture))!, "menu_style.ini");
        LocalFiles.NoLinks(menu);
        var values = new Dictionary<string,string> { ["console"] = console,
            ["stream_budget"] = budget >= 0 ? start.ArgumentList[budget+1] : "default" };
        if (IniFile.RenderGameSettings(menu,false,("",values)) is {} next) LocalFiles.Text(menu,next);
        start.ArgumentList.Clear();
        start.WorkingDirectory = dir;
        env.Remove("LARP_CONFIG");
        env.Remove("LARP_SHADER_REPLACE");
        env.Remove("LARP_MNK_BINDINGS");
        env["LARP_CONTROLS"] = input == "mnk" && env["LARP_PROMPTS"] == "auto" ? "auto" : input;
        env["LARP_CONTROLS_INI"] = VodkaBindings.PathFor(this,false);
        env["LARP_DISPLAY_MODE"] = "borderless";
        env["LARP_DS_TRIGGERS"] = "1";
        env["LARP_TRAINER"] = "1";
        env["LARP_LOG"] = "warn,larp::mods=info,larp_gpu::pipeline::make=info,larp_gpu::host=info,larp_gpu::slfg=info,larp_gpu::dlss=info";
        if (input == "mnk") env["LARP_MOUSE_CAMERA"] = "direct";
        env["LARP_TTPF_PACKS"] = Path.Combine(dir, "packs");
        env["LARP_PC_DSTORAGE"] = "1";
        env["LARP_SHADER_PACK_ONLY"] = "0";
        env["LARP_FSR_PATH"] = Path.Combine(dir, @"bin\fsr");
        env["LARP_XESS_PATH"] = Path.Combine(dir, @"bin\xess");
        env["LARP_DLSS_PATH"] = env["LARP_STREAMLINE_DIR"] = Path.Combine(dir, @"bin\streamline");
        // LMB has its own SM86 provider too. The manager activates only the
        // selected, verified provider, even after an F10 change or GPU swap.
        env["LARP_SM86_FG"] = "0";
        if (env.ContainsKey("LARP_MFG_UNLOCKER"))
        {
            if (!Hardware.SupportsCommunityDlssFg(card.Name)) throw new InvalidDataException("当前显卡不支持社区插帧。");
            string folder = CommunityDlssg.Folder(Root);
            env["LARP_MFG_UNLOCKER"] = "1";
            env["LARP_MFG_UNLOCKER_DLL"] = Path.Combine(folder, "winmm.dll");
            env["LARP_STREAMLINE_DIR"] = Path.Combine(folder, "streamline");
            env["LARP_FG_BACKEND"] = "streamline";
        }
        else
        {
            env["LARP_MFG_UNLOCKER"] = "0";
            env.TryGetValue("LARP_FRAME_GENERATOR", out var generator);
            env["LARP_FG_BACKEND"] = generator switch
            {
                "dlss" => "dlss_ngx", "fsr" => "fsr", _ => "auto"
            };
        }
    }
}
