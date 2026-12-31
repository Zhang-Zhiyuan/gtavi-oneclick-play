using System.Diagnostics;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    // OutputSize choices in Reborn's crates/larp-game/src/settings.rs.
    static readonly string[] RebornSizes = ["5120x2160","5120x1440","3840x2400","3840x2160","3840x1600","3840x1080",
        "3440x1440","2880x1920","2880x1800","2560x1600","2560x1440","2560x1080","2160x1440","1920x1200",
        "1920x1080","1680x1050","1664x936","1600x1200","1600x900","1440x1080","1440x900","1280x960","1280x800","1280x720"];

    // Reborn ships VISE for its pause menu. It is separate from the native
    // mods folder used by ViceHook. Never exempt another xinput loader.
    internal static bool IsVerifiedRebornLoader(string engine)
    {
        if (!Path.GetFileName(engine).Equals(RunnerFor("reborn"), StringComparison.OrdinalIgnoreCase) ||
            Path.GetDirectoryName(engine) is not { Length: > 0 } dir) return false;
        bool Matches(string relative, string hash)
        {
            var path = LocalFiles.Inside(dir, relative);
            return HasBytes(path) && LocalFiles.Hash(path) == hash;
        }
        return Matches("xinput1_4.dll", "49b66e4fae1b7b2781e7cf8d4caf745660a6b41a75803b12a0015eefefb9616e") &&
            Matches("vise_core.dll", "c2d9a67184a46a1dbd5bfa7d82f6edf5141eb3691594173d5fea053cead7fc54");
    }

    async Task InstallReborn(string stage, VodkaBuild? old, string larp, bool legacy,
        IProgress<WorkProgress> progress, CancellationToken ct)
    {
        const string verifier = "6e4afc619b70141612be38fb043e929f23ddac8ebda72d0f7bbae6b48a731ec1";
        if (LocalFiles.Hash(Path.Combine(stage, "scripts", "get-runtimes.ps1")) != verifier ||
            !IsVerifiedRebornLoader(Path.Combine(stage, Runner)))
            throw new InvalidDataException("Vodka Reborn 的运行库清单或暂停菜单组件已变化，请先更新启动器。");

        // The SDK and SDL pins match Continued, but Reborn requires MFG 1.7.3.
        progress.Report(new("正在校验 Vodka Reborn 的图形运行库…"));
        await InstallContinuedGraphics(stage, ct).ConfigureAwait(false);
        var sources = ContinuedSources(old, larp).ToArray();
        await InstallContinuedSdl(stage, sources, progress, ct).ConfigureAwait(false);
        if (legacy)
            await InstallContinuedFile(stage, sources, "dashdogy/MFG-Unlocker",
                new("v1.7.3", false, default, "MFGUnlocker-v1.7.3.zip", 825872259, 5365303,
                    "004a22747fd00aa0ea906b5d9a6f2f7ef35578631b7f3849da73cba811cd1222", ""),
                progress, ct, new ContinuedFile("MFGUnlocker.dll", LegacyLibrary,
                    "ae31d1d40ad47c017e7a61c94b40ee828475ebc544bf4a84711c70b7fa46db7c")).ConfigureAwait(false);
    }

    static void ConfigureReborn(ProcessStartInfo start)
    {
        var env = start.Environment;
        foreach (var key in env.Keys.Where(key => key.StartsWith("VODKA_", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("RTX_MFG_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(key);
        env["LARP_MODS_DIR_ONLY"] = "1";
        env["LARP_LOG"] += ",vodka_reborn::mods=info";
    }
}
