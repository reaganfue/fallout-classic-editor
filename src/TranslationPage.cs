using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    internal sealed class TranslationPage : TabPage
    {
        private readonly string scriptPath;
        private readonly string guidePath;
        private readonly Button firstGame;
        private readonly Button secondGame;
        private readonly Label hint = new Label();
        private const string Instruction = "請先關閉 Steam 遊戲，再選擇要安裝的繁中補丁。程式會自動尋找遊戲位置。";

        internal static void AddTo(TabControl tabs)
        {
            var executableFolder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            if (!String.Equals(executableFolder.Name, "dist", StringComparison.OrdinalIgnoreCase)
                || executableFolder.Parent == null)
                return;
            string root = executableFolder.Parent.FullName;
            string script = Path.Combine(root, "scripts", "Install-Translation.ps1");
            string guide = Path.Combine(root, "docs", "整合使用說明.txt");
            if (File.Exists(script) || File.Exists(guide))
                tabs.TabPages.Add(new TranslationPage(script, guide));
        }

        private TranslationPage(string script, string guide) : base("繁中安裝與說明")
        {
            scriptPath = script;
            guidePath = guide;
            var layout = new FlowLayoutPanel {
                Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(16)
            };
            hint.Text = Instruction;
            hint.AutoSize = true;
            hint.Margin = new Padding(3, 3, 3, 12);
            layout.Controls.Add(hint);
            firstGame = AddAction(layout, "安裝《異塵餘生 1》繁中補丁…", () => ChooseGame(1));
            secondGame = AddAction(layout, "安裝《異塵餘生 2》繁中補丁…", () => ChooseGame(2));
            AddAction(layout, "開啟整合使用說明", delegate {
                if (!File.Exists(guidePath))
                    throw new FileNotFoundException("請重新解壓完整整合包，找不到說明檔。\r\n" + guidePath);
                using (Process.Start(new ProcessStartInfo(guidePath) { UseShellExecute = true })) { }
                return Task.FromResult(0);
            });
            Controls.Add(layout);
        }

        private Button AddAction(Control parent, string caption, Func<Task> action)
        {
            var button = new Button {
                Text = caption, AutoSize = true, Cursor = Cursors.Hand,
                Padding = new Padding(10, 3, 10, 3), Margin = new Padding(3, 3, 3, 7)
            };
            button.Click += async delegate {
                try { await action(); }
                catch (Exception error) {
                    if (!IsDisposed)
                        MessageBox.Show(FindForm(), error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            parent.Controls.Add(button);
            return button;
        }

        private async Task ChooseGame(int edition)
        {
            if (!firstGame.Enabled || !secondGame.Enabled)
                return;
            if (!File.Exists(scriptPath))
                throw new FileNotFoundException("請重新解壓完整整合包，找不到安裝程式。\r\n" + scriptPath);
            string title = edition == 1 ? "《異塵餘生 1》" : "《異塵餘生 2》";
            string target;
            firstGame.Enabled = secondGame.Enabled = false;
            hint.Text = "正在 Steam 收藏庫中尋找" + title + "…";
            try {
                target = await LocateGame(edition);
            }
            finally {
                if (!IsDisposed) {
                    firstGame.Enabled = secondGame.Enabled = true;
                    hint.Text = Instruction;
                }
            }
            if (IsDisposed)
                return;

            string build = edition == 1 ? "300289" : "303136";
            string ceFolder = edition == 1 ? "Fallout_ZH_Hant" : "Fallout2_ZH_Hant";
            string summary = "安裝 " + title + " 繁中補丁，適用 Steam Build " + build + "。\r\n\r\n"
                + "原版遊戲目錄\r\n" + target + "\r\n\r\n繁中遊戲目錄\r\n" + Path.Combine(target, ceFolder)
                + "\r\n\r\n請先備份存檔、設定與自訂模組，並結束所有 Steam 遊戲。"
                + "安裝器會寫入補丁並設定此遊戲的 Steam 啟動選項，必要時會關閉並重開 Steam。\r\n\r\n開始安裝？";
            if (MessageBox.Show(FindForm(), summary, "確認安裝" + title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            ShowInstaller(edition, target, title);
        }

        private async Task<string> LocateGame(int edition)
        {
            using (Process finder = Process.Start(InstallerStartInfo(edition, null))) {
                Task<string> output = finder.StandardOutput.ReadToEndAsync();
                Task<string> error = finder.StandardError.ReadToEndAsync();
                await Task.WhenAll(output, error, Task.Run((Action)finder.WaitForExit)).ConfigureAwait(false);
                if (finder.ExitCode != 0) {
                    string detail = error.Result.Trim();
                    throw new InvalidOperationException(detail.Length != 0 ? detail :
                        "無法取得遊戲位置。請確認已從 Steam 安裝這一代遊戲，再重試。");
                }
                string path = output.Result.TrimEnd('\r', '\n');
                string executable = edition == 1 ? "FALLOUTW.EXE" : "fallout2.exe";
                if (String.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                    || !Path.IsPathRooted(path) || Path.GetPathRoot(path).Length < 3
                    || !File.Exists(Path.Combine(path, executable)))
                    throw new InvalidDataException("Steam 未傳回有效的原版遊戲位置。請在收藏庫確認 " + executable + " 已安裝，再重試。");
                return path;
            }
        }

        private void ShowInstaller(int edition, string target, string title)
        {
            using (var window = new Form {
                Text = title + "繁中安裝", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(670, 400), MinimumSize = new Size(460, 260),
                Font = Font, ShowInTaskbar = false, MinimizeBox = false
            }) {
                var log = new TextBox {
                    Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, AccessibleName = "安裝紀錄",
                    BackColor = SystemColors.Window, Text = "正在安裝至 " + target + "\r\n"
                };
                var close = new Button { Text = "關閉", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
                var actions = new FlowLayoutPanel {
                    Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft
                };
                actions.Controls.Add(close);
                window.Controls.Add(log);
                window.Controls.Add(actions);
                window.CancelButton = close;
                window.FormClosing += delegate(object sender, FormClosingEventArgs args) {
                    if (args.CloseReason == CloseReason.UserClosing && !close.Enabled)
                        args.Cancel = true;
                };
                window.Shown += async delegate {
                    try {
                        using (Process installer = Process.Start(InstallerStartInfo(edition, target))) {
                            await Task.WhenAll(AppendLines(installer.StandardOutput, log),
                                AppendLines(installer.StandardError, log), Task.Run((Action)installer.WaitForExit));
                            log.AppendText(installer.ExitCode == 0
                                ? "\r\n安裝完成。請從 Steam 收藏庫啟動遊戲。"
                                : "\r\n安裝未完成。請查看上方紀錄。結束代碼 " + installer.ExitCode);
                        }
                    }
                    catch (Exception error) { log.AppendText("\r\n安裝未完成。" + error.Message); }
                    finally { close.Enabled = true; close.Focus(); }
                };
                window.ShowDialog(this);
            }
        }

        private ProcessStartInfo InstallerStartInfo(int edition, string target)
        {
            // Pass paths as process data so PowerShell never interprets directory names as commands.
            string command = "[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false); "
                + "$ErrorActionPreference = 'Stop'; try { & $env:FALLOUT_INSTALL_SCRIPT "
                + "-Edition $env:FALLOUT_INSTALL_EDITION "
                + (target == null ? "-Action Locate" : "-Action Install -GameDir $env:FALLOUT_INSTALL_TARGET")
                + "; exit $LASTEXITCODE } "
                + "catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            var start = new ProcessStartInfo {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoLogo -NoProfile -NonInteractive -Command \"" + command + "\"",
                WorkingDirectory = Path.GetDirectoryName(scriptPath),
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["FALLOUT_INSTALL_SCRIPT"] = scriptPath;
            start.EnvironmentVariables["FALLOUT_INSTALL_EDITION"] = edition == 1 ? "1" : "2";
            if (target != null)
                start.EnvironmentVariables["FALLOUT_INSTALL_TARGET"] = target;
            return start;
        }

        private static async Task AppendLines(StreamReader reader, TextBox log)
        {
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
                log.AppendText(line + Environment.NewLine);
        }
    }
}
