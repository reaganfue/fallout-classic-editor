using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;

namespace FalloutItemEditor
{
    [DataContract]
    internal class InstallLocation
    {
        [DataMember]
        public string Platform { get; set; }
        [DataMember]
        public string Path { get; set; }

        public override string ToString() { return Path; }
    }

    internal sealed class TranslationInstaller
    {
        private readonly string script;

        internal TranslationInstaller(string script)
        {
            this.script = script;
        }

        internal async Task<InstallLocation[]> Discover(int edition, string platform)
        {
            using (Process process = Start(edition, platform, "Discover", null))
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                await Task.WhenAll(output, error, Task.Run((Action)process.WaitForExit)).ConfigureAwait(false);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("無法偵測 " + platform + " 遊戲位置。\r\n" + error.Result.Trim());

                InstallLocation[] locations;
                using (var json = new MemoryStream(Encoding.UTF8.GetBytes(output.Result)))
                    locations = (InstallLocation[])new DataContractJsonSerializer(typeof(InstallLocation[])).ReadObject(json);
                if (locations == null)
                    throw new InvalidDataException("安裝工具未傳回遊戲位置。");

                string executable = edition == 1 ? "falloutw.exe" : "fallout2.exe";
                foreach (InstallLocation location in locations)
                {
                    if (location == null || location.Platform != platform || String.IsNullOrWhiteSpace(location.Path)
                        || !Path.IsPathRooted(location.Path) || Path.GetPathRoot(location.Path).Length < 3
                        || !File.Exists(Path.Combine(location.Path, executable)))
                        throw new InvalidDataException("安裝工具傳回無效的遊戲位置。");
                }
                return locations;
            }
        }

        internal Process Start(int edition, string platform, string action, string gameDirectory)
        {
            if (edition != 1 && edition != 2)
                throw new ArgumentOutOfRangeException("edition");
            if (platform != "Steam" && platform != "GOG")
                throw new ArgumentOutOfRangeException("platform");
            if (action != "Discover" && action != "Install" && action != "PrepareGalaxy")
                throw new ArgumentOutOfRangeException("action");
            if (!File.Exists(script))
                throw new FileNotFoundException("找不到繁中安裝腳本，請確認整合工具已完整解壓。", script);

            string arguments = "-NoLogo -NoProfile -NonInteractive -File " + Quote(script)
                + " -Edition " + edition + " -Platform " + platform + " -Action " + action + " -Utf8Output";
            if (gameDirectory != null)
                arguments += " -GameDir " + Quote(gameDirectory);

            return Process.Start(new ProcessStartInfo {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                WorkingDirectory = Path.GetDirectoryName(script),
                Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
        }

        private static string Quote(string path)
        {
            if (path.IndexOf('"') != -1)
                throw new ArgumentException("檔案路徑不能包含雙引號。", "path");
            int trailing = path.Length - path.TrimEnd('\\').Length;
            return "\"" + path + new string('\\', trailing) + "\"";
        }
    }
}
