using System.Reflection;
using System.Runtime.InteropServices;
using LarpManager;

internal static class TrainerCommandFileChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        Console.WriteLine("PASS " + name);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    static extern bool CreateHardLinkW(string path, string existing, nint reserved);
    internal static void Run(string home)
    {
        string root = Path.Combine(home, "发放请求测试");
        string data = Path.Combine(root, "mods", "Kerosene");
        Directory.CreateDirectory(data);
        string path = Path.Combine(data, "lab.run");
        const string command = "wfit 0xB46F4EFE 0";
        using var first = new TrainerCommandFile(root);
        using var second = new TrainerCommandFile(root);
        File.WriteAllText(path, "# my script\n");
        Check(!first.Publish(command), "existing player commands prevent publishing");
        first.Clear();
        Check(File.ReadAllText(path) == "# my script\n", "cleanup preserves a pre-existing command file");
        File.Delete(path);

        Check(first.Publish(command), "publishes a fully written command in a non-ASCII path");
        string original = File.ReadAllText(path);
        Check(original.Split('\n').Where(s => s.Length > 0 && !s.StartsWith('#')).Single() == command,
            "only the selected command is executable");
        second.Clear();
        Check(!second.Publish(command) && File.ReadAllText(path) == original, "another instance cannot reclaim a live request");
        first.Clear();
        Check(!File.Exists(path) && second.Publish(command) && File.ReadAllText(path) != original,
            "cleanup permits replaying the same command with a fresh nonce");
        File.AppendAllText(path, "# player edit\n");
        second.Clear();
        Check(File.ReadAllText(path).EndsWith("# player edit\n") && !first.Publish(command), "in-place edits survive cleanup and retry");
        File.Delete(path);

        Check(first.Publish(command), "prepare byte-identical replacement");
        string saved = Path.Combine(root, "kept-original");
        File.Move(path, saved);
        File.Copy(saved, path);
        first.Clear();
        Check(File.Exists(path), "a byte-identical replacement with another file identity survives cleanup");
        File.Delete(path);
        File.Delete(saved);

        Check(first.Publish(command), "prepare interrupted session");
        // Drop only the process lease, exactly as Windows does when a process exits without running finally.
        var f = typeof(TrainerCommandFile).GetField("lease", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ((FileStream)f.GetValue(first)!).Dispose();
        f.SetValue(first, null);
        second.Clear();
        Check(!File.Exists(path), "fresh launcher recovers the previous session's signed command");
        Check(first.Publish(command), "prepare hard-link protection");
        Check(CreateHardLinkW(saved, path, 0), "create hard-linked mailbox fixture");
        first.Clear();
        Check(File.Exists(path) && File.Exists(saved) && !second.Publish(command), "a mailbox with an external hard link is preserved");
        File.Delete(path);
        File.Delete(saved);
        Check(first.Publish(command), "prepare busy host reader");
        using (File.OpenRead(path))
        {
            first.Clear();
            Check(File.Exists(path) && !second.Publish(command), "host reader keeps its file until it closes");
        }
        second.Clear();
        Check(!File.Exists(path), "a later cleanup retries after a transient read lock");
        string redirected = Path.Combine(root, "redirected");
        Directory.Move(data, redirected);
        DirectoryJunction.Create(data, redirected);
        try { first.Publish(command); throw new Exception("Accepted redirected trainer directory"); }
        catch (IOException) { Check(!File.Exists(Path.Combine(redirected, "lab.run")), "a junction cannot redirect a command publication"); }
        finally { Directory.Delete(data, false); Directory.Move(redirected, data); }
        foreach (int mode in new[] { 1, 2, 3 })
        {
            try { first.Publish($"wfit 0xB46F4EFE {mode}"); throw new Exception("Accepted an unsupported weapon fit mode"); }
            catch (InvalidDataException) { Check(!File.Exists(path), $"weapon fit mode {mode} cannot be dispatched"); }
        }
        try { first.Publish("vcreate banshee"); throw new Exception("Accepted unsupported command"); }
        catch (InvalidDataException) { Check(!File.Exists(path), "the command file accepts only weapon grants"); }
        try { first.Publish(command + "\nother"); throw new Exception("Accepted multiline command"); }
        catch (InvalidDataException) { Check(!File.Exists(path), "reject embedded command separators"); }
    }
}
