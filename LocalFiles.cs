using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

public static class LocalFiles
{
    public const string GameExe = "game_scarlett_master.exe";
    public const string Picture = @"data\7952987A\settings.ini";
    public const string PrivateFolder = ".larp-manager";
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LarpManager");
    public static string BasePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path.Trim())) throw new IOException("请选择完整的本地目录。");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择专用的 Larp 子目录。");
        return full;
    }

    public static string Inside(string root, string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.EndsWith(' ') || p.EndsWith('.') ||
            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase)))
            throw new InvalidDataException("路径含有无效的文件名。");
        var absolute = Path.GetFullPath(Path.Combine(root, Path.Combine(parts)));
        if (!absolute.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("路径超出了安装目录。");
        return absolute;
    }

    public static void NoLinks(string path)
    {
        for (string? p = Path.GetFullPath(path); p is not null; p = Path.GetDirectoryName(p))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(p); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("此操作需要普通目录，检测到链接或挂载点：" + p);
        }
    }

    public static void AtomicWrite(string destination, Action<FileStream> fill)
    {
        NoLinks(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temp = destination + ".lm-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { fill(file); file.Flush(true); }
            File.Move(temp, destination, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static void Text(string path, string text) => AtomicWrite(path, s => s.Write(Encoding.UTF8.GetBytes(text)));
    public static void Save<T>(string path, T obj) => Text(path, JsonSerializer.Serialize(obj, Json));
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("无法读取 " + path);
    public static string Hash(string path) { using var f = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant(); }
    public static void CopyAtomic(string from, string to) => AtomicWrite(to, f => { using var src = File.OpenRead(from); src.CopyTo(f); });

    public static string? VersionAt(string root) =>
        File.Exists(Path.Combine(root,"bin","larp.exe")) ? BuildVersion(root) : null;

    public static string? BuildVersion(string root)
    {
        var build = Path.Combine(root,"BUILD.txt");
        if (!File.Exists(build)) return null;
        var first = File.ReadLines(build).Take(3).ToArray();
        var match = Regex.Match(string.Join(" ", first), ReleaseInfo.BuildPattern, RegexOptions.IgnoreCase);
        // The v1.3.1 Radeon package uses the shared release tag and names AMD only in the platform field.
        return match.Success ? ReleaseInfo.PlatformTag(match.Value, GraphicsAdapters.FromBuildHeader(first[0])) : null;
    }

    public static bool HasInstallation(string root)
    {
        var owned=new FileInfo(Path.Combine(root,PrivateFolder,"owned.json"));
        if(owned.Exists && owned.Length>2) return true;
        bool engine=File.Exists(Path.Combine(root,"bin","larp.exe"));
        if(engine && File.Exists(Path.Combine(root,"BUILD.txt"))) return true;
        // Unmanaged official packages have these three independent layout markers.
        return File.Exists(Path.Combine(root,"options.ini")) &&
            Directory.Exists(Path.Combine(root,"bin","shader-replace")) &&
            (File.Exists(Path.Combine(root,"bin","dlss","nvngx_dlss.dll")) ||
             File.Exists(Path.Combine(root,"bin","fsr","amd_fidelityfx_loader_dx12.dll"))) &&
            (engine || BuildVersion(root)!=null);
    }

    public static string? GameAt(string root)
    {
        var file=Path.Combine(root,"game-dir.txt");
        string? path=File.Exists(file)?File.ReadLines(file).FirstOrDefault()?.Trim():null;
        if (GameExists(path)) return path;
        string? parent=Path.GetDirectoryName(root);
        if (parent != null && Directory.Exists(parent))
            try { return Directory.EnumerateDirectories(parent).FirstOrDefault(GameExists); }
            catch (UnauthorizedAccessException) { }
        return null;
    }
    public static bool GameExists(string? path) => !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, GameExe));
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder image, ref int length);

    internal static string? ProcessImagePath(Process process)
    {
        // MainModule may be null or point to ntdll while a newly started game's loader initialises.
        const uint queryLimitedInformation = 0x1000;
        using var handle = OpenProcess(queryLimitedInformation, false, process.Id);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == 87) return null; // The process exited after enumeration.
            throw new Win32Exception(error);
        }
        int length = 32768;
        var image = new StringBuilder(length);
        if (!QueryFullProcessImageNameW(handle, 0, image, ref length)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return image.ToString();
    }

    public static void RequireStopped(string root)
    {
        SharedSaves.RequireVodkaStopped(root);
        string expected = Path.GetFullPath(Path.Combine(root,"bin","larp.exe"));
        foreach (var process in Process.GetProcessesByName("larp"))
        using (process)
        {
            string? name;
            try { name=ProcessImagePath(process); }
            catch (InvalidOperationException) { continue; }
            // A short-lived process can exit while its image path is being read.
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { continue; }
            catch (System.ComponentModel.Win32Exception ex) { throw new IOException("检测到正在运行的 LARP，请先退出游戏。", ex); }
            // Older launchers can still have a game running from the former companion directory.
            if (string.Equals(name, expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, Path.Combine(root, ".larp-manager-high-fps", "larp.exe"), StringComparison.OrdinalIgnoreCase))
                throw new IOException("游戏正在运行。请先正常退出，再进行此操作。");
        }
    }
    public static void ValidateInstallRoot(string root)
    {
        NoLinks(root);
        if (!Directory.Exists(root)) return;
        if (File.Exists(Path.Combine(root,GameExe))) throw new IOException("此处是游戏本体，请另选 Larp 组件目录。");
        if (HasInstallation(root)) return;
        if (SharedSaves.HasStore(root) && Directory.EnumerateFileSystemEntries(root).All(p =>
            new[] { PrivateFolder, "data", "backups" }.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))) return;
        if (Directory.EnumerateFileSystemEntries(root).Any(p => !string.Equals(Path.GetFileName(p),PrivateFolder,StringComparison.OrdinalIgnoreCase)) &&
            !File.Exists(Path.Combine(root,PrivateFolder,"manager.json")))
            throw new IOException("当前目录包含其他文件。首次部署请选择空目录或已有的 Larp 安装目录。");
    }
    public static FileStream Lock(string root) => Lock(root, recoverSaves: true);
    internal static FileStream Lock(string root, bool recoverSaves)
    {
        root=BasePath(root); ValidateInstallRoot(root);
        var home=Path.Combine(root,PrivateFolder); NoLinks(home); Directory.CreateDirectory(home);
        var file=Path.Combine(home,"lock"); NoLinks(file);
        FileStream guard;
        try { guard = new FileStream(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
        catch(IOException e) { throw new IOException("另一个管理器正在操作此安装，请稍后重试。",e); }
        try { if (recoverSaves) SaveManager.RecoverLocked(root); return guard; }
        catch { guard.Dispose(); throw; }
    }
}

public class EnginePreferences
{
    public string VodkaRoot {get;set;}="";
    public string VodkaConsole {get;set;}="series-s";
    public string VodkaResolution {get;set;}="auto";
    public string VodkaFrames {get;set;}="off";
    public string? VodkaInput {get;set;}
    public bool VodkaFollowLarpKeys {get;set;} = true;
    public bool VodkaKeyGuideEnabled {get;set;} = true;
    public string? VodkaPerformanceHud {get;set;}
    public bool? VodkaHudOnLeft {get;set;}
    public string VodkaFps {get;set;}="default";
    public bool VodkaLazyPipelines {get;set;}
    public string VodkaStreamBudget {get;set;}="default";
    internal EnginePreferences Copy() => (EnginePreferences)MemberwiseClone();
}

// The original JSON fields at the top level continue to describe VODKA,
// even when loading, switching or saving another engine.
public sealed class Preferences : EnginePreferences
{
    public EnginePreferences Lmb { get; set; } = new();
    public EnginePreferences Tequila { get; set; } = new();
    public EnginePreferences Emu { get; set; } = new();
    public EnginePreferences Continued { get; set; } = new();
    public bool ContinuedNative { get; set; }
    public EnginePreferences Reborn { get; set; } = new();
    public EnginePreferences Anachronic { get; set; } = new();
    public EnginePreferences Clancy { get; set; } = new();
    internal EnginePreferences Profile(string engine) => engine switch
    {
        "lmb" => Lmb ??= new(), "tequila" => Tequila ??= new(), "emu" => Emu ??= new(),
        "continued" => Continued ??= new(), "reborn" => Reborn ??= new(),
        "anachronic" => Anachronic ??= new(), "clancy" => Clancy ??= new(), _ => this
    };
    internal void ValidateEngineRoot(string engine, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        // Only configured paths reserve a directory. An unselected engine's suggested path does not.
        foreach (var key in new[] { "larp", "vodka", "continued", "reborn", "anachronic", "clancy", "lmb", "tequila", "emu" })
        {
            if (key == engine) continue;
            string other = key == "larp" ? InstallRoot : Profile(key).VodkaRoot;
            if (string.IsNullOrWhiteSpace(other) || !VodkaRuntime.Overlap(path, other)) continue;
            string name = key == "larp" ? "LarpCity" : VodkaRuntime.NameFor(key);
            throw new IOException($"所选目录与 {name} 安装目录重叠。请为不同引擎选择独立目录。");
        }
    }
    internal Preferences WithProfiles()
    {
        var next = (Preferences)MemberwiseClone();
        next.Lmb = Profile("lmb").Copy();
        next.Tequila = Profile("tequila").Copy();
        next.Emu = Profile("emu").Copy();
        next.Continued = Profile("continued").Copy();
        next.Reborn = Profile("reborn").Copy();
        next.Anachronic = Profile("anachronic").Copy();
        next.Clancy = Profile("clancy").Copy();
        return next;
    }
    GyroOptions gyro = new();
    public GyroOptions Gyro
    {
        get => gyro;
        set
        {
            var options = value?.Normalize() ?? new();
            gyro = GyroRuntime.Available ? options : options with { Mode = 0 };
        }
    }
    public string Engine {get;set;}="larp";
    public bool VodkaAutoClean {get;set;}=true;
    public string InstallRoot {get;set;}="";
    public string GameDir {get;set;}="";
    public string Channel {get;set;}="stable";
    public string Platform {get;set;}="auto";
    public string Console {get;set;}="series-s";
    public string Input {get;set;}="mnk";
    public string ButtonPrompts {get;set;}="auto";
    public GameplayOptions Gameplay {get;set;} = new();
    public string PerformanceHud {get;set;}="hardware";
    public bool HudOnLeft {get;set;}
    public bool BackupBeforePlay {get;set;} = true;
    internal static string FilePath(string? home) => Path.Combine(home ?? LocalFiles.UserFolder, "preferences.json");
    public static Preferences Load(string? home = null)
    {
        var path=FilePath(home);
        Preferences p=new();
        try { if(File.Exists(path)) p=LocalFiles.Read<Preferences>(path); }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException) { }
        p.ButtonPrompts = Game.PromptChoice(p.ButtonPrompts);
        p.Gameplay = p.Gameplay?.Normalize() ?? new();
        if(string.IsNullOrWhiteSpace(p.InstallRoot))
        {
            var adjacent=Path.Combine(AppContext.BaseDirectory,"Larp");
            p.InstallRoot=Directory.Exists(adjacent) || !Directory.Exists(@"D:\GTAVI\Larp") ? adjacent : @"D:\GTAVI\Larp";
        }
        try { if(!LocalFiles.GameExists(p.GameDir)) p.GameDir=LocalFiles.GameAt(p.InstallRoot) ?? p.GameDir; } catch(IOException) {}
        return p;
    }
    public void Store(string? home=null) => LocalFiles.Save(FilePath(home),this);
}
