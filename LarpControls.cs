using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal static class LarpControls
{
    // The launcher clears LARP_CONTROLS_INI. The first file wins, even if
    // empty. Preview, VODKA synchronization and LARP must use the same file.
    internal static string? Find(string root)
    {
        foreach (string relative in new[] { "controls.ini", @"data\7952987A\controls.ini", @"bin\controls.ini" })
        {
            var path = Path.Combine(root, relative);
            LocalFiles.NoLinks(path);
            if (Directory.Exists(path)) throw new IOException("键位文件路径被目录占用。" + path);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    // LARP and the portable engines read the last non-empty assignment.
    // Auto mode honors F10's 'enabled=0' even with a direct mouse camera.
    static readonly Regex Enabled = new(
        @"^[\uFEFF\p{Zs}\t]*enabled[^\S\n]*=[^\S\n]*(?<value>[^;#\s][^;#\r\n]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    static Group? DisabledValue(string text)
    {
        var value = Enabled.Matches(text).LastOrDefault()?.Groups["value"];
        return value?.Value.TrimEnd().ToLowerInvariant() is "off" or "false" or "0" ? value : null;
    }

    // Only the generated profile belongs to this engine. The source may
    // deliberately be disabled for LARP, which has its own input preference.
    internal static string EnabledCopy(string text) => DisabledValue(text) is { } value
        ? text[..value.Index] + "1" + text[(value.Index + value.Value.TrimEnd().Length)..] : text;

    internal static byte[]? Enable(string path)
    {
        LocalFiles.NoLinks(path);
        if (new FileInfo(path).Length > 512 * 1024)
            throw new IOException("键位文件异常过大，已保留原文件。" + path);
        byte[] original = File.ReadAllBytes(path);
        // Retain the BOM, line endings, legacy comment bytes and custom keys.
        // In single-byte files Latin1 is a lossless byte mapping, not a transcode.
        Encoding encoding = original switch
        {
            [0xFF, 0xFE, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
            _ => new UTF8Encoding(false, true)
        };
        // Skip the UTF-8 BOM even when a legacy comment later in the file
        // requires falling back to byte-wise decoding.
        int start = original is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
        string text;
        try { text = encoding.GetString(original.AsSpan(start)); }
        catch (DecoderFallbackException)
        {
            encoding = Encoding.Latin1;
            text = encoding.GetString(original.AsSpan(start));
        }
        if (DisabledValue(text) is not { } value) return null;
        // Replace only the token. In UTF-16 a char offset counts 16-bit code
        // units, even if a comment elsewhere contains an unpaired surrogate.
        int offset = encoding == Encoding.Unicode || encoding == Encoding.BigEndianUnicode
            ? 2 * value.Index : start + encoding.GetByteCount(text.AsSpan(0, value.Index));
        var one = encoding.GetBytes("1");
        int end = offset + one.Length * value.Value.TrimEnd().Length;
        LocalFiles.AtomicWrite(path, output =>
        {
            output.Write(original.AsSpan(0, offset));
            output.Write(one);
            output.Write(original.AsSpan(end));
        });
        return original;
    }
}
