using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutItemEditor;

// Compile with src/*.cs and /main:PartyStorageChecks. Uses a fresh synthetic slot only.
internal static class PartyStorageChecks
{
    private const string Proto = @"proto\critters\00000062.pro";
    private const string Revision = "20261222-010203-abcd0123";

    private static void Check(string name, bool result)
    {
        if (!result) throw new Exception("FAIL party.save " + name);
        Console.WriteLine("PASS party.save " + name);
    }

    private static string Reject(Action action)
    {
        try { action(); }
        catch (IOException error) { return error.Message; }
        throw new Exception("FAIL party.save unexpected success");
    }

    private static string Fingerprint(byte map, byte proto, byte save)
    {
        string manifest = "MAP.SAV\n" + PrototypeFields.Hash(new[] { map }) + "\n"
            + "PROTO\\CRITTERS\\00000062.PRO\n" + PrototypeFields.Hash(new[] { proto }) + "\n"
            + "SAVE.DAT\n" + PrototypeFields.Hash(new[] { save }) + "\n";
        return PrototypeFields.Hash(Encoding.UTF8.GetBytes(manifest));
    }

    private static void Run(string root)
    {
        string game = Path.Combine(root, "PartyStorageTest.exe");
        string slot = Path.Combine(root, "SLOT01");
        string backup = Path.Combine(root, "backup", Revision, "SLOT01");
        string marker = Path.Combine(root, ".fallout-party-SLOT01.pending");
        string save = Path.Combine(slot, "SAVE.DAT");
        string proto = Path.Combine(slot, Proto);
        string map = Path.Combine(slot, "MAP.SAV");
        Directory.CreateDirectory(Path.GetDirectoryName(proto));
        File.WriteAllBytes(save, new byte[] { 1 });
        File.WriteAllBytes(map, new byte[] { 2 });
        File.WriteAllBytes(proto, new byte[] { 3 });
        File.WriteAllText(Path.Combine(slot, "SAVE.DAT~RF123.TMP"), "temporary");
        var before = PartyStorage.Snapshot(slot);
        Check("all files and subfolders except known temporary files", before.Count == 3 &&
            before[Proto] == PrototypeFields.Hash(new byte[] { 3 }));

        var files = new Dictionary<string, byte[]> {
            { "MAP.SAV", new byte[] { 4 } }, { Proto, new byte[] { 5 } }, { "SAVE.DAT", new byte[] { 6 } }
        };
        string result = PartyStorage.Commit(slot, backup, game, before,
            new Dictionary<string, byte[]> { { "SAVE.DAT", new byte[] { 1 } } });
        Check("no change skips backup", result == "" && !Directory.Exists(backup));

        DateTime original = File.GetLastWriteTimeUtc(proto);
        File.WriteAllBytes(proto, new byte[] { 7 });
        File.SetLastWriteTimeUtc(proto, original);
        Reject(() => PartyStorage.Commit(slot, backup, game, before, files));
        Check("same size and timestamp conflict", File.ReadAllBytes(proto).Single() == 7 &&
            File.ReadAllBytes(save).Single() == 1 && !Directory.Exists(backup));
        File.WriteAllBytes(proto, new byte[] { 3 });
        string extra = Path.Combine(slot, "x.tmp");
        File.WriteAllText(extra, "unknown");
        Reject(() => PartyStorage.Commit(slot, backup, game, before, files));
        Check("unexpected file preserved", File.ReadAllText(extra) == "unknown" && !Directory.Exists(backup));
        File.Delete(extra);

        string badRoot = Path.Combine(root, "blocked");
        File.WriteAllText(badRoot, "blocked");
        Reject(() => PartyStorage.Commit(slot, Path.Combine(badRoot, Revision, "SLOT01"), game, before, files));
        Check("backup failure before any replacement", !File.Exists(marker) && File.ReadAllBytes(map).Single() == 2);

        using (File.Open(save, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string error = Reject(() => PartyStorage.Commit(slot, backup, game, before, files));
            Check("last file locked, earlier replacements rolled back", error.Contains("已撤回") &&
                !File.Exists(marker) && File.ReadAllBytes(save).Single() == 1 &&
                File.ReadAllBytes(map).Single() == 2 && File.ReadAllBytes(proto).Single() == 3 &&
                Directory.GetFiles(slot, "*", SearchOption.AllDirectories).Length == 4);
        }

        string retry = Path.Combine(root, "retry", Revision, "SLOT01");
        Check("retry writes all three files", PartyStorage.Commit(slot, retry, game, before, files) == retry &&
            !File.Exists(marker) && files.All(pair => File.ReadAllBytes(Path.Combine(slot, pair.Key)).SequenceEqual(pair.Value)) &&
            Directory.GetFiles(slot, "*", SearchOption.AllDirectories).Length == 4);
        Check("backup contains exact original files", Directory.GetFiles(retry, "*", SearchOption.AllDirectories).Length == 3 &&
            File.ReadAllBytes(Path.Combine(retry, "SAVE.DAT")).Single() == 1 &&
            File.ReadAllBytes(Path.Combine(retry, "MAP.SAV")).Single() == 2 &&
            File.ReadAllBytes(Path.Combine(retry, Proto)).Single() == 3);
        Reject(() => PartyStorage.Commit(slot, backup, game, before, files));
        Check("stale draft cannot repeat", File.ReadAllBytes(save).Single() == 6);

        File.WriteAllText(marker, Revision + "\n" + Fingerprint(2, 3, 1) + "\n" + Fingerprint(4, 5, 6));
        PartyStorage.CheckPending(slot, false);
        Check("completed write can reopen read-only", File.Exists(marker));
        Check("reopen reports the completed state", PartyStorage.CheckPending(slot, false).Contains("已寫入"));
        File.Copy(Path.Combine(retry, "SAVE.DAT"), save, true);
        Check("interrupted write reports specific backup", Reject(() => PartyStorage.CheckPending(slot, true)).Contains(Revision)
            && File.Exists(marker) && File.ReadAllBytes(map).Single() == 4);
        File.Copy(Path.Combine(retry, "MAP.SAV"), map, true);
        File.Copy(Path.Combine(retry, Proto), proto, true);
        Check("reopen distinguishes the restored state", PartyStorage.CheckPending(slot, false).Contains("寫入前"));
        PartyStorage.CheckPending(slot, true);
        Check("restored slot released", !File.Exists(marker) && File.ReadAllBytes(proto).Single() == 3);
    }

    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "PartyStorageChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { Run(root); }
        finally { Directory.Delete(root, true); }
    }
}
