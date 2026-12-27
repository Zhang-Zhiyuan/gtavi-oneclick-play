using System.Security.Cryptography;

namespace LarpManager;

internal static class TrainerQuickTools
{
    internal const string FileName = "OneClickQuickTools.asi";
    internal const string Receipt = "quick-tools.sha256";
    const string Version180 = "fbe429c34488d121bf308b665e072468b25807d84cdd216d0bd03f255a072999";
    const string PreviousAddon11 = "787d05b350312b2d49b3a2076c185cc6f893821fded48af7428486df43cf44f3";
    const string PreviousAddon12 = "7c9fe63428d4e9e09b1902f914e39c0cc9895b3281ba01c6488c8c6d045ef2ea";
    const string PreviousAddon13 = "a849d888e5f1fd3cfe626e45a0964d550a9c286ac8a08c8a2d4c638c8345e117";
    const string PreviousAddon14 = "3608127379771b9647a1867f32728ee38b5b9e2b9ba6250525dda6fdbfd9c88d";
    const string PreviousAddon141 = "05bbc0029940b55233ab2b9df34ea790bccffc1a1d7963f95f1c5aa1dd710a24";
    const string PreviousAddon142 = "9f08f89a62a2051a5b13f62a9b2aaf94d70bb1059e6591b942c16025e8964133";
    const string PreviousAddon143 = "1e4dd20ae757e1f34af99f4a56772e2a6138c7b7d147c29328b1356079936257";
    const string PreviousAddon144 = "9d75894fd32a1879eeac51b6335b302d5bbe5b3a6027d11c66d97f2318050497";
    const string PreviousAddon145 = "6932d6702b9be3cde3117b11dc54845fdb86567254fc9364f19616a0c27b9e33";
    const string PreviousAddon146 = "d5297f90a3b6b9b700e98f89f5ce486992993278806871e1db6087b334a7010f";
    const string PreviousAddon150 = "14e8322c576119877c8b0b1a762bb4c58395e57e26976d9afb4a8f6b7e247ccb";
    const string PreviousAddon151 = "4a7c62d3e103d9b8c4cf30a2c14f2d9b1b7c108904d17b41370b4779052eed3c";
    internal enum Status { Missing, Current, Outdated, Damaged, Conflict }
    static readonly Lazy<string> Digest = new(() =>
    {
        using var reader = new StreamReader(Resource("quick-tools.sha256"));
        string value = reader.ReadToEnd().Trim().ToLowerInvariant();
        return value.Length == 64 && value.All(Uri.IsHexDigit) ? value : throw new InvalidDataException("快捷工具校验值无效。");
    });
    static Stream Resource(string name) => typeof(TrainerQuickTools).Assembly.GetManifestResourceStream("LarpManager." + name)
        ?? throw new InvalidDataException("启动器缺少内置快捷工具。");

    static string? ReadReceipt(string folder)
    {
        var path = Path.Combine(folder, Receipt);
        LocalFiles.NoLinks(path);
        return new FileInfo(path) is { Exists: true, Length: <= 128 }
            ? File.ReadAllText(path).Trim().ToLowerInvariant() : null;
    }
    static bool IsPrevious(string? hash) => hash is Version180 or PreviousAddon11 or PreviousAddon12 or PreviousAddon13
        or PreviousAddon14 or PreviousAddon141 or PreviousAddon142 or PreviousAddon143 or PreviousAddon144 or PreviousAddon145
        or PreviousAddon146 or PreviousAddon150 or PreviousAddon151;
    internal static bool HasKnownReceipt(string folder) => ReadReceipt(folder) is string hash && (IsPrevious(hash) || hash == Digest.Value);

    static (Status State, string? Installed, string? Owned) Inspect(string folder)
    {
        string file = Path.Combine(folder, "mods", FileName), receipt = Path.Combine(folder, Receipt);
        LocalFiles.NoLinks(file);
        string? owned = ReadReceipt(folder);
        if (Directory.Exists(file) || Directory.Exists(receipt)) return (Status.Conflict, null, null);
        string expected = Digest.Value;
        string? installed = File.Exists(file) ? LocalFiles.Hash(file) : null;
        var state = installed switch
        {
            null => Status.Missing,
            _ when installed == expected => Status.Current,
            _ when IsPrevious(installed) => Status.Outdated,
            _ when owned == expected || IsPrevious(owned) => Status.Damaged,
            _ => Status.Conflict
        };
        return (state, installed, owned);
    }

    internal static Status Check(string folder) => Inspect(folder).State;

    internal static void Ensure(string folder, bool repair = false)
    {
        var (state, installed, owned) = Inspect(folder);
        string file = Path.Combine(folder, "mods", FileName);
        if (state == Status.Conflict) throw new IOException("快捷工具路径已被其他文件占用，请先移开同名文件：" + file);
        if (state == Status.Damaged)
        {
            if (!repair) throw new IOException("快捷工具文件与安装记录不符，请在启动器中修复或停用修改器。");
            // Preserve a user's replacement as well as damaged bytes. The backup is outside the loader's mods folder.
            string backup = Path.Combine(folder, "backups", FileName + "." + installed + ".bak");
            LocalFiles.NoLinks(backup);
            if (!File.Exists(backup)) LocalFiles.CopyAtomic(file, backup);
            if (LocalFiles.Hash(backup) != installed) throw new IOException("无法核实修复前的备份，原文件已保留。");
        }
        string expected = Digest.Value;
        if (state != Status.Current)
        {
            using var payload = Resource("quick-tools.asi");
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(payload)), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置快捷工具校验失败。");
            payload.Position = 0;
            LocalFiles.AtomicWrite(file, payload.CopyTo);
        }
        if (owned != expected) LocalFiles.Text(Path.Combine(folder, Receipt), expected + "\n");
    }
}
