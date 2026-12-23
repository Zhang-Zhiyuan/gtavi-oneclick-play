using System.Text;
using System.Text.Json;
using LarpManager;

internal static partial class Program
{
    static void GameplayChecks(string home)
    {
        const string slot = "SettingsProfileSettings";
        string root = Install(home, "gameplay");
        var keep = new GameplayOptions("keep", "keep", "4");
        var auto = new GameplayOptions();
        var legacy = JsonSerializer.Deserialize<Preferences>("{}")!;
        Check(legacy.Gameplay == auto && auto.UsesAssistance, "old launchers upgrade to Run and Lock-On");
        Check(new GameplayOptions("bogus","bogus","7").Normalize() == new GameplayOptions("keep","keep","keep"),
            "unknown options cannot override in-game preferences");
        GameTextLanguage.Apply(root, null, keep);
        Check(!Directory.Exists(NativeSaves.Profile(root)), "keep creates no profile");
        GameTextLanguage.Apply(root, null, auto);
        var first = Get(root, slot);
        NativeSaves.CheckGameData(first, true, Token);
        Check(first.Highest == 1 && GameTextLanguage.Read(root) == null, "first run leaves the game language unset");
        Check(ReadGameplay(root) == (3,0,4), "first run writes Run, Lock-On and strength 4");
        string digest = Digest(first);
        GameTextLanguage.Apply(root, null, auto);
        Check(Get(root, slot).Highest == 1 && Digest(Get(root,slot)) == digest, "unchanged launch is a no-op");

        var sprint = auto with { SprintTrigger = "tilt" };
        string legacyHome = Path.Combine(home, "legacy-sprint");
        LocalFiles.Text(Preferences.FilePath(legacyHome), """{"Gameplay":{"Movement":"sprint","Targeting":"partial","Strength":"2"}}""");
        var migrated = Preferences.Load(legacyHome);
        Check(migrated.Gameplay == new GameplayOptions("run","partial","2","tilt"),
            "1.18.17 full-stick migrates to Run and tilt without changing aim");
        migrated.Gameplay = migrated.Gameplay with { SprintTrigger = "press" };
        migrated.Store(legacyHome);
        Check(Preferences.Load(legacyHome).Gameplay == new GameplayOptions("run","partial","2","press"),
            "manual selection survives reload after legacy full-stick migration");
        LocalFiles.Text(Preferences.FilePath(legacyHome), """{"Gameplay":{"Movement":"run"}}""");
        Check(Preferences.Load(legacyHome).Gameplay == auto && auto.SprintTrigger == "press" &&
            (auto with { SprintTrigger = "invalid" }).Normalize() == auto,
            "ordinary Run, absent and unknown triggers use the native stick click");
        Check(sprint.Normalize() == sprint && sprint.Managed, "controller sprint survives normalization");
        GameTextLanguage.Apply(root, null, sprint);
        GameTextLanguage.Apply(root, null, keep with { SprintTrigger = "tilt" });
        Check(Get(root,slot).Highest == 1 && Digest(Get(root,slot)) == digest && ReadGameplay(root) == (3,0,4),
            "sprint uses native Run without rewriting the existing save or aim controls");
        var worker = new System.Diagnostics.ProcessStartInfo();
        sprint.SetSprintRequest(worker);
        Check(worker.Environment["GTAVI_ONECLICK_PAD_SPRINT"] == "1", "explicit sprint requests the controller helper");
        auto.SetSprintRequest(worker);
        Check(!worker.Environment.ContainsKey(GameplayOptions.SprintVariable), "selecting click clears previous full-stick request");
        foreach (string movement in new[] { "run", "jog", "fast", "walk", "keep", "unknown" })
        {
            (sprint with { Movement = movement }).SetSprintRequest(worker);
            Check(worker.Environment[GameplayOptions.SprintVariable] == "1", "tilt independent of speed for " + movement);
            new GameplayOptions(movement).SetSprintRequest(worker);
            Check(!worker.Environment.ContainsKey("GTAVI_ONECLICK_PAD_SPRINT"),
                "no inherited auto sprint for " + movement);
        }

        GameTextLanguage.Apply(root, "zh-hans", new("jog","partial","2"));
        Check(Get(root,slot).Highest == 2 && GameTextLanguage.Read(root) == "zh-hans" &&
            ReadGameplay(root) == (2,1,2), "one revision updates both language and controls");
        GameTextLanguage.Apply(root, null, new("fast","free","4"));
        Check(ReadGameplay(root) == (1,2,2), "Free Aim leaves strength unchanged");
        GameTextLanguage.Apply(root, null, new("walk","keep","0"));
        Check(ReadGameplay(root) == (0,2,2), "keep preserves both aim fields");
        GameTextLanguage.Apply(root, null, new("keep","lock","0"));
        Check(ReadGameplay(root) == (0,0,0), "keep movement and allow strength zero");
        GameTextLanguage.Apply(root, null, new("keep","partial","keep"));
        Check(ReadGameplay(root) == (0,1,0), "keep strength and change mode");
        GameTextLanguage.Apply(root, "en");
        Check(ReadGameplay(root) == (0,1,0) && GameTextLanguage.Read(root) == "en", "language-only save leaves all controls intact");
        Check(Digest(first) == digest, "earlier revision unchanged");
        var before = Get(root, slot);
        using (File.Open(before.Files[0], FileMode.Open, FileAccess.Read, FileShare.None))
            Reject(() => GameTextLanguage.Apply(root, null, auto), "locked profile cannot be overwritten");
        Check(Get(root,slot).Highest == before.Highest, "failed edit does not advance revision");

        var payload = File.ReadAllBytes(before.Files[0]);
        payload[^1] ^= 1;
        File.WriteAllBytes(before.Files[0],payload);
        Reject(() => GameTextLanguage.Apply(root, null, auto), "corrupt profile rejected before editing");
        Check(File.ReadAllBytes(before.Files[0]).SequenceEqual(payload), "corrupt file left untouched");

        var doc = "{ \"$0x8c1c3948\":{\"$0x1141d443\":6,\"$0x112b5803\":0,\"unknown\":{\"$0x8bbdfc6f\":71,\"z\":7.000000}} }";
        var json = new GameProfileJson(Encoding.UTF8.GetBytes(doc));
        auto.Write(json);
        Check(Encoding.UTF8.GetString(json.Body.Span).Contains("\"unknown\":{\"$0x8bbdfc6f\":71,\"z\":7.000000}"),
            "same key in an unrelated section and precision preserved");
        string profile = Encoding.UTF8.GetString(json.Body.Span);
        Reject(() => auto.Write(new GameProfileJson(Encoding.UTF8.GetBytes(profile.Replace("\"$v\":5.0", "\"$v\":6.0")))),
            "unsupported controls version rejected");
        Reject(() => auto.Write(new GameProfileJson(Encoding.UTF8.GetBytes(profile.Replace("\"$0x18a3fb95\":0", "\"$0x18a3fb95\":true")))),
            "unexpected targeting type rejected");
        Reject(() => auto.Write(new GameProfileJson(Encoding.UTF8.GetBytes(doc.Replace(":6,",":7,")))), "unsupported profile version rejected");
        Reject(() => new GameProfileJson("{\"$0x8c1c3948\":{},\"$0x8c1c3948\":{}}"u8.ToArray()), "duplicate path rejected");
        Reject(() => new GameProfileJson(Encoding.UTF8.GetBytes(doc + "{}")), "trailing JSON rejected");
    }

    // Compare against the game's actual settings file independently of the writer.
    internal static (int Movement, int Target, int Strength) ReadGameplay(string root)
    {
        var slot = Get(root,"SettingsProfileSettings");
        NativeSaves.CheckGameData(slot,true,Token);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(slot.Files[0]).AsMemory(0x170));
        var controls = doc.RootElement.GetProperty("$0x8c1c3948").GetProperty("$0x23683a0d");
        var aim = controls.GetProperty("$0xa5341017");
        return (controls.GetProperty("$0xcb20b040").GetProperty("$0x8bbdfc6f").GetInt32(),
                aim.GetProperty("$0x18a3fb95").GetInt32(), aim.GetProperty("$0xf1e7bcb2").GetInt32());
    }
}
