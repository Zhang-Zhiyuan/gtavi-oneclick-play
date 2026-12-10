using System.Security.Cryptography;

namespace LarpManager;

internal static class TrainerQuickTools
{
    internal const string FileName = "OneClickQuickTools.asi";
    internal const string Receipt = "quick-tools.sha256";
    static readonly Lazy<string> Digest = new(() =>
    {
        using var reader = new StreamReader(Resource("quick-tools.sha256"));
        string value = reader.ReadToEnd().Trim().ToLowerInvariant();
        return value.Length == 64 && value.All(Uri.IsHexDigit) ? value : throw new InvalidDataException("快捷工具校验值无效。");
    });
    static Stream Resource(string name) => typeof(TrainerQuickTools).Assembly.GetManifestResourceStream("LarpManager." + name)
        ?? throw new InvalidDataException("启动器缺少内置快捷工具。");

    internal static void Ensure(string folder, bool repair = false)
    {
        string file = Path.Combine(folder, "mods", FileName), receipt = Path.Combine(folder, Receipt);
        LocalFiles.NoLinks(file);
        LocalFiles.NoLinks(receipt);
        if (Directory.Exists(file) || Directory.Exists(receipt)) throw new IOException("快捷工具路径已被同名目录占用。");
        string expected = Digest.Value;
        string? owned = File.Exists(receipt) ? File.ReadAllText(receipt).Trim().ToLowerInvariant() : null;
        string? installed = File.Exists(file) ? LocalFiles.Hash(file) : null;
        if (installed != expected)
        {
            if (installed != null && owned != installed && !(repair && owned == expected))
                throw new IOException("快捷工具文件与安装记录不符。可在启动器中修复已安装的组件；自行添加的同名文件请先移开：" + file);
            using var payload = Resource("quick-tools.asi");
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(payload)), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置快捷工具校验失败。");
            payload.Position = 0;
            LocalFiles.AtomicWrite(file, payload.CopyTo);
        }
        if (owned != expected) LocalFiles.Text(receipt, expected + "\n");
    }
}
