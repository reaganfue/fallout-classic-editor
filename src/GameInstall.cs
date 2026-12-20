using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public sealed class GameInstall
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Big5 = Encoding.GetEncoding(950,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    private static readonly Regex VdfPath = new Regex(
        @"^\s*""(?:path|\d+)""\s*""((?:\\.|[^""\\])*)""",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex VdfEscape = new Regex(@"\\([""\\])", RegexOptions.CultureInvariant);

    public string GameRoot { get; private set; }
    public string DataRoot { get; private set; }
    public string MasterPath { get; private set; }
    public string CritterPath { get; private set; }

    public static GameInstall Find(int gameNumber, string currentDataPath, string currentMasterPath,
        string currentCritterPath)
    {
        string ceFolder = CeFolder(gameNumber);
        string[] candidates = {
            ParentOf(currentDataPath),
            PathIn(ParentOf(currentMasterPath), ceFolder),
            PathIn(ParentOf(currentCritterPath), ceFolder)
        };

        foreach (string candidate in candidates)
        {
            GameInstall existing = FromRoot(gameNumber, candidate);
            if (existing != null &&
                SamePath(existing.DataRoot, currentDataPath) &&
                SamePath(existing.MasterPath, currentMasterPath) &&
                SamePath(existing.CritterPath, currentCritterPath))
                return existing;
        }

        foreach (string folder in SteamFolders(gameNumber))
        {
            GameInstall discovered = FromRoot(gameNumber, Path.Combine(folder, ceFolder));
            if (discovered != null)
                return discovered;
        }

        return null;
    }

    internal static List<string> FindTranslatedRoots(string platform, int edition, out List<string> originals)
    {
        string ceFolder = CeFolder(edition);
        var roots = new List<string>();
        originals = new List<string>();
        var steam = new HashSet<string>(SteamFolders(edition), PathComparer);
        IEnumerable<string> locations = platform == "GOG" ? GogFolders(edition) : steam;
        var seen = new HashSet<string>(PathComparer);
        foreach (string location in locations)
        {
            string original = Normalize(location);
            if (original == null || !seen.Add(original) || (platform == "GOG" && steam.Contains(original)))
                continue;
            GameInstall translated = FromRoot(edition, Path.Combine(original, ceFolder));
            if (translated != null)
                roots.Add(translated.GameRoot);
            if (File.Exists(Path.Combine(original, edition == 1 ? "falloutw.exe" : "fallout2.exe")) &&
                File.Exists(Path.Combine(original, "master.dat")) && File.Exists(Path.Combine(original, "critter.dat")) &&
                (edition == 1 || File.Exists(Path.Combine(original, "patch000.dat"))))
                originals.Add(original);
        }
        return roots;
    }

    internal static string IdentifyPlatform(int edition, string translatedRoot)
    {
        string parent = ParentOf(translatedRoot);
        if (parent == null)
            return null;
        foreach (string folder in SteamFolders(edition))
            if (PathComparer.Equals(parent, Normalize(folder)))
                return "Steam";
        if (HasGogMarker(parent, GogProductIds(edition)))
            return "GOG";
        foreach (string folder in GogFolders(edition))
            if (PathComparer.Equals(parent, Normalize(folder)))
                return "GOG";
        return null;
    }

    internal static string ConfigurationFile(int edition, string ceRoot)
    {
        string name = edition == 1 ? "fallout" : "fallout2";
        string config = Path.Combine(ceRoot, name + ".cfg");
        return File.Exists(config) ? config : Path.Combine(ceRoot, name + ".default.cfg");
    }

    public static GameInstall FromRoot(int gameNumber, string root)
    {
        CeFolder(gameNumber);
        root = Normalize(root);
        if (root == null || !Directory.Exists(root))
            return null;

        bool firstGame = gameNumber == 1;
        string exe = Path.Combine(root, firstGame ? "fallout-ce.exe" : "fallout2-ce.exe");
        if (!File.Exists(exe))
            return null;

        Dictionary<string, string> system = ReadSystemSection(ConfigurationFile(gameNumber, root));
        if (system == null)
            return null;

        string language;
        if (!system.TryGetValue("language", out language) ||
            !PathComparer.Equals(language, firstGame ? "english" : "cht"))
            return null;

        string gbk;
        if (firstGame && (!system.TryGetValue("gbk_messages", out gbk) || gbk != "1"))
            return null;

        string data = ConfigPath(root, system, "master_patches", "data");
        string master = ConfigPath(root, system, "master_dat", "master.dat");
        string critter = ConfigPath(root, system, "critter_dat", "critter.dat");
        if (!Directory.Exists(data) || !File.Exists(master) || !File.Exists(critter) ||
            !File.Exists(Path.Combine(data, "text", language, "game", "pro_item.msg")))
            return null;

        return new GameInstall {
            GameRoot = root, DataRoot = data, MasterPath = master, CritterPath = critter
        };
    }

    internal static string CeFolder(int gameNumber)
    {
        switch (gameNumber)
        {
            case 1: return "Fallout_ZH_Hant";
            case 2: return "Fallout2_ZH_Hant";
            default: throw new ArgumentOutOfRangeException("gameNumber");
        }
    }

    private static string ConfigPath(string root, Dictionary<string, string> settings,
        string key, string defaultValue)
    {
        string value;
        if (!settings.TryGetValue(key, out value) || String.IsNullOrWhiteSpace(value))
            value = defaultValue;
        try
        {
            return Normalize(Path.IsPathRooted(value) ? value : Path.Combine(root, value));
        }
        catch (ArgumentException) { return null; }
    }

    private static Dictionary<string, string> ReadSystemSection(string path)
    {
        string source = ReadText(path);
        if (source == null)
            return null;

        var system = new Dictionary<string, string>(PathComparer);
        bool withinSystem = false;
        using (var reader = new StringReader(source))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#"))
                    continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    withinSystem = PathComparer.Equals(line, "[system]");
                    continue;
                }

                int separator = line.IndexOf('=');
                if (withinSystem && separator > 0)
                    system[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
            }
        }
        return system;
    }

    private static IEnumerable<string> SteamFolders(int edition)
    {
        string id = edition == 1 ? "38400" : "38410";
        string defaultFolder = edition == 1 ? "Fallout" : "Fallout 2";
        var seen = new HashSet<string>(PathComparer);
        foreach (string library in GetSteamLibraries())
        {
            string folder = Normalize(GetSteamGameFolder(library, id));
            if (Directory.Exists(folder) && seen.Add(folder))
                yield return folder;
        }
        foreach (string root in GetSteamRoots())
        {
            string folder = Path.Combine(root, "steamapps", "common", defaultFolder);
            if (Directory.Exists(folder) && seen.Add(folder))
                yield return folder;
        }
    }

    private static string[] GogProductIds(int edition)
    {
        return edition == 1 ? new[] { "1440148836", "1440166342", "1" }
            : new[] { "1440151285", "1440166436", "2" };
    }

    private static IEnumerable<string> GogFolders(int edition)
    {
        string[] ids = GogProductIds(edition);
        var libraries = new HashSet<string>(PathComparer);
        AddDirectory(libraries, PathIn(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"GOG Galaxy\Games"));
        AddDirectory(libraries, PathIn(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"GOG Galaxy\Games"));
        var registered = new HashSet<string>(PathComparer);
        foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                foreach (string id in ids)
                {
                    AddDirectory(registered, RegistryValue(hive, view, @"SOFTWARE\GOG.com\Games\" + id, "path"));
                    string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + id + "_is1";
                    if (PathComparer.Equals(RegistryValue(hive, view, uninstall, "Publisher"), "GOG.com"))
                        AddDirectory(registered, RegistryValue(hive, view, uninstall, "InstallLocation"));
                }
                AddDirectory(libraries, RegistryValue(hive, view, @"SOFTWARE\GOG.com\GalaxyClient\paths", "library"));
            }
        }

        foreach (DriveInfo drive in DriveInfo.GetDrives())
            if (drive.DriveType == DriveType.Fixed)
                AddDirectory(libraries, Path.Combine(drive.Name, "GOG Games"));

        string[] folders = edition == 1 ? new[] { "Fallout", "Fallout Classic" }
            : new[] { "Fallout 2", "Fallout2", "Fallout 2 Classic" };
        foreach (string library in libraries)
        {
            foreach (string name in folders)
            {
                string folder = Path.Combine(library, name);
                if (HasGogMarker(folder, ids))
                    AddDirectory(registered, folder);
            }
        }
        return registered;
    }

    private static bool HasGogMarker(string folder, string[] ids)
    {
        foreach (string id in ids)
            if (File.Exists(Path.Combine(folder, "goggame-" + id + ".info")))
                return true;
        return false;
    }

    private static void AddDirectory(HashSet<string> paths, string candidate)
    {
        string path = Normalize(candidate);
        if (Directory.Exists(path))
            paths.Add(path);
    }

    private static IEnumerable<string> GetSteamLibraries()
    {
        var seen = new HashSet<string>(PathComparer);
        foreach (string root in GetSteamRoots())
        {
            if (seen.Add(root))
                yield return root;

            string vdf = ReadText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
            if (vdf == null)
                continue;
            foreach (Match match in VdfPath.Matches(vdf))
            {
                string library = Normalize(UnescapeVdf(match.Groups[1].Value));
                if (Directory.Exists(library) && seen.Add(library))
                    yield return library;
            }
        }
    }

    private static string GetSteamGameFolder(string root, string appId)
    {
        string steamApps = Path.Combine(root, "steamapps");
        string manifest = ReadText(Path.Combine(steamApps, "appmanifest_" + appId + ".acf"));
        if (manifest == null || !String.Equals(VdfValue(manifest, "appid"), appId, StringComparison.Ordinal))
            return null;
        string folder = VdfValue(manifest, "installdir");
        if (String.IsNullOrEmpty(folder) || folder == "." || folder == ".." ||
            folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        return Path.Combine(steamApps, "common", folder);
    }

    private static string VdfValue(string text, string key)
    {
        Match match = Regex.Match(text, @"^\s*""" + Regex.Escape(key) + @"""\s*""((?:\\.|[^""\\])*)""",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        return match.Success ? UnescapeVdf(match.Groups[1].Value) : null;
    }

    private static string UnescapeVdf(string value)
    {
        return VdfEscape.Replace(value, "$1");
    }

    private static IEnumerable<string> GetSteamRoots()
    {
        string unqualified = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string[] candidates = {
            RegistryValue(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Valve\Steam", "SteamPath"),
            RegistryValue(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"),
            RegistryValue(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"),
            PathIn(x86, "Steam"),
            PathIn(unqualified, "Steam")
        };

        var seen = new HashSet<string>(PathComparer);
        foreach (string candidate in candidates)
        {
            string root = Normalize(candidate);
            if (Directory.Exists(root) && seen.Add(root))
                yield return root;
        }
    }

    private static string RegistryValue(RegistryHive hive, RegistryView view, string key, string name)
    {
        try
        {
            using (RegistryKey registry = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey entry = registry.OpenSubKey(key))
                return entry == null ? null : entry.GetValue(name) as string;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
    }

    private static string ReadText(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            string text;
            try { text = Utf8.GetString(bytes); }
            catch (DecoderFallbackException) { text = Big5.GetString(bytes); }
            return text.TrimStart('\uFEFF');
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
        catch (DecoderFallbackException) { return null; }
    }

    private static bool SamePath(string left, string right)
    {
        return PathComparer.Equals(left, Normalize(right));
    }

    private static string ParentOf(string path)
    {
        path = Normalize(path);
        return path == null ? null : Path.GetDirectoryName(path);
    }

    private static string PathIn(string root, string child)
    {
        return String.IsNullOrEmpty(root) ? null : Path.Combine(root, child);
    }

    private static string Normalize(string path)
    {
        if (String.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            if (!Path.IsPathRooted(path) || Path.GetPathRoot(path).Length < 3)
                return null;
            string full = Path.GetFullPath(path);
            return full.Length == Path.GetPathRoot(full).Length
                ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (PathTooLongException) { return null; }
        catch (SecurityException) { return null; }
    }
}