using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    public sealed class MainForm : Form
    {
        private sealed class Choice
        {
            public readonly int Value;
            public readonly string Caption;

            public Choice(int value, string caption)
            {
                Value = value;
                Caption = caption;
            }

            public override string ToString()
            {
                return Caption;
            }
        }

        private sealed class ProjectRow
        {
            public readonly WorkshopItem Item;

            public ProjectRow(WorkshopItem item)
            {
                Item = item;
            }

            public override string ToString()
            {
                return String.Format("{0}  {1}  {2}", Item.Pid, CategoryName(Item.Kind), Item.Name);
            }
        }

        private sealed class FieldBinding
        {
            public PrototypeField Field;
            public Control Control;
        }

        private static readonly Color Ink = Color.FromArgb(25, 37, 45);
        private static readonly Color Muted = Color.FromArgb(67, 85, 94);
        private static readonly Color Background = Color.FromArgb(242, 246, 246);
        private static readonly Color Accent = Color.FromArgb(13, 112, 106);

        private readonly string editorRoot;
        private readonly string[,] gameRoots = new string[2, 2];
        private readonly Dictionary<int, string> projectPaths = new Dictionary<int, string>();
        private readonly List<FieldBinding> fieldBindings = new List<FieldBinding>();
        private readonly ComboBox editions = new ComboBox();
        private readonly ComboBox platforms = new ComboBox();
        private readonly Label projectLocation = new Label();
        private readonly ToolTip projectLocationTip = new ToolTip();
        private readonly TextBox gamePath = new TextBox();
        private readonly TabControl sections = new TabControl();
        private readonly TabPage savePage = new TabPage("存檔");
        private readonly TabPage workshopPage = new TabPage("物品設計");
        private readonly SaveEditorView saveView = new SaveEditorView();
        private readonly ComboBox categories = new ComboBox();
        private readonly ComboBox templates = new ComboBox();
        private readonly ListBox items = new ListBox();
        private readonly Label heading = new Label();
        private readonly Label apHint = new Label();
        private readonly Label status = new Label();
        private readonly TextBox itemName = new TextBox();
        private readonly TextBox description = new TextBox();
        private readonly TableLayoutPanel fields = new TableLayoutPanel();
        private readonly TableLayoutPanel detail = new TableLayoutPanel();
        private readonly Panel editorPanel = new Panel();
        private readonly Button createButton;
        private readonly Button importButton;
        private readonly Button saveButton;
        private readonly Button applyButton;
        private readonly Button addToSaveButton;
        private readonly Button deleteProjectItemButton;

        private TranslationPage translationPage;
        private int gameNumber;
        private int platformIndex;
        private string Platform { get { return platformIndex == 0 ? "Steam" : "GOG"; } }
        private string ProjectPath { get { return projectPaths[gameNumber]; } }
        private string BackupRoot
        {
            get
            {
                string root = Path.Combine(Path.GetDirectoryName(ProjectPath), "備份");
                return platformIndex == 1 ? Path.Combine(root, "GOG") : root;
            }
        }
        private string SaveBackupRoot
        {
            get { return Path.Combine(BackupRoot, "存檔", GameTitle(gameNumber)); }
        }
        private WorkshopProject project;
        private GameCatalog catalog;
        private List<string> originalRoots;
        private string folderNotice;
        private WorkshopItem draft;
        private bool dirty;
        private bool refreshing;
        private bool updatingEdition;
        private bool fittingWorkshop;

        public MainForm(string gameRoot, string editorRoot, string projectPath,
            string fallout2Root, string fallout2ProjectPath, int initialGame)
        {
            this.editorRoot = editorRoot;
            int firstPlatform = RememberArgument(1, gameRoot);
            int secondPlatform = RememberArgument(2, fallout2Root);
            gameNumber = initialGame;
            platformIndex = initialGame == 1 ? firstPlatform : secondPlatform;
            projectPaths.Add(1, Path.GetFullPath(projectPath));
            projectPaths.Add(2, Path.GetFullPath(fallout2ProjectPath));
            if (String.Equals(projectPaths[1], projectPaths[2], StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("初代與二代必須使用不同的物品專案檔。");
            Text = "Fallout 存檔與物品編輯器";
            Font = new Font("Microsoft JhengHei UI", 10);
            ForeColor = Ink;
            BackColor = Background;
            ClientSize = new Size(1050, 680);
            MinimumSize = new Size(790, 560);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;

            createButton = CreateButton("新建物品", true);
            importButton = CreateButton("匯入已安裝", false);
            importButton.AccessibleDescription = "將已安裝的自訂物品載入物品設計。";
            saveButton = CreateButton("儲存物品", false);
            applyButton = CreateButton("套用到遊戲", false);
            addToSaveButton = CreateButton("加入存檔…", true);
            deleteProjectItemButton = CreateButton("刪除物品…", false);
            BuildLayout();
            WireEvents();

            UpdateEditionDisplay();
            try
            {
                OpenEdition(initialGame, platformIndex, false);
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message, true);
            }

            UpdateControls();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                projectLocationTip.Dispose();
            base.Dispose(disposing);
        }

        private int RememberArgument(int edition, string ceRoot)
        {
            int index = GameInstall.IdentifyPlatform(edition, ceRoot) == "GOG" ? 1 : 0;
            gameRoots[index, edition - 1] = ceRoot;
            return index;
        }

        private static string GameTitle(int edition)
        {
            return edition == 2 ? "Fallout 2" : "Fallout";
        }

        private static string CategoryName(int kind)
        {
            switch (kind)
            {
                case 0: return "防具";
                case 3: return "武器";
                case 4: return "彈藥";
                default: return "物品";
            }
        }

        private static Button CreateButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 32,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(4, 0, 4, 0),
                Cursor = Cursors.Hand
            };
            if (primary)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.BackColor = Accent;
                button.ForeColor = Color.White;
                button.UseVisualStyleBackColor = false;
            }
            return button;
        }

        private static Label CreateLabel(string text, bool strong)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = strong ? new Font("Microsoft JhengHei UI", 10, FontStyle.Bold) : null,
                ForeColor = strong ? Ink : Muted,
                Margin = new Padding(0, 5, 10, 5)
            };
        }

        private static FlowLayoutPanel CreateActions()
        {
            return new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = new Padding(0, 2, 0, 2)
            };
        }

        private void BuildLayout()
        {
            var shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(18, 12, 18, 12)
            };
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(shell);

            var title = new Label
            {
                Text = "Fallout 存檔與物品編輯器",
                AutoSize = true,
                Font = new Font("Microsoft JhengHei UI", 18, FontStyle.Bold),
                ForeColor = Ink,
                Margin = new Padding(0, 0, 0, 13)
            };
            shell.Controls.Add(title, 0, 0);

            var editionBar = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 1,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 2)
            };
            editionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ConfigureCombo(editions);
            editions.AccessibleName = "遊戲版本";
            editions.Dock = DockStyle.None;
            editions.Anchor = AnchorStyles.Left;
            editions.Width = 136;
            editions.Items.Add(new Choice(1, GameTitle(1)));
            editions.Items.Add(new Choice(2, GameTitle(2)));
            projectLocation.AutoEllipsis = true;
            projectLocation.Dock = DockStyle.Fill;
            projectLocation.ForeColor = Muted;
            projectLocation.TextAlign = ContentAlignment.MiddleLeft;
            projectLocation.Margin = new Padding(8, 3, 0, 3);
            ConfigureCombo(platforms);
            platforms.AccessibleName = "遊戲平台";
            platforms.Dock = DockStyle.None;
            platforms.Anchor = AnchorStyles.Left;
            platforms.Width = 112;
            platforms.Items.AddRange(new object[] { "Steam", "GOG" });
            editionBar.Controls.Add(CreateLabel("遊戲平台", true), 0, 0);
            editionBar.Controls.Add(platforms, 1, 0);
            editionBar.Controls.Add(CreateLabel("遊戲版本", true), 2, 0);
            editionBar.Controls.Add(editions, 3, 0);
            shell.Controls.Add(editionBar, 0, 1);

            var location = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 1,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 9)
            };
            location.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            location.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            location.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            location.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gamePath.ReadOnly = true;
            gamePath.AccessibleName = "遊戲資料夾";
            gamePath.Dock = DockStyle.Fill;
            gamePath.BackColor = Color.White;
            gamePath.Margin = new Padding(0, 4, 6, 4);
            var browse = CreateButton("瀏覽", false);
            browse.Click += delegate { BrowseGame(); };
            location.Controls.Add(CreateLabel("遊戲資料夾", true), 0, 0);
            location.Controls.Add(gamePath, 1, 0);
            location.Controls.Add(browse, 2, 0);
            var detect = CreateButton("重新偵測", false);
            detect.Click += delegate { ChangeSelection(gameNumber, platformIndex, true); };
            location.Controls.Add(detect, 3, 0);
            shell.Controls.Add(location, 0, 2);

            sections.Dock = DockStyle.Fill;
            sections.AccessibleName = "編輯功能";
            sections.TabPages.Add(savePage);
            sections.TabPages.Add(workshopPage);
            translationPage = TranslationPage.AddTo(sections);
            if (translationPage != null)
                translationPage.Installed += OnTranslationInstalled;
            shell.Controls.Add(sections, 0, 3);

            saveView.Dock = DockStyle.Fill;
            savePage.Controls.Add(saveView);

            var workshop = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(10, 8, 10, 8)
            };
            workshop.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            workshop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            workshop.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            workshop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            workshopPage.Controls.Add(workshop);
            workshop.Controls.Add(projectLocation, 0, 0);

            var templateBar = new TableLayoutPanel
            {
                ColumnCount = 6,
                RowCount = 1,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 9)
            };
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            templateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ConfigureCombo(categories);
            ConfigureCombo(templates);
            categories.Items.Add(new Choice(3, "武器"));
            categories.Items.Add(new Choice(0, "防具"));
            categories.Items.Add(new Choice(4, "彈藥"));
            categories.SelectedIndex = 0;
            templates.DropDownWidth = 340;
            templates.MaxDropDownItems = 14;
            templateBar.Controls.Add(CreateLabel("類別", true), 0, 0);
            templateBar.Controls.Add(categories, 1, 0);
            templateBar.Controls.Add(CreateLabel("物品模板", true), 2, 0);
            templateBar.Controls.Add(templates, 3, 0);
            templateBar.Controls.Add(createButton, 4, 0);
            templateBar.Controls.Add(importButton, 5, 0);
            workshop.Controls.Add(templateBar, 0, 1);

            var work = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29));
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 71));

            var left = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 2,
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(12),
                Margin = new Padding(0, 0, 8, 0)
            };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            items.Dock = DockStyle.Fill;
            items.BorderStyle = BorderStyle.None;
            items.IntegralHeight = false;
            items.HorizontalScrollbar = true;
            items.Margin = new Padding(0, 5, 0, 0);
            left.Controls.Add(CreateLabel("專案物品", true), 0, 0);
            left.Controls.Add(deleteProjectItemButton, 1, 0);
            left.Controls.Add(items, 0, 1);
            left.SetColumnSpan(items, 2);
            work.Controls.Add(left, 0, 0);

            editorPanel.Dock = DockStyle.Fill;
            editorPanel.BackColor = Color.White;
            editorPanel.AutoScroll = true;
            editorPanel.Margin = Padding.Empty;
            editorPanel.Padding = new Padding(14, 10, 14, 12);
            detail.ColumnCount = 1;
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detail.RowCount = 4;
            detail.Dock = DockStyle.Top;
            detail.AutoSize = true;
            detail.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            detail.Padding = Padding.Empty;
            editorPanel.Controls.Add(detail);
            editorPanel.ClientSizeChanged += delegate { FitWorkshopFields(); };

            heading.AutoSize = true;
            heading.Font = new Font("Microsoft JhengHei UI", 13, FontStyle.Bold);
            heading.ForeColor = Ink;
            heading.Margin = new Padding(0, 1, 0, 8);
            detail.Controls.Add(heading, 0, 0);

            var textFields = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 2,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = Padding.Empty
            };
            textFields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 61));
            textFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            textFields.Controls.Add(CreateLabel("名稱", true), 0, 0);
            textFields.Controls.Add(CreateLabel("說明", true), 0, 1);
            itemName.AccessibleName = "名稱";
            itemName.Dock = DockStyle.Fill;
            description.AccessibleName = "說明";
            description.Dock = DockStyle.Fill;
            textFields.Controls.Add(itemName, 1, 0);
            textFields.Controls.Add(description, 1, 1);
            detail.Controls.Add(textFields, 0, 1);

            fields.ColumnCount = 4;
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 21));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 21));
            fields.Dock = DockStyle.Fill;
            fields.AutoSize = true;
            fields.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fields.Margin = new Padding(0, 10, 0, 4);
            detail.Controls.Add(fields, 0, 2);

            apHint.Dock = DockStyle.Fill;
            apHint.AutoSize = true;
            apHint.ForeColor = Muted;
            apHint.Margin = new Padding(0, 4, 0, 2);
            detail.Controls.Add(apHint, 0, 3);
            work.Controls.Add(editorPanel, 1, 0);
            workshop.Controls.Add(work, 0, 2);

            var bottom = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 9, 0, 0)
            };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.AutoEllipsis = true;
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.MinimumSize = new Size(100, 32);
            bottom.Controls.Add(status, 0, 0);
            var actions = CreateActions();
            actions.Controls.Add(saveButton);
            actions.Controls.Add(applyButton);
            actions.Controls.Add(addToSaveButton);
            bottom.Controls.Add(actions, 1, 0);
            workshop.Controls.Add(bottom, 0, 3);
            FitWorkshopFields();
        }

        private void FitWorkshopFields()
        {
            if (fittingWorkshop)
                return;

            // Reserve the vertical scrollbar before the content grows so both numeric columns stay visible.
            int width = editorPanel.ClientSize.Width - editorPanel.Padding.Horizontal
                - SystemInformation.VerticalScrollBarWidth;
            if (width <= 0)
                return;

            fittingWorkshop = true;
            try
            {
                var limit = new Size(width, 0);
                if (detail.MaximumSize != limit)
                    detail.MaximumSize = limit;
                if (fields.MaximumSize != limit)
                    fields.MaximumSize = limit;
                foreach (Label label in fields.Controls.OfType<Label>())
                {
                    var captionLimit = new Size(Math.Max(1, (width * 29 / 100) - label.Margin.Horizontal), 0);
                    if (label.MaximumSize != captionLimit)
                        label.MaximumSize = captionLimit;
                }
            }
            finally
            {
                fittingWorkshop = false;
            }
        }

        private static void ConfigureCombo(ComboBox control)
        {
            control.DropDownStyle = ComboBoxStyle.DropDownList;
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(0, 4, 6, 4);
        }

        private void WireEvents()
        {
            editions.SelectedIndexChanged += delegate { SwitchEdition(); };
            platforms.SelectedIndexChanged += delegate { SwitchEdition(); };
            categories.SelectedIndexChanged += delegate { RefreshTemplates(); };
            templates.SelectedIndexChanged += delegate { UpdateControls(); };
            HoverHelp.Bind(templates, option => HoverHelp.Item((ItemTemplate)option));
            items.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                int index = items.IndexFromPoint(e.Location);
                WorkshopItem item = index < 0 ? null : ((ProjectRow)items.Items[index]).Item;
                string text = item == null ? "" : HoverHelp.Item(item.Name, item.Description, item.Kind, item.Data);
                if (projectLocationTip.GetToolTip(items) != text) projectLocationTip.SetToolTip(items, text);
            };
            items.MouseLeave += delegate { projectLocationTip.SetToolTip(items, null); };
            items.SelectedIndexChanged += delegate { SelectProject(); };
            itemName.TextChanged += delegate { MarkDirty(); };
            description.TextChanged += delegate { MarkDirty(); };
            createButton.Click += delegate { NewItem(false); };
            importButton.Click += delegate { NewItem(true); };
            saveButton.Click += delegate { TrySave(); };
            applyButton.Click += delegate { ApplyProject(); };
            addToSaveButton.Click += delegate { AddDraftToSave(); };
            deleteProjectItemButton.Click += delegate { DeleteProjectItem(); };
            sections.Deselecting += delegate(object sender, TabControlCancelEventArgs args)
            {
                if (args.TabPage == savePage && !saveView.CommitPendingEdits())
                    args.Cancel = true;
            };
            Activated += delegate { CheckExternalTranslation(); };
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                if (!CanLeaveDraft() || !saveView.CanLeaveDocument())
                    args.Cancel = true;
            };
        }

        private void SetStatus(string message, bool error)
        {
            status.Text = message;
            status.ForeColor = error ? Color.Firebrick : Muted;
            status.AccessibleDescription = message;
        }

        private void ShowError(Exception error)
        {
            SetStatus(error.Message, true);
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void UpdateEditionDisplay()
        {
            updatingEdition = true;
            try
            {
                editions.SelectedIndex = gameNumber - 1;
                platforms.SelectedIndex = platformIndex;
                Text = "Fallout 存檔與物品編輯器 — " + GameTitle(gameNumber) + "（" + Platform + "）";
                gamePath.Text = originalRoots == null
                    ? gameRoots[platformIndex, gameNumber - 1] ?? String.Empty
                    : String.Join("  |  ", originalRoots);
                if (translationPage != null)
                    translationPage.SetContext(Platform, gameNumber, gamePath.Text, folderNotice);
                projectLocation.Text = "專案檔 " + Path.GetFileName(ProjectPath);
                projectLocation.AccessibleDescription = ProjectPath;
                projectLocationTip.SetToolTip(projectLocation, ProjectPath);
            }
            finally
            {
                updatingEdition = false;
            }
        }

        private void SwitchEdition()
        {
            var target = editions.SelectedItem as Choice;
            int platform = platforms.SelectedIndex;
            if (updatingEdition || target == null || platform < 0 ||
                (target.Value == gameNumber && platform == platformIndex))
                return;
            ChangeSelection(target.Value, platform, false);
        }

        private void ChangeSelection(int edition, int platform, bool redetect)
        {
            if (!CanLeaveDraft() || !saveView.CanLeaveDocument())
            {
                UpdateEditionDisplay();
                return;
            }
            try
            {
                OpenEdition(edition, platform, redetect);
            }
            catch (Exception ex)
            {
                UpdateEditionDisplay();
                ShowError(ex);
            }
        }

        private void OpenEdition(int edition, int platform, bool redetect)
        {
            WorkshopProject nextProject = null;
            string projectError = null;
            try
            {
                nextProject = ProjectStore.Load(projectPaths[edition], edition);
            }
            catch (Exception ex)
            {
                projectError = ex.Message;
            }

            GameCatalog nextCatalog = null;
            string catalogMessage = null;
            string nextRoot = gameRoots[platform, edition - 1];
            List<string> originals = null;
            string hint = null;
            string targetPlatform = platform == 0 ? "Steam" : "GOG";
            if (redetect || !Directory.Exists(nextRoot))
            {
                List<string> roots = GameInstall.FindTranslatedRoots(targetPlatform, edition, out originals);
                if (roots.Count > 0 && !roots.Contains(nextRoot, StringComparer.OrdinalIgnoreCase))
                {
                    nextRoot = null;
                    bool multiple;
                    nextCatalog = LoadDetectedCatalog(roots, edition, targetPlatform, out catalogMessage, out multiple);
                    if (multiple || nextCatalog != null)
                        originals = null;
                }
                else if (!Directory.Exists(nextRoot))
                    nextRoot = null;
            }
            if (Directory.Exists(nextRoot))
            {
                try
                {
                    nextCatalog = LoadMatchingCatalog(nextRoot, edition);
                }
                catch (Exception ex)
                {
                    catalogMessage = ex.Message;
                }
            }

            // Original paths are for display only. Never bind saves or item edits to them.
            if (nextRoot != null || originals == null || originals.Count == 0)
                originals = null;
            else if (catalogMessage == null)
            {
                string found = originals.Count == 1 ? "已找到原版遊戲" : "找到多份原版遊戲";
                hint = originals.Any(path => Directory.Exists(Path.Combine(path, GameInstall.CeFolder(edition))))
                    ? found + "，但繁中 CE 資料夾不完整。請在「繁中安裝與說明」重新安裝。"
                    : found + "，尚未安裝繁中。可在「繁中安裝與說明」安裝。";
            }

            string reopeningSlot = catalog != null && nextCatalog != null && edition == gameNumber &&
                platform == platformIndex && String.Equals(catalog.GameRoot, nextCatalog.GameRoot,
                    StringComparison.OrdinalIgnoreCase) ? saveView.CurrentSlotId : null;
            gameNumber = edition;
            platformIndex = platform;
            project = nextProject;
            catalog = nextCatalog;
            originalRoots = originals;
            folderNotice = catalogMessage ?? hint;
            gameRoots[platform, edition - 1] = catalog == null ? nextRoot : catalog.GameRoot;
            UpdateEditionDisplay();
            RefreshProjects(0);
            LoadDraft(null, false);
            RefreshTemplates();
            saveView.UseCatalog(catalog, SaveBackupRoot, catalogMessage, reopeningSlot, hint);
            if (projectError != null)
                SetStatus(projectError, true);
            else if (catalog != null)
                ShowLoadedCatalog();
            else if (folderNotice != null)
                SetStatus(folderNotice, catalogMessage != null);
            else
                SetStatus("找不到 " + Platform + " 的 " + GameTitle(gameNumber) +
                    " 繁中資料夾。可按「瀏覽」或到「繁中安裝與說明」安裝。", false);
        }

        private static GameCatalog LoadDetectedCatalog(List<string> roots, int edition, string platform,
            out string message, out bool multiple)
        {
            // A CE folder can pass the file checks even when its archives cannot be read.
            GameCatalog selected = null;
            multiple = false;
            message = null;
            foreach (string root in roots)
            {
                GameCatalog loaded;
                try
                {
                    loaded = LoadMatchingCatalog(root, edition);
                }
                catch (Exception ex)
                {
                    message = "無法載入繁中 CE。" + ex.Message;
                    continue;
                }
                if (selected != null)
                {
                    multiple = true;
                    message = "找到多份 " + platform + " 繁中安裝。請按「瀏覽」選擇資料夾。";
                    return null;
                }
                selected = loaded;
            }
            if (selected != null)
                message = null;
            return selected;
        }

        private void CheckExternalTranslation()
        {
            if (originalRoots == null || dirty || saveView.HasUnsavedEdits ||
                (translationPage != null && translationPage.ActionInProgress))
                return;

            // Only consider installations under the originals already shown in this window.
            var roots = new List<string>();
            foreach (string original in originalRoots)
            {
                if (File.Exists(Path.Combine(original, ".fallout-" + gameNumber + "-zh-hant.lock")))
                    return;
                string path = Path.Combine(original, GameInstall.CeFolder(gameNumber));
                if (GameInstall.FromRoot(gameNumber, path) != null)
                    roots.Add(path);
            }
            if (roots.Count == 0)
                return;

            bool multiple;
            string message;
            GameCatalog loaded = LoadDetectedCatalog(roots, gameNumber, Platform, out message, out multiple);
            if (loaded != null)
            {
                try
                {
                    BindGameFolder(loaded);
                    return;
                }
                catch (Exception ex)
                {
                    message = ex.Message;
                }
            }
            if (multiple)
                originalRoots = null;
            folderNotice = message;
            UpdateEditionDisplay();
            saveView.UseCatalog(catalog, SaveBackupRoot, message);
            SetStatus(message, true);
        }

        private void OnTranslationInstalled(string platform, int edition, string gameRoot)
        {
            if (platform != Platform || edition != gameNumber || !CanLeaveDraft() || !saveView.CanLeaveDocument())
                return;

            string ceRoot = Path.Combine(gameRoot, GameInstall.CeFolder(edition));
            try
            {
                BindGameFolder(LoadMatchingCatalog(ceRoot, edition));
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void BrowseGame()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "選擇 " + Platform + " 的 " + GameTitle(gameNumber) + " 繁中 CE 資料夾";
                dialog.ShowNewFolderButton = false;
                if (Directory.Exists(gamePath.Text))
                    dialog.SelectedPath = gamePath.Text;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    var loaded = LoadMatchingCatalog(dialog.SelectedPath, gameNumber);
                    if (CanLeaveDraft() && saveView.CanLeaveDocument())
                        BindGameFolder(loaded);
                }
                catch (Exception ex)
                {
                    ShowError(ex);
                }
            }
        }

        private void BindGameFolder(GameCatalog loaded)
        {
            string knownPlatform = GameInstall.IdentifyPlatform(gameNumber, loaded.GameRoot);
            if ((knownPlatform != null && knownPlatform != Platform) ||
                String.Equals(gameRoots[1 - platformIndex, gameNumber - 1], loaded.GameRoot,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("這份遊戲資料夾已屬於另一個平台，請先切換平台。");

            string reopeningSlot = catalog != null &&
                String.Equals(catalog.GameRoot, loaded.GameRoot, StringComparison.OrdinalIgnoreCase)
                ? saveView.CurrentSlotId : null;
            if (project == null)
                project = ProjectStore.Load(ProjectPath, gameNumber);
            catalog = loaded;
            originalRoots = null;
            folderNotice = null;
            gameRoots[platformIndex, gameNumber - 1] = loaded.GameRoot;
            UpdateEditionDisplay();
            RefreshProjects(0);
            LoadDraft(null, false);
            RefreshTemplates();
            saveView.UseCatalog(catalog, SaveBackupRoot, null, reopeningSlot);
            ShowLoadedCatalog();
        }

        private static GameCatalog LoadMatchingCatalog(string directory, int edition)
        {
            GameCatalog loaded = GameCatalog.Load(directory);
            if (loaded.GameNumber != edition)
                throw new InvalidOperationException("這個資料夾屬於 " + GameTitle(loaded.GameNumber) +
                    "。請先從「遊戲版本」切換，再選擇該資料夾。");
            return loaded;
        }

        private void ShowLoadedCatalog()
        {
            SetStatus(String.Format("已載入 {0} 的繁中資料，以及 {1} 個可用模板。", Platform, catalog.Items.Count), false);
        }

        private void RefreshTemplates()
        {
            var category = categories.SelectedItem as Choice;
            templates.BeginUpdate();
            try
            {
                templates.Items.Clear();
                if (catalog == null || category == null)
                    return;
                foreach (var template in catalog.Items.Where(t => t.Kind == category.Value))
                    templates.Items.Add(template);
                if (templates.Items.Count != 0)
                    templates.SelectedIndex = 0;
            }
            finally
            {
                templates.EndUpdate();
                UpdateControls();
            }
        }

        private void RefreshProjects(int selectPid)
        {
            refreshing = true;
            items.BeginUpdate();
            try
            {
                projectLocationTip.SetToolTip(items, null);
                items.Items.Clear();
                if (project == null)
                    return;
                foreach (var item in project.Items.OrderBy(x => x.Pid))
                {
                    int index = items.Items.Add(new ProjectRow(item));
                    if (item.Pid == selectPid)
                        items.SelectedIndex = index;
                }
            }
            finally
            {
                items.EndUpdate();
                refreshing = false;
            }
        }

        private void SelectProject()
        {
            if (refreshing)
                return;
            var row = items.SelectedItem as ProjectRow;
            if (row == null)
                return;
            if (draft != null && row.Item.Pid == draft.Pid)
                return;
            if (!CanLeaveDraft())
            {
                RefreshProjects(draft == null ? 0 : draft.Pid);
                return;
            }
            RefreshProjects(row.Item.Pid);
            LoadDraft(CopyItem(row.Item), false);
        }

        private bool CanLeaveDraft()
        {
            if (!dirty)
                return true;
            var answer = MessageBox.Show(this, "要儲存目前物品的修改嗎？", "尚未儲存",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button3);
            if (answer == DialogResult.Yes)
                return TrySave();
            return answer == DialogResult.No;
        }

        private static WorkshopItem CopyItem(WorkshopItem source)
        {
            return new WorkshopItem
            {
                Pid = source.Pid,
                Kind = source.Kind,
                FileName = source.FileName,
                Name = source.Name,
                Description = source.Description,
                Data = (byte[])source.Data.Clone(),
                ExpectedHash = source.ExpectedHash
            };
        }

        private void NewItem(bool import)
        {
            if (catalog == null || project == null || !CanLeaveDraft())
                return;
            var template = templates.SelectedItem as ItemTemplate;
            if (template == null)
                return;

            try
            {
                int pid;
                if (import)
                {
                    pid = template.Pid;
                    if (pid <= catalog.StockCount)
                        throw new InvalidOperationException("請選擇已安裝的自訂物品。");
                    var existing = project.Items.FirstOrDefault(i => i.Pid == pid);
                    if (existing != null)
                    {
                        RefreshProjects(pid);
                        LoadDraft(CopyItem(existing), false);
                        return;
                    }
                }
                else
                {
                    int last = project.Items.Count == 0 ? 0 : project.Items.Max(i => i.Pid);
                    pid = checked(Math.Max(catalog.ItemFiles.Count, last) + 1);
                }

                var item = new WorkshopItem
                {
                    Pid = pid,
                    Kind = template.Kind,
                    FileName = import ? catalog.ItemFiles[pid - 1] : pid.ToString("D8", CultureInfo.InvariantCulture) + ".pro",
                    Name = import ? template.Name : ("自訂" + template.Name),
                    Description = template.Description,
                    Data = import ? (byte[])template.Data.Clone() : PrototypeFields.Clone(template, pid),
                    ExpectedHash = import ? ProjectStore.BaselineHash(template) : null
                };
                RefreshProjects(0);
                LoadDraft(item, true);
                itemName.Focus();
                itemName.SelectAll();
                SetStatus(String.Format("正在編輯 PID {0}，完成後按「儲存物品」。", pid), false);
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void LoadDraft(WorkshopItem item, bool edited)
        {
            refreshing = true;
            draft = item;
            fields.SuspendLayout();
            try
            {
                foreach (Control control in fields.Controls.Cast<Control>().ToArray())
                    control.Dispose();
                fields.Controls.Clear();
                fieldBindings.Clear();
                fields.RowStyles.Clear();
                if (item == null)
                {
                    heading.Text = "選擇模板後按「新建物品」";
                    itemName.Clear();
                    description.Clear();
                    apHint.Text = String.Empty;
                    return;
                }

                heading.Text = String.Format("{0}  ·  PID {1}", CategoryName(item.Kind), item.Pid);
                itemName.Text = item.Name ?? String.Empty;
                description.Text = item.Description ?? String.Empty;
                var specs = PrototypeFields.GetFields(item.Kind, gameNumber);
                fields.RowCount = (specs.Count + 1) / 2;
                for (int i = 0; i < specs.Count; i++)
                {
                    PrototypeField spec = specs[i];
                    int oldValue = PrototypeFields.Read(item.Data, spec.Offset);
                    Control control;
                    if (spec.Choices != null && spec.Choices.Count != 0)
                    {
                        var combo = new ComboBox();
                        ConfigureCombo(combo);
                        foreach (var choice in spec.Choices.OrderBy(x => x.Key))
                            combo.Items.Add(new Choice(choice.Key, choice.Value));
                        var selected = combo.Items.Cast<Choice>().FirstOrDefault(x => x.Value == oldValue);
                        if (selected == null)
                        {
                            selected = new Choice(oldValue, "原值 " + oldValue.ToString(CultureInfo.InvariantCulture));
                            combo.Items.Add(selected);
                        }
                        combo.SelectedItem = selected;
                        combo.SelectedIndexChanged += delegate { MarkDirty(); };
                        control = combo;
                    }
                    else
                    {
                        var number = new NumericUpDown
                        {
                            Minimum = Math.Min(spec.Minimum, oldValue),
                            Maximum = Math.Max(spec.Maximum, oldValue),
                            Value = oldValue,
                            Dock = DockStyle.Fill,
                            Margin = new Padding(0, 3, 6, 3)
                        };
                        number.ValueChanged += delegate { MarkDirty(); };
                        control = number;
                    }

                    int column = (i % 2) * 2;
                    fields.Controls.Add(CreateLabel(spec.Label, false), column, i / 2);
                    fields.Controls.Add(control, column + 1, i / 2);
                    fieldBindings.Add(new FieldBinding { Field = spec, Control = control });
                }
                FitWorkshopFields();
                UpdateAimHint();
            }
            finally
            {
                fields.ResumeLayout(true);
                refreshing = false;
                dirty = edited;
                UpdateControls();
            }
        }

        private void MarkDirty()
        {
            if (!refreshing && draft != null)
            {
                dirty = true;
                UpdateAimHint();
                UpdateControls();
            }
        }

        private void UpdateAimHint()
        {
            FieldBinding ap = fieldBindings.FirstOrDefault(x => x.Field.Offset == 0x59);
            if (draft == null || draft.Kind != 3 || ap == null || !(ap.Control is NumericUpDown))
                apHint.Text = String.Empty;
            else
            {
                int normal = (int)((NumericUpDown)ap.Control).Value;
                apHint.Text = String.Format("主攻擊 AP {0}  ·  可瞄準時，基礎瞄準 AP {1}", normal, (long)normal + 1);
            }
        }

        private void UpdateControls()
        {
            var template = templates.SelectedItem as ItemTemplate;
            createButton.Enabled = catalog != null && project != null && template != null;
            importButton.Enabled = createButton.Enabled && template.Pid > catalog.StockCount;
            saveButton.Enabled = project != null && draft != null && dirty;
            applyButton.Enabled = project != null && catalog != null &&
                (project.Items.Count != 0 || draft != null);
            addToSaveButton.Enabled = project != null && catalog != null && draft != null;
            UpdateProjectRemovalButton();
            editorPanel.Enabled = draft != null;
            if (draft == null)
                heading.Text = "選擇模板後按「新建物品」";
        }

        private WorkshopItem SavedItem(int pid)
        {
            return project == null ? null : project.Items.FirstOrDefault(item => item.Pid == pid);
        }

        private static bool IsRegisteredItem(GameCatalog current, WorkshopItem item)
        {
            return current != null && item != null && item.Pid > current.StockCount &&
                item.Pid <= current.ItemFiles.Count && String.Equals(current.ItemFiles[item.Pid - 1],
                    item.FileName, StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateProjectRemovalButton()
        {
            WorkshopItem saved = draft == null ? null : SavedItem(draft.Pid);
            if (draft == null)
            {
                deleteProjectItemButton.Text = "刪除物品…";
                deleteProjectItemButton.Enabled = false;
                deleteProjectItemButton.AccessibleDescription = "請選擇一件自訂物品。";
                return;
            }
            if (saved == null && String.IsNullOrEmpty(draft.ExpectedHash))
            {
                deleteProjectItemButton.Text = "捨棄草稿…";
                deleteProjectItemButton.Enabled = true;
                deleteProjectItemButton.AccessibleDescription = "捨棄這件尚未儲存的物品草稿。";
                return;
            }

            bool installed = IsRegisteredItem(catalog, draft) || (catalog != null && draft.ExpectedHash != null &&
                draft.Pid > catalog.StockCount && draft.Pid <= catalog.ItemFiles.Count);
            deleteProjectItemButton.Text = installed ? "移除已套用…" : "刪除設計…";
            deleteProjectItemButton.Enabled = catalog != null && saved != null;
            deleteProjectItemButton.AccessibleDescription = catalog == null
                ? "先選擇遊戲資料夾以核對物品是否已套用。"
                : saved == null ? "先儲存已匯入的物品到專案。"
                : installed ? "核對存檔與地圖後，再從遊戲移除已套用的物品及專案設計。"
                : "刪除專案內尚未套用的設計。";
        }

        private void DeleteProjectItem()
        {
            if (draft == null || project == null)
                return;
            WorkshopItem target = SavedItem(draft.Pid);
            try
            {
                if (target == null && String.IsNullOrEmpty(draft.ExpectedHash))
                {
                    int pid = draft.Pid;
                    string name = String.IsNullOrWhiteSpace(itemName.Text) ? draft.Name : itemName.Text.Trim();
                    if (!ConfirmProjectRemoval("捨棄草稿", String.Format(
                        "要捨棄尚未儲存的「{0}」（PID {1}）嗎？", name, pid)))
                        return;
                    RefreshProjects(0);
                    LoadDraft(null, false);
                    SetStatus(String.Format("已捨棄「{0}」草稿。", name), false);
                    return;
                }
                if (target == null)
                    throw new InvalidOperationException("請先按「儲存物品」，再移除這件已匯入的自訂物品。");
                if (catalog == null)
                    throw new InvalidOperationException("請先選擇遊戲資料夾，以核對這件物品是否已套用。");

                GameCatalog current = ReloadCurrentCatalog();
                if (IsRegisteredItem(current, target))
                    DeletePublishedItem(current, target);
                else if (target.Pid <= current.ItemFiles.Count)
                    throw new InvalidOperationException("目前遊戲的相同 PID 屬於另一件物品。請重新選擇正確的遊戲資料夾。");
                else
                    DeleteUnpublishedItem(current, target);
            }
            catch (Exception error)
            {
                ShowError(error);
            }
            finally
            {
                UpdateControls();
            }
        }

        private bool ConfirmProjectRemoval(string title, string question)
        {
            return MessageBox.Show(this, question, title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void DeleteUnpublishedItem(GameCatalog current, WorkshopItem target)
        {
            byte[] original = File.ReadAllBytes(ProjectPath);
            WorkshopProject onDisk = ProjectStore.Load(ProjectPath, gameNumber);
            if (!File.ReadAllBytes(ProjectPath).SequenceEqual(original))
                throw new IOException("專案在讀取期間已變更。請重新開啟程式再刪除。");
            WorkshopItem saved = onDisk.Items.FirstOrDefault(item => item.Pid == target.Pid);
            if (saved == null || !String.Equals(saved.FileName, target.FileName, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(saved.Name, target.Name, StringComparison.Ordinal) ||
                !String.Equals(saved.Description, target.Description, StringComparison.Ordinal) ||
                !String.Equals(saved.ExpectedHash, target.ExpectedHash, StringComparison.OrdinalIgnoreCase) ||
                !saved.Data.SequenceEqual(target.Data))
                throw new IOException("這件設計已在其他視窗變更。請重新開啟程式再刪除。");

            WorkshopProject updated = ProjectStore.RemoveUnpublished(current, onDisk, target.Pid);
            bool movesLaterDrafts = onDisk.Items.Any(item => item.Pid > target.Pid);
            string question = String.Format("要從「{0}」刪除尚未套用的「{1}」（PID {2}）嗎？",
                Path.GetFileName(ProjectPath), target.Name, target.Pid);
            if (movesLaterDrafts)
                question += Environment.NewLine + "後續尚未套用的設計會重新排列物品 ID。";
            if (dirty)
                question += Environment.NewLine + "這件物品尚未儲存的編輯也會捨棄。";
            question += Environment.NewLine + "程式會先備份專案檔。";
            if (!ConfirmProjectRemoval("刪除物品設計", question))
                return;

            if (!File.ReadAllBytes(ProjectPath).SequenceEqual(original))
                throw new IOException("專案在確認期間已變更。請重新開啟程式再刪除。");

            string parent = Path.GetDirectoryName(ProjectPath);
            string revision = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string backup = ProjectStore.ChildPath(parent, "備份", "刪除設計", revision);
            Directory.CreateDirectory(backup);
            string backupFile = ProjectStore.ChildPath(backup, Path.GetFileName(ProjectPath));
            File.WriteAllBytes(backupFile, original);
            if (!File.ReadAllBytes(backupFile).SequenceEqual(original))
                throw new IOException("專案備份校驗失敗，刪除已停止。");
            if (!File.ReadAllBytes(ProjectPath).SequenceEqual(original))
                throw new IOException("專案在備份期間已變更。請重新開啟程式再刪除。");

            ProjectStore.Save(ProjectPath, updated);
            project = updated;
            RefreshProjects(0);
            LoadDraft(null, false);
            SetStatus(String.Format("已刪除「{0}」的設計。備份位置 {1}", target.Name, backupFile), false);
        }

        private void DeletePublishedItem(GameCatalog current, WorkshopItem target)
        {
            var installed = current.FindItemPrototype(target.Pid);
            string name = installed == null ? target.Name : installed.Name;
            string question = String.Format("要從 {0} 遊戲及目前專案移除「{1}」（PID {2}）嗎？",
                GameTitle(gameNumber), name, target.Pid) + Environment.NewLine + current.GameRoot +
                Environment.NewLine + "程式會先核對存檔及地圖是否仍使用這件物品。通過後會備份並移除。";
            if (dirty)
                question += Environment.NewLine + "這件物品尚未儲存的編輯也會捨棄。";
            if (!ConfirmProjectRemoval("移除已套用物品", question) || !saveView.CanLeaveDocument())
                return;

            string reopeningSlot = saveView.CurrentSlotId;
            string backup = null;
            UseWaitCursor = true;
            try
            {
                backup = ProjectStore.RemovePublished(current, project, target.Pid, LinkedEditorRoot(),
                    WorkshopBackupRoot(), SaveItemReferences.RequireUnreferenced, ProjectPath);
                catalog = ReloadCurrentCatalog();
                RefreshProjects(0);
                LoadDraft(null, false);
                RefreshTemplates();
                saveView.UseCatalog(catalog, SaveBackupRoot, null, reopeningSlot);
                SetStatus(String.Format("已移除「{0}」（PID {1}）。備份位置 {2}", name, target.Pid, backup), false);
            }
            catch (Exception error)
            {
                if (!String.IsNullOrEmpty(backup))
                    throw new IOException("物品已移除，但重新載入遊戲資料時失敗。備份位置 " + backup +
                        Environment.NewLine + error.Message, error);
                throw;
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private WorkshopItem ReadDraft()
        {
            WorkshopItem candidate = CopyItem(draft);
            candidate.Name = itemName.Text.Trim();
            candidate.Description = description.Text.Trim();
            foreach (FieldBinding binding in fieldBindings)
            {
                var numeric = binding.Control as NumericUpDown;
                int value = numeric != null ? (int)numeric.Value
                    : ((Choice)((ComboBox)binding.Control).SelectedItem).Value;
                PrototypeFields.Write(candidate.Data, binding.Field.Offset, value);
            }
            PrototypeFields.Validate(candidate, gameNumber);
            return candidate;
        }

        private bool TrySave()
        {
            if (!dirty)
                return true;
            if (draft == null || project == null)
                return false;

            try
            {
                WorkshopItem candidate = ReadDraft();
                var updated = new WorkshopProject { GameNumber = gameNumber };
                updated.Items.AddRange(project.Items.Where(i => i.Pid != candidate.Pid));
                updated.Items.Add(candidate);
                ProjectStore.Save(ProjectPath, updated);
                project = updated;
                RefreshProjects(candidate.Pid);
                LoadDraft(CopyItem(candidate), false);
                SetStatus(String.Format("已儲存「{0}」。", candidate.Name), false);
                return true;
            }
            catch (Exception ex)
            {
                ShowError(new IOException("儲存物品專案失敗。" + ex.Message, ex));
                return false;
            }
        }

        private void AddDraftToSave()
        {
            if (draft == null || project == null || catalog == null)
                return;

            try
            {
                WorkshopItem candidate = ReadDraft();
                GameCatalog current = ReloadCurrentCatalog();
                bool needsApply = !IsApplied(current, candidate);
                IList<SaveSlot> slots = SaveRepository.List(current);
                if (slots.Count == 0)
                {
                    SetStatus("這套遊戲還沒有可用的存檔。請先在遊戲裡建立存檔。", true);
                    return;
                }

                using (var target = new SaveTargetDialog(GameTitle(gameNumber), current, candidate, slots, needsApply))
                {
                    if (target.ShowDialog(this) == DialogResult.OK && target.SelectedSlot != null)
                        AddConfirmedItem(candidate, target.SelectedSlot, target.Quantity, needsApply);
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private GameCatalog ReloadCurrentCatalog()
        {
            GameCatalog loaded = LoadMatchingCatalog(catalog.GameRoot, gameNumber);
            if (!String.Equals(loaded.DataRoot, catalog.DataRoot, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(loaded.MasterPath, catalog.MasterPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("遊戲的資料路徑已變更。請先用「瀏覽」重新選擇遊戲資料夾。");
            return loaded;
        }

        private static bool IsApplied(GameCatalog current, WorkshopItem item)
        {
            if (item.Pid < 1 || item.Pid > current.ItemFiles.Count || !current.IsDurablyInstalled(item.Pid) ||
                !String.Equals(current.ItemFiles[item.Pid - 1], item.FileName, StringComparison.OrdinalIgnoreCase))
                return false;

            ItemTemplate installed = current.FindItemPrototype(item.Pid);
            return installed != null && installed.Kind == item.Kind &&
                String.Equals(installed.Name, item.Name, StringComparison.Ordinal) &&
                String.Equals(installed.Description, item.Description, StringComparison.Ordinal) &&
                installed.Data.SequenceEqual(item.Data);
        }

        private void AddConfirmedItem(WorkshopItem candidate, SaveSlot slot, int quantity, bool applyApproved)
        {
            string step = "確認遊戲與存檔";
            string originalSlot = saveView.CurrentSlotId;
            bool targetIsCurrent = String.Equals(originalSlot, slot.Id, StringComparison.OrdinalIgnoreCase);
            bool canReplaceView = false;
            bool workshopApplied = false;
            bool writeAttempted = false;
            bool wroteSave = false;
            string backup = null;
            UseWaitCursor = true;

            try
            {
                GameCatalog current = ReloadCurrentCatalog();
                bool needsApply = !IsApplied(current, candidate);
                if (needsApply && !applyApproved)
                    throw new IOException("遊戲裡的物品資料已變更。請重新開啟「加入存檔」確認。");

                SaveDocument selected = ReadConfirmedSlot(current, slot);

                ProjectStore.RequireGameClosed(ProjectStore.ChildPath(current.GameRoot, current.ExeName));
                string expectedSaveHash = selected.OriginalHash;
                canReplaceView = !saveView.HasUnsavedEdits || targetIsCurrent || needsApply;
                if (canReplaceView)
                {
                    bool savedDraft;
                    if (!saveView.CanLeaveDocument(out savedDraft))
                        return;
                    if (savedDraft && targetIsCurrent)
                    {
                        expectedSaveHash = saveView.CurrentDocumentHash;
                        if (String.IsNullOrEmpty(expectedSaveHash))
                            throw new IOException("原存檔草稿已儲存。請重新整理存檔後再加入物品。");
                    }
                }

                step = "儲存物品專案";
                if (!TrySave())
                    return;

                if (needsApply)
                {
                    step = "套用物品專案";
                    string workshopBackup = ApplyWorkshopFiles(current);
                    workshopApplied = !String.IsNullOrEmpty(workshopBackup);
                    ProjectStore.Save(ProjectPath, project);
                    current = ReloadCurrentCatalog();
                    catalog = current;
                    RefreshTemplates();
                    if (!IsApplied(current, candidate))
                        throw new IOException("套用後讀回的物品資料與專案不符。");
                }

                step = "準備加入目標存檔";
                selected = StageConfirmedItem(current, slot.Id, expectedSaveHash, candidate.Pid, quantity);
                step = "寫入目標存檔";
                writeAttempted = true;
                backup = SaveRepository.Save(current, selected, SaveBackupRoot);
                wroteSave = true;

                step = "重新讀取存檔";
                string message = String.Format("已將「{0}」× {1} 加入  {2}，並儲存存檔。備份位置 {3}",
                    candidate.Name, quantity, slot, backup);
                SetStatus(message, false);
                if (canReplaceView)
                {
                    saveView.UseCatalog(current, SaveBackupRoot, null, slot.Id);
                    sections.SelectedTab = savePage;
                    saveView.ShowImportedItem(candidate.Pid, message);
                }
            }
            catch (Exception ex)
            {
                string detail = wroteSave
                    ? "存檔已寫入，備份位置 " + backup + "。"
                    : workshopApplied && !writeAttempted ? "物品專案已套用，目標存檔尚未寫入。"
                    : workshopApplied ? "物品專案已套用。"
                    : String.Empty;
                if (workshopApplied && !wroteSave && canReplaceView)
                    saveView.UseCatalog(catalog, SaveBackupRoot, null, originalSlot);
                ShowError(new IOException(step + "失敗。" + detail + ex.Message, ex));
            }
            finally
            {
                UseWaitCursor = false;
                UpdateControls();
            }
        }

        private static SaveDocument ReadConfirmedSlot(GameCatalog current, SaveSlot slot)
        {
            SaveDocument selected = SaveRepository.Open(current, slot.Id);
            if (File.GetLastWriteTime(selected.SavePath) != slot.Modified ||
                !String.Equals(selected.SaveName, slot.Name, StringComparison.Ordinal) ||
                !String.Equals(selected.PlayerName, slot.PlayerName, StringComparison.Ordinal))
                throw new IOException("這個存檔槽已在選擇後變更。請重新選擇存檔。");
            return selected;
        }

        private static SaveDocument StageConfirmedItem(GameCatalog current, string slotId,
            string expectedSaveHash, int pid, int quantity)
        {
            SaveDocument selected = SaveRepository.Open(current, slotId);
            if (!String.Equals(selected.OriginalHash, expectedSaveHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("這個存檔槽剛才已在別處更新。請重新選擇存檔。");
            selected.AddInventory(pid, quantity);
            return selected;
        }

        private string WorkshopBackupRoot()
        {
            return gameNumber == 2 ? Path.Combine(BackupRoot, "Fallout 2") : BackupRoot;
        }

        private string LinkedEditorRoot()
        {
            return platformIndex == 0 && gameNumber == 1 && Directory.Exists(editorRoot) ? editorRoot : null;
        }

        private string ApplyWorkshopFiles(GameCatalog current)
        {
            return ProjectStore.Apply(current, project, LinkedEditorRoot(), WorkshopBackupRoot());
        }

        private void ApplyProject()
        {
            if (catalog == null || project == null || !TrySave() || !saveView.CanLeaveDocument())
                return;
            UseWaitCursor = true;
            try
            {
                var current = catalog;
                string reopeningSlot = saveView.CurrentSlotId;
                string backup = ApplyWorkshopFiles(current);
                ProjectStore.Save(ProjectPath, project);
                if (draft != null)
                {
                    var saved = project.Items.FirstOrDefault(i => i.Pid == draft.Pid);
                    if (saved != null)
                        LoadDraft(CopyItem(saved), false);
                }
                catalog = LoadMatchingCatalog(current.GameRoot, gameNumber);
                RefreshTemplates();
                saveView.UseCatalog(catalog, SaveBackupRoot, null, reopeningSlot);

                if (String.IsNullOrEmpty(backup))
                    SetStatus("遊戲已有相同的物品資料。", false);
                else
                    SetStatus("已套用。備份位於 " + backup, false);
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
            finally
            {
                UseWaitCursor = false;
                UpdateControls();
            }
        }
    }
}
