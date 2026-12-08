using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Fallout Traditional Chinese Launcher")]
[assembly: AssemblyProduct("Fallout Traditional Chinese Integration")]
[assembly: AssemblyVersion("1.0.0.0")]

internal static class GalaxyLauncher
{
#if FALLOUT2
    private const string Title = "《異塵餘生 2》繁中版";
    private const string GameFolder = "Fallout2_ZH_Hant";
    private const string Engine = "fallout2-ce.exe";
    private const string Config = "fallout2";
    private const string Resolution = "f2_res";
    private const string InstallLock = ".fallout-2-zh-hant.lock";
#else
    private const string Title = "《異塵餘生 1》繁中版";
    private const string GameFolder = "Fallout_ZH_Hant";
    private const string Engine = "fallout-ce.exe";
    private const string Config = "fallout";
    private const string Resolution = "f1_res";
    private const string InstallLock = ".fallout-1-zh-hant.lock";
#endif

    [STAThread]
    private static int Main()
    {
        try
        {
            return Run(AppDomain.CurrentDomain.BaseDirectory);
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message + "\r\n\r\n請關閉遊戲與正在執行的安裝作業，並在整合工具核對繁中安裝。",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static int Run(string root)
    {
        CheckPath(root, true, true);
        // Serialize first-run files and CE startup with the existing package installer.
        Process child;
        using (new FileStream(Path.Combine(root, InstallLock), FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose))
        {
            string game = Path.Combine(root, GameFolder);
            CheckPath(game, true, true);
            string data = Path.Combine(game, "data");
            CheckPath(data, true, false);
            CheckPath(Path.Combine(data, "SAVEGAME"), true, false);
            string engine = Path.Combine(game, Engine);
            CheckPath(engine, false, true);
            InitializeSetting(game, Config + ".cfg", Config + ".default.cfg", true);
            InitializeSetting(game, Resolution + ".ini", Resolution + ".default.ini", false);
            child = Process.Start(new ProcessStartInfo
            {
                FileName = engine,
                WorkingDirectory = game,
                UseShellExecute = false
            });
        }
        if (child == null)
            throw new InvalidOperationException("Windows 無法啟動繁中遊戲。");
        using (child)
        {
            child.WaitForExit();
            return child.ExitCode;
        }
    }

    private static bool CheckPath(string path, bool directory, bool required)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            if (required)
                throw;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            if (required)
                throw;
            return false;
        }
        if ((attributes & FileAttributes.ReparsePoint) != 0 ||
            ((attributes & FileAttributes.Directory) != 0) != directory)
            throw new IOException("繁中版的檔案路徑無法安全使用：" + path);
        return true;
    }

    private static void InitializeSetting(string game, string name, string templateName, bool required)
    {
        string target = Path.Combine(game, name);
        string template = Path.Combine(game, templateName);
        bool exists = CheckPath(target, false, false);
        bool hasTemplate = CheckPath(template, false, !exists && required);
        if (exists || !hasTemplate)
            return;

        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(template, temporary);
            try
            {
                File.Move(temporary, target);
            }
            catch (IOException)
            {
                if (!CheckPath(target, false, false))
                    throw;
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
