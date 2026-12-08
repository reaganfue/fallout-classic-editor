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
            var hint = new Label {
                Text = "請先關閉 Steam 遊戲，再選擇要安裝繁中補丁的遊戲。",
                AutoSize = true, Margin = new Padding(3, 3, 3, 12)
            };
            layout.Controls.Add(hint);
            AddAction(layout, "安裝《異塵餘生 1》繁中補丁…", delegate { ChooseGame(1); });
            AddAction(layout, "安裝《異塵餘生 2》繁中補丁…", delegate { ChooseGame(2); });
            AddAction(layout, "開啟整合使用說明", delegate {
                if (!File.Exists(guidePath))
                    throw new FileNotFoundException("請重新解壓完整整合包，找不到說明檔。\r\n" + guidePath);
                using (Process.Start(new ProcessStartInfo(guidePath) { UseShellExecute = true })) { }
            });
            Controls.Add(layout);
        }

        private void AddAction(Control parent, string caption, Action action)
        {
            var button = new Button {
                Text = caption, AutoSize = true, Cursor = Cursors.Hand,
                Padding = new Padding(10, 3, 10, 3), Margin = new Padding(3, 3, 3, 7)
            };
            button.Click += delegate {
                try { action(); }
                catch (Exception error) {
                    MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            parent.Controls.Add(button);
        }

        private void ChooseGame(int edition)
        {
            if (!File.Exists(scriptPath))
                throw new FileNotFoundException("請重新解壓完整整合包，找不到安裝程式。\r\n" + scriptPath);
            string title = edition == 1 ? "《異塵餘生 1》" : "《異塵餘生 2》";
            string executable = edition == 1 ? "FALLOUTW.EXE" : "fallout2.exe";
            string target;
            using (var picker = new FolderBrowserDialog {
                Description = "選擇 " + title + " 的 Steam 原版遊戲資料夾，裡面應有 " + executable,
                ShowNewFolderButton = false
            }) {
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;
                target = picker.SelectedPath;
            }
            if (!File.Exists(Path.Combine(target, executable)))
                throw new InvalidDataException("找不到 " + executable + "。請從 Steam 的「管理 → 瀏覽本機檔案」確認遊戲根目錄。");

            string build = edition == 1 ? "300289" : "303136";
            string ceFolder = edition == 1 ? "Fallout_ZH_Hant" : "Fallout2_ZH_Hant";
            string summary = "安裝 " + title + " 繁中補丁，適用 Steam Build " + build + "。\r\n\r\n"
                + "原版遊戲目錄\r\n" + target + "\r\n\r\n繁中遊戲目錄\r\n" + Path.Combine(target, ceFolder)
                + "\r\n\r\n請先備份存檔、設定與自訂模組，並結束所有 Steam 遊戲。"
                + "安裝器會寫入補丁並設定此遊戲的 Steam 啟動選項，必要時會關閉並重開 Steam。\r\n\r\n開始安裝？";
            if (MessageBox.Show(this, summary, "確認安裝" + title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            ShowInstaller(edition, target, title);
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
            const string command = "[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false); "
                + "$ErrorActionPreference = 'Stop'; try { & $env:FALLOUT_INSTALL_SCRIPT "
                + "-Edition $env:FALLOUT_INSTALL_EDITION -GameDir $env:FALLOUT_INSTALL_TARGET; exit $LASTEXITCODE } "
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
