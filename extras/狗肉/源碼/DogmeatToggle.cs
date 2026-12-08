using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class DogmeatToggle
{
    private const string Option = "dogmeat_super";
    private const string Branch = "Fallout_ZH_Hant";
    private const string CurrentEngine = "031B554C13AEC34454BAEA9ADE858BDD9A5B6BDBDBD9F4B3DB7C5FBA6970BFC1";
    private const string LegacyEngine = "047A895043DD10C7F320BC1564EFBA10C4DC3450975C045AED7E255351A005F4";
    private const string AppRegistry = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 38400";
    private const string KeyMutex = @"Local\Fallout1DogmeatToggle";
    private static readonly Encoding ByteEncoding = Encoding.GetEncoding(28591);

#if ENABLE_SUPER_DOGMEAT
    private const string RequestedValue = "1";
    private const string Title = "啟用超狗";
    private const string Success = "已啟用超狗。下次從 Steam 啟動一代時，入隊的狗肉會套用超狗能力。";
#else
    private const string RequestedValue = "0";
    private const string Title = "恢復原版狗肉";
    private const string Success = "已恢復狗肉的原版設定。下次從 Steam 啟動一代時生效。";
#endif

    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = Array.IndexOf(args, "--quiet") >= 0;
        try
        {
            bool checkOnly = false;
            string specifiedGame = null;
            for (int index = 0; index < args.Length; ++index)
            {
                if (args[index] == "--quiet") continue;
                if (args[index] == "--check") { checkOnly = true; continue; }
                if (args[index] == "--game-dir" && index + 1 < args.Length)
                {
                    specifiedGame = args[++index];
                    continue;
                }
                throw new ArgumentException("無法識別啟動參數。");
            }

            string game = FindGame(specifiedGame);
            string branch = Path.Combine(game, Branch);
            string engine = Path.Combine(branch, "fallout-ce.exe");
            string engineHash = File.Exists(engine) ? Digest(engine) : null;
            if (engineHash != CurrentEngine && engineHash != LegacyEngine)
                throw new InvalidOperationException("此目錄需要相容的《異塵餘生 1》狗肉繁中版。請使用資料夾內的繁中安裝基底。");

            string config = Path.Combine(branch, "fallout.cfg");
            using (Mutex gate = new Mutex(false, KeyMutex))
            {
                bool acquired;
                try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new IOException("另一個狗肉切換工具正在執行。");
                try
                {
                    if (!checkOnly) EnsureClosed(game);
                    bool exists = File.Exists(config);
                    string input = exists ? config : Path.Combine(branch, "fallout.default.cfg");
                    byte[] before = File.ReadAllBytes(input);
                    byte[] after = SetOption(before);
                    if (!checkOnly && (!exists || !SameBytes(before, after)))
                    {
                        EnsureClosed(game);
                        if (exists != File.Exists(config) || (exists && !SameBytes(before, File.ReadAllBytes(config))))
                            throw new IOException("遊戲設定剛被其他程式改動。請關閉該程式再試。");
                        WriteAtomically(config, after, exists);
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
            if (!quiet && !checkOnly)
                MessageBox.Show(Success, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception error)
        {
            if (!quiet) MessageBox.Show(error.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    private static string FindGame(string specified)
    {
        if (specified != null)
        {
            if (IsFalloutRoot(specified)) return Path.GetFullPath(specified);
            throw new DirectoryNotFoundException("指定位置缺少《異塵餘生 1》的 FALLOUTW.EXE 或 MASTER.DAT。");
        }

        for (DirectoryInfo folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
             folder != null; folder = folder.Parent)
            if (IsFalloutRoot(folder.FullName)) return folder.FullName;

        string registered = RegisteredGame();
        if (IsFalloutRoot(registered)) return Path.GetFullPath(registered);

        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (String.IsNullOrWhiteSpace(steam))
            steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        string normal = Path.Combine(steam, "steamapps", "common", "Fallout");
        if (IsFalloutRoot(normal)) return Path.GetFullPath(normal);

        string libraries = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraries))
        {
            const string pathEntry = "\"path\"\\s+\"([^\"]+)\"";
            foreach (Match entry in Regex.Matches(File.ReadAllText(libraries), pathEntry, RegexOptions.IgnoreCase))
            {
                string apps = Path.Combine(entry.Groups[1].Value.Replace(@"\\", @"\"), "steamapps");
                string candidate = Path.Combine(apps, "common", "Fallout");
                if (File.Exists(Path.Combine(apps, "appmanifest_38400.acf")) && IsFalloutRoot(candidate))
                    return Path.GetFullPath(candidate);
            }
        }
        throw new DirectoryNotFoundException("找不到 Steam 的《異塵餘生 1》。可以把這個執行檔放在遊戲根目錄再雙擊。");
    }

    private static string RegisteredGame()
    {
        using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (RegistryKey app = machine.OpenSubKey(AppRegistry))
            return app == null ? null : app.GetValue("InstallLocation") as string;
    }

    private static bool IsFalloutRoot(string path)
    {
        return !String.IsNullOrWhiteSpace(path)
            && File.Exists(Path.Combine(path, "FALLOUTW.EXE"))
            && File.Exists(Path.Combine(path, "MASTER.DAT"));
    }

    private static void EnsureClosed(string game)
    {
        string prefix = game.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (string name in new[] { "fallout-ce", "falloutw", "falloutwHR", "FalloutLauncher" })
        {
            foreach (Process gameProcess in Process.GetProcessesByName(name))
            {
                using (gameProcess)
                {
                    try
                    {
                        if (gameProcess.MainModule.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("請先存檔並關閉《異塵餘生 1》，再切換狗肉設定。");
                    }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception)
                    {
                        if (!gameProcess.HasExited)
                            throw new IOException("有《異塵餘生 1》程式仍在執行。請先關閉再試。");
                    }
                }
            }
        }
    }

    private static byte[] SetOption(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            throw new InvalidDataException("fallout.cfg 的編碼與遊戲格式不符。");

        string text = ByteEncoding.GetString(bytes);
        bool byteOrderMark = text.StartsWith("\u00ef\u00bb\u00bf", StringComparison.Ordinal);
        if (byteOrderMark) text = text.Substring(3);
        string newline = text.Contains("\r\n") ? "\r\n" : text.Contains("\n") ? "\n" : text.Contains("\r") ? "\r" : "\r\n";
        StringBuilder updated = new StringBuilder(text.Length + 32);
        bool inSystem = false;
        bool found = false;
        int systemEnd = -1;

        foreach (Match match in Regex.Matches(text, @"[^\r\n]*(?:\r\n|\n|\r|$)"))
        {
            string line = match.Value;
            if (line.Length == 0) continue;
            string code = line.TrimEnd('\r', '\n');
            int comment = code.IndexOf(';');
            if (comment >= 0) code = code.Substring(0, comment);
            int open = code.IndexOf('[');
            int close = open < 0 ? -1 : code.IndexOf(']', open + 1);
            if (close >= 0)
            {
                inSystem = String.Equals(code.Substring(open + 1, close - open - 1).Trim(), "system",
                                         StringComparison.OrdinalIgnoreCase);
            }
            else if (inSystem)
            {
                int equals = code.IndexOf('=');
                if (equals >= 0 && String.Equals(code.Substring(0, equals).Trim(), Option, StringComparison.OrdinalIgnoreCase))
                {
                    int start = equals + 1;
                    while (start < code.Length && Char.IsWhiteSpace(code[start])) ++start;
                    int end = code.TrimEnd().Length;
                    line = line.Substring(0, start) + RequestedValue + line.Substring(Math.Max(start, end));
                    found = true;
                }
            }
            updated.Append(line);
            if (inSystem) systemEnd = updated.Length;
        }

        if (!found)
        {
            int insert = systemEnd >= 0 ? systemEnd : updated.Length;
            bool needsBreak = insert > 0 && updated[insert - 1] != '\n' && updated[insert - 1] != '\r';
            updated.Insert(insert, (needsBreak ? newline : "") + (systemEnd < 0 ? "[system]" + newline : "")
                + Option + "=" + RequestedValue + newline);
        }
        if (byteOrderMark) updated.Insert(0, "\u00ef\u00bb\u00bf");
        return ByteEncoding.GetBytes(updated.ToString());
    }

    private static void WriteAtomically(string config, byte[] contents, bool exists)
    {
        string temporary = config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(contents, 0, contents.Length);
                stream.Flush(true);
            }
            if (exists) File.Replace(temporary, config, null);
            else File.Move(temporary, config);
            if (!SameBytes(contents, File.ReadAllBytes(config)))
                throw new IOException("寫入後的設定核對未通過。");
        }
        finally { File.Delete(temporary); }
    }

    private static bool SameBytes(byte[] first, byte[] second)
    {
        return System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(first, second);
    }

    private static string Digest(string path)
    {
        using (SHA256 hash = SHA256.Create())
        using (FileStream stream = File.OpenRead(path))
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
    }
}
