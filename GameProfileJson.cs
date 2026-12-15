using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LarpManager;

// Edit the game's JSON by token offsets. Leave unknown fields, numeric precision,
// whitespace and property order intact, including on profiles from newer builds.
internal sealed class GameProfileJson
{
    const string Root = "$0x8c1c3948";
    const string LanguageGroup = "$0x6b34fe60";
    const string Language = "$0x4b62d3b2";
    const string Major = "$0x1141d443";
    const string Minor = "$0x112b5803";
    internal const string Controls = "$0x23683a0d";
    internal const string Accessibility = "$0xcb20b040";
    internal const string Targeting = "$0xa5341017";
    const string EmptyGroup = """{"$0x1141d443":6,"$0x112b5803":0}""";
    const string EmptyControls = """{"$v":5.0,"$0x1141d443":6,"$0x112b5803":5}""";
    internal static GameProfileJson Empty() => new(Encoding.UTF8.GetBytes("{\"" + Root + "\":" + EmptyGroup + "}"));

    internal ReadOnlyMemory<byte> Body { get; private set; }
    internal bool Changed { get; private set; }
    internal GameProfileJson(ReadOnlyMemory<byte> body)
    {
        Body = body;
        RequireObject(Find(Root));
    }

    static InvalidDataException Invalid() => new("游戏偏好格式不受支持，未改动原设置。");
    readonly record struct Token(int Start, int End, JsonTokenType Type);
    static Token RequireObject(Token? token) =>
        token is { Type: JsonTokenType.StartObject } value ? value : throw Invalid();

    // Reject ambiguous paths (including differently escaped duplicate names).
    Token? Find(params string[] path)
    {
        try
        {
            var reader = new Utf8JsonReader(Body.Span);
            if (!reader.Read()) throw Invalid();
            var result = Locate(ref reader, path);
            if (reader.Read()) throw Invalid();
            return result;
        }
        catch (JsonException ex) { throw new InvalidDataException(Invalid().Message, ex); }
    }

    static Token? Locate(ref Utf8JsonReader r, ReadOnlySpan<string> path)
    {
        if (path.IsEmpty)
        {
            var type = r.TokenType;
            int start = checked((int)r.TokenStartIndex);
            r.Skip();
            return new(start, checked((int)r.BytesConsumed), type);
        }
        if (r.TokenType != JsonTokenType.StartObject) throw Invalid();
        Token? result = null;
        bool seen = false;
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            bool match = r.ValueTextEquals(path[0]);
            if (!r.Read()) throw Invalid();
            if (!match) { r.Skip(); continue; }
            if (seen) throw Invalid();
            seen = true;
            result = Locate(ref r, path[1..]);
        }
        if (r.TokenType != JsonTokenType.EndObject) throw Invalid();
        return result;
    }

    string Text(Token t) => Encoding.UTF8.GetString(Body.Span[t.Start..t.End]);
    void Set(string raw, params string[] path)
    {
        int start, end;
        if (Find(path) is { } t)
        {
            if (Text(t) == raw) return;
            (start, end) = (t.Start, t.End);
        }
        else
        {
            var parent = RequireObject(Find(path[..^1]));
            start = end = parent.End - 1;
            var contents = Body.Span[(parent.Start + 1)..start];
            raw = (contents.IndexOfAnyExcept(" \r\n\t"u8) < 0 ? "" : ",") + "\"" + path[^1] + "\":" + raw;
        }
        byte[] inserted = Encoding.UTF8.GetBytes(raw);
        byte[] next = new byte[checked(Body.Length - (end - start) + inserted.Length)];
        Body.Span[..start].CopyTo(next);
        inserted.CopyTo(next, start);
        Body.Span[end..].CopyTo(next.AsSpan(start + inserted.Length));
        Body = next;
        Changed = true;
    }

    internal uint? ReadLanguage()
    {
        var item = Find(Root, LanguageGroup, Language);
        if (item == null) return null;
        var t = Find(Root, LanguageGroup, Language, "$data");
        if (t is not { Type: JsonTokenType.String } token || token.End - token.Start != 12) throw Invalid();
        var text = Text(token);
        if (!text.StartsWith("\"0x", StringComparison.Ordinal) || !uint.TryParse(text.AsSpan(3,8),
            NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint code)) throw Invalid();
        return code;
    }

    internal void SetLanguage(uint code)
    {
        if (ReadLanguage() == code) return;
        if (Find(Root, LanguageGroup) == null) Set(EmptyGroup, Root, LanguageGroup);
        if (Find(Root, LanguageGroup, Language) == null) Set("{}", Root, LanguageGroup, Language);
        Set($"\"0x{code:x8}\"", Root, LanguageGroup, Language, "$data");
    }

    void EnsureGroup(string[] path, int minor)
    {
        if (Find(path) == null)
        {
            Set(minor == 5 ? EmptyControls : EmptyGroup, path);
            return;
        }
        if (Integer([.. path, Major]) != 6 || Integer([.. path, Minor]) != minor) throw Invalid();
    }

    int? Integer(string[] path)
    {
        if (Find(path) is not { } t) return null;
        if (t.Type != JsonTokenType.Number || !int.TryParse(Text(t), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            throw Invalid();
        return n;
    }

    internal int? GetControl(string section, string key) => Integer([Root, Controls, section, key]);
    internal void SetControl(string section, string key, int value)
    {
        EnsureGroup([Root], 0);
        EnsureGroup([Root, Controls], 5);
        if (Find(Root, Controls, "$v") is { } version &&
            (version.Type != JsonTokenType.Number ||
             !decimal.TryParse(Text(version), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v != 5))
            throw Invalid();
        EnsureGroup([Root, Controls, section], 0);
        if (GetControl(section, key) != value)
            Set(value.ToString(CultureInfo.InvariantCulture), Root, Controls, section, key);
    }
}
