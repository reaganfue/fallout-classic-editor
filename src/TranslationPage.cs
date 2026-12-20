using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    internal sealed class TranslationPage : TabPage
    {
        private readonly TranslationInstaller installer;
        private readonly Label scope = new Label { AutoSize = true };
        private readonly Label status = new Label { AutoSize = true };
        private readonly TextBox directory = new TextBox { ReadOnly = true, AccessibleName = "遊戲資料夾" };
        private readonly Button install;
        private readonly Button galaxy;
        private string platform = "Steam";
        private int edition = 1;
        private string folderPath;
        private string folderNotice;
        internal bool ActionInProgress { get; private set; }
        private bool busy;

        internal event Action<string, int, string> Installed;

        internal static TranslationPage AddTo(TabControl tabs)
        {
            var exeFolder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            if (exeFolder.Parent == null || !String.Equals(exeFolder.Name, "dist", StringComparison.OrdinalIgnoreCase))
                return null;
            string root = exeFolder.Parent.FullName;
            string script = Path.Combine(root, "scripts", "Install-Translation.ps1");
            if (!File.Exists(script))
                return null;

            var page = new TranslationPage(script, Path.Combine(root, "docs", "整合使用說明.txt"));
            tabs.TabPages.Add(page);
            return page;
        }

        private TranslationPage(string script, string guide) : base("繁中安裝與說明")
        {
            installer = new TranslationInstaller(script);
            var layout = new FlowLayoutPanel {
                Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(20)
            };
            scope.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
            scope.Margin = new Padding(0, 0, 0, 12);
            status.Margin = new Padding(0, 0, 0, 5);
            directory.Margin = new Padding(0, 0, 0, 12);
            directory.Width = 590;
            layout.SizeChanged += delegate { directory.Width = Math.Min(720, Math.Max(188, layout.ClientSize.Width - 60)); };
            layout.Controls.AddRange(new Control[] { scope, status, directory });
            install = AddAction(layout, "安裝繁中…", () => RunAction(false));
            galaxy = AddAction(layout, "準備 Galaxy 啟動檔…", () => RunAction(true));
            var guideLink = new LinkLabel { Text = "整合使用說明", AutoSize = true, Margin = new Padding(1, 12, 0, 0) };
            guideLink.LinkClicked += delegate {
                try {
                    if (!File.Exists(guide))
                        throw new FileNotFoundException("找不到整合使用說明。", guide);
                    using (Process.Start(new ProcessStartInfo(guide) { UseShellExecute = true })) { }
                }
                catch (Exception error) { ShowError(error); }
            };
            layout.Controls.Add(guideLink);
            Controls.Add(layout);
            SetContext(platform, edition, null);
        }

        internal void SetContext(string selectedPlatform, int selectedEdition, string gameDirectory, string notice = null)
        {
            if (selectedPlatform != platform || selectedEdition != edition)
            {
                platform = selectedPlatform;
                edition = selectedEdition;
            }
            folderPath = gameDirectory;
            folderNotice = notice;
            RefreshContext();
        }

        private void RefreshContext()
        {
            scope.Text = GameTitle(edition) + "　·　" + platform;
            status.Text = busy ? "正在確認所選平台的遊戲位置…" :
                folderNotice ?? (String.IsNullOrEmpty(folderPath) ? "尚未偵測到繁中資料夾" : "繁中 CE 資料夾");
            directory.Text = folderPath ?? String.Empty;
            directory.Visible = !String.IsNullOrEmpty(folderPath);
            galaxy.Visible = platform == "GOG";
            galaxy.Enabled = install.Enabled = !busy;
        }

        private Button AddAction(Control parent, string caption, Func<Task> action)
        {
            var button = new Button {
                Text = caption, AutoSize = true, Cursor = Cursors.Hand,
                Padding = new Padding(12, 3, 12, 3), Margin = new Padding(0, 4, 0, 5)
            };
            button.Click += async delegate {
                if (ActionInProgress)
                    return;
                ActionInProgress = true;
                try { await action(); }
                catch (Exception error) { if (!IsDisposed) ShowError(error); }
                finally { ActionInProgress = false; }
            };
            parent.Controls.Add(button);
            return button;
        }

        private async Task RunAction(bool prepare)
        {
            if (busy || (prepare && platform != "GOG"))
                return;
            string store = platform;
            int game = edition;
            string rootAtStart = folderPath;
            string title = GameTitle(game);
            InstallLocation[] locations;
            busy = true;
            RefreshContext();
            try { locations = await installer.Discover(game, store); }
            finally {
                busy = false;
                if (!IsDisposed) RefreshContext();
            }
            if (IsDisposed || platform != store || edition != game
                || !String.Equals(folderPath, rootAtStart, StringComparison.OrdinalIgnoreCase))
                return;
            if (locations.Length == 0)
            {
                MessageBox.Show(FindForm(), "找不到 " + store + " 的" + title + "原版目錄。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            InstallLocation target = locations.Length == 1 ? locations[0] : ChooseLocation(locations, store);
            if (target == null)
                return;
            string command = prepare ? "PrepareGalaxy" : "Install";
            string prompt = prepare ? "驗證現有繁中並準備 Galaxy 啟動檔" : "安裝或更新繁中補丁";
            string extra = store == "Steam" ? "\r\n\r\n安裝會設定 Steam 的啟動選項，必要時會重開 Steam。" : "";
            if (MessageBox.Show(FindForm(), prompt + "\r\n\r\n" + store + "　" + title + "\r\n" + target.Path
                + "\r\n\r\n請先關閉遊戲。" + extra, "確認操作", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            if (ShowInstaller(game, store, target.Path, command) && !prepare)
            {
                var handler = Installed;
                if (handler != null)
                    handler(store, game, target.Path);
            }
        }

        private InstallLocation ChooseLocation(InstallLocation[] locations, string store)
        {
            using (var chooser = new Form { Text = "選擇 " + store + " 遊戲目錄", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(640, 235), MinimizeBox = false, ShowInTaskbar = false })
            {
                var choices = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, AccessibleName = "原版遊戲目錄" };
                choices.Items.AddRange(locations);
                var accept = new Button { Text = "繼續", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
                choices.SelectedIndexChanged += delegate { accept.Enabled = choices.SelectedIndex >= 0; };
                var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                controls.Controls.Add(cancel);
                controls.Controls.Add(accept);
                chooser.Controls.Add(choices);
                chooser.Controls.Add(controls);
                chooser.AcceptButton = accept;
                chooser.CancelButton = cancel;
                return chooser.ShowDialog(this) == DialogResult.OK ? choices.SelectedItem as InstallLocation : null;
            }
        }

        private bool ShowInstaller(int game, string store, string target, string action)
        {
            bool completed = false;
            using (var window = new Form { Text = GameTitle(game) + "　·　" + store,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(710, 420),
                MinimumSize = new Size(520, 300), Font = Font, ShowInTaskbar = false, MinimizeBox = false })
            {
                var log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = SystemColors.Window,
                    AccessibleName = "操作紀錄", Text = target + Environment.NewLine };
                var close = new Button { Text = "關閉", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                buttons.Controls.Add(close);
                window.Controls.Add(log);
                window.Controls.Add(buttons);
                window.CancelButton = close;
                window.FormClosing += delegate(object sender, FormClosingEventArgs args) {
                    if (args.CloseReason == CloseReason.UserClosing && !close.Enabled)
                        args.Cancel = true;
                };
                window.Shown += async delegate {
                    try {
                        using (Process process = installer.Start(game, store, action, target)) {
                            await Task.WhenAll(AppendLines(process.StandardOutput, log),
                                AppendLines(process.StandardError, log), Task.Run((Action)process.WaitForExit));
                            if (process.ExitCode == 0) {
                                if (store == "GOG") {
                                    string launcher = Path.Combine(target, game == 1 ? "Launch_Fallout_ZH_Hant.exe" : "Launch_Fallout2_ZH_Hant.exe");
                                    if (!File.Exists(launcher))
                                        throw new FileNotFoundException("找不到 Galaxy 專用啟動檔：" + launcher);
                                    log.AppendText("\r\n操作完成。Galaxy 首次使用時請將下列檔案設為自訂預設執行檔。\r\n"
                                        + launcher + "\r\n管理安裝 → 設定 → 功能 → 自訂執行檔／引數。");
                                } else {
                                    log.AppendText("\r\n安裝完成，請從 Steam 遊戲庫啟動。");
                                }
                                completed = true;
                            } else {
                                log.AppendText("\r\n操作未完成。結束代碼 " + process.ExitCode);
                            }
                        }
                    }
                    catch (Exception error) { log.AppendText("\r\n操作未完成。" + error.Message); }
                    finally { close.Enabled = true; close.Focus(); }
                };
                window.ShowDialog(this);
            }
            return completed;
        }

        private static async Task AppendLines(StreamReader reader, TextBox log)
        {
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
                log.AppendText(line + Environment.NewLine);
        }

        private static string GameTitle(int game) { return game == 1 ? "異塵餘生 1" : "異塵餘生 2"; }

        private void ShowError(Exception error)
        {
            MessageBox.Show(FindForm(), error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
