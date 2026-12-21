using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    public sealed partial class SaveEditorView : UserControl
    {
        private enum NumberGroup { Stats, Skills, Bonuses, Perks, Player, Kills, Location }

        private sealed class NumberBinding
        {
            public NumberGroup Group;
            public SaveNumber Number;
        }

        private sealed class Choice
        {
            public readonly int Id;
            public readonly string Name;

            public Choice(int id, string name)
            {
                Id = id;
                Name = name;
            }

            public override string ToString() { return Name; }
        }

        private readonly ComboBox slots = new ComboBox();
        private readonly ComboBox addCategory = new ComboBox();
        private readonly ComboBox availableItems = new ComboBox();
        private readonly TextBox itemFilter = new TextBox();
        private readonly NumericUpDown addQuantity = new NumericUpDown();
        private readonly DataGridView numbers = new DataGridView();
        private readonly DataGridView skills = new DataGridView();
        private readonly DataGridView bonuses = new DataGridView();
        private readonly DataGridView perks = new DataGridView();
        private readonly DataGridView misc = new DataGridView();
        private readonly TableLayoutPanel taggedSkills = NewOptionTable();
        private readonly TableLayoutPanel traits = NewOptionTable();
        private readonly TableLayoutPanel bodyConditions = NewOptionTable();
        private readonly Label perkNote = new Label();
        private readonly Label addHint = new Label();
        private readonly Label gunNote = new Label();
        private readonly Button addGunArmor = new Button();
        private readonly DataGridView inventory = new DataGridView();
        private readonly TabControl details = new TabControl();
        private readonly Label character = new Label();
        private readonly Label saveState = new Label();
        private readonly Label status = new Label();
        private readonly ToolTip statusTip = new ToolTip { AutoPopDelay = 15000 };
        private readonly Button reload = new Button();
        private readonly Button add = new Button();
        private readonly Button removeInventory = new Button();
        private readonly Button save = new Button();

        private GameCatalog catalog;
        private SaveDocument document;
        private string backupRoot;
        private bool refreshing;

        public SaveEditorView()
        {
            BuildLayout();
            WireEvents();
            SetStatus("請先選擇遊戲資料夾。", false);
            UpdateControls();
        }

        public string CurrentSlotId { get; private set; }
        public bool HasUnsavedEdits { get { return document != null && document.IsDirty; } }
        public string CurrentDocumentHash { get { return document == null ? null : document.OriginalHash; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                statusTip.Dispose();
            base.Dispose(disposing);
        }

        public void UseCatalog(GameCatalog game, string savesBackupRoot, string error, string slotToReopen = null,
            string hint = null)
        {
            catalog = game;
            backupRoot = savesBackupRoot;
            itemFilter.Clear();
            if (catalog != null)
                RefreshSlots(slotToReopen);
            else
            {
                PopulateSlots(new List<SaveSlot>(), null);
                DisplayDocument(null, null);
                SetStatus(error ?? hint ?? "請先選擇這一代的繁中 CE 遊戲資料夾。", error != null);
            }
        }

        public bool CommitPendingEdits()
        {
            return FinishCell(numbers) && FinishCell(inventory) && FinishCell(skills)
                && FinishCell(bonuses) && FinishCell(perks) && FinishCell(misc) && FinishPartyEdit();
        }

        public bool CanLeaveDocument()
        {
            bool saved;
            return CanLeaveDocument(out saved);
        }

        public bool CanLeaveDocument(out bool saved)
        {
            saved = false;
            if (!CommitPendingEdits())
                return false;
            if (!HasUnsavedEdits)
                return true;

            DialogResult answer = MessageBox.Show(FindForm(), "要儲存目前存檔的修改嗎？", "尚未儲存",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (answer == DialogResult.No)
                return true;
            saved = answer == DialogResult.Yes && WriteSave();
            return saved;
        }

        public void ShowImportedItem(int pid, string message)
        {
            if (document == null)
                return;

            details.SelectedIndex = 1;
            var imported = inventory.Rows.Cast<DataGridViewRow>()
                .LastOrDefault(row => ((SaveInventoryItem)row.Tag).Pid == pid);
            if (imported != null)
                inventory.CurrentCell = imported.Cells[1];
            SetSaveState("已儲存", false);
            SetStatus(message, false);
        }

        private bool FinishCell(DataGridView grid)
        {
            if (!grid.IsCurrentCellInEditMode)
                return true;

            DataGridViewCell cell = grid.CurrentCell;
            if (cell == null)
                return grid.EndEdit();

            // A button click can leave the editor focused, so CellValidating may not run.
            var editor = grid.EditingControl as IDataGridViewEditingControl;
            object value = editor == null ? cell.EditedFormattedValue :
                editor.GetEditingControlFormattedValue(DataGridViewDataErrorContexts.Commit);
            bool valid = grid == inventory
                ? TryUpdateInventoryQuantity(cell.RowIndex, cell.ColumnIndex, value)
                : TryUpdateNumber(grid, cell.RowIndex, cell.ColumnIndex, value);
            if (!valid)
                return false;

            // CellEndEdit restores the accepted document value after closing the text editor.
            cell.OwningRow.ErrorText = String.Empty;
            grid.CancelEdit();
            return true;
        }

        private void BuildLayout()
        {
            var pane = NewTable(1, 3);
            pane.Padding = new Padding(10, 8, 10, 8);
            pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(pane);

            var slotBar = NewTable(4, 2);
            slotBar.AutoSize = true;
            slotBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            slotBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            slotBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            slotBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ConfigureCombo(slots, "存檔槽");
            ConfigureButton(reload, "重新整理", false);
            ConfigureButton(save, "儲存存檔", true);
            save.CausesValidation = false;
            slotBar.Controls.Add(Caption("存檔槽"), 0, 0);
            slotBar.Controls.Add(slots, 1, 0);
            slotBar.Controls.Add(reload, 2, 0);
            slotBar.Controls.Add(save, 3, 0);
            character.Dock = DockStyle.Fill;
            character.AutoSize = true;
            character.Margin = new Padding(0, 5, 0, 10);
            character.ForeColor = Color.FromArgb(68, 89, 94);
            slotBar.Controls.Add(character, 0, 1);
            slotBar.SetColumnSpan(character, 2);
            saveState.AccessibleName = "存檔狀態";
            saveState.AutoSize = true;
            saveState.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            saveState.Margin = character.Margin;
            slotBar.Controls.Add(saveState, 2, 1);
            slotBar.SetColumnSpan(saveState, 2);
            pane.Controls.Add(slotBar, 0, 0);

            details.Dock = DockStyle.Fill;
            details.AccessibleName = "存檔資料";
            details.TabPages.Add(BuildNumberPage("屬性", numbers, "基本屬性"));
            details.TabPages.Add(BuildInventoryPage());
            details.TabPages.Add(BuildSkillsPage());
            details.TabPages.Add(BuildNumberPage("屬性加成", bonuses, "屬性加成"));
            details.TabPages.Add(BuildNumberPage("特長", perks, "特長等級", perkNote));
            details.TabPages.Add(BuildMiscPage());
            BuildPartyPage();
            pane.Controls.Add(details, 0, 1);

            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            status.MinimumSize = new Size(0, 32);
            status.TextAlign = ContentAlignment.MiddleLeft;
            pane.Controls.Add(status, 0, 2);
        }

        private TabPage BuildNumberPage(string name, DataGridView grid, string accessibleName, Label note = null)
        {
            var page = new TabPage(name);
            var wrapper = NewTable(1, note == null ? 1 : 2);
            wrapper.Padding = new Padding(8);
            wrapper.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ConfigureNumberGrid(grid, accessibleName);
            wrapper.Controls.Add(grid, 0, 0);
            if (note != null)
            {
                wrapper.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                note.AutoSize = true;
                note.Margin = new Padding(0, 6, 0, 0);
                note.ForeColor = Color.DimGray;
                wrapper.Controls.Add(note, 0, 1);
            }
            page.Controls.Add(wrapper);
            return page;
        }

        private TabPage BuildSkillsPage()
        {
            var page = new TabPage("技能");
            var wrapper = NewSplitPage();
            ConfigureNumberGrid(skills, "技能百分比");
            skills.Columns[1].HeaderText = "技能值 (%)";
            wrapper.Controls.Add(BuildGridPane("技能百分比（直接輸入目標，最高 200%）", skills), 0, 0);
            wrapper.Controls.Add(BuildOptionPane(new[] { "標記技能" }, new[] { taggedSkills }), 1, 0);
            page.Controls.Add(wrapper);
            return page;
        }

        private TabPage BuildMiscPage()
        {
            var page = new TabPage("雜項");
            var wrapper = NewSplitPage();
            ConfigureNumberGrid(misc, "雜項數值");
            AddColumn(misc, "分類", 16, true);
            wrapper.Controls.Add(misc, 0, 0);
            wrapper.Controls.Add(BuildOptionPane(new[] { "特性", "身體狀態" },
                new[] { traits, bodyConditions }), 1, 0);
            page.Controls.Add(wrapper);
            return page;
        }

        private static void ConfigureNumberGrid(DataGridView grid, string accessibleName)
        {
            ConfigureGrid(grid, accessibleName);
            AddColumn(grid, "項目", 78, true);
            AddColumn(grid, "數值", 22, false);
        }

        private TabPage BuildInventoryPage()
        {
            var page = new TabPage("背包");
            var wrapper = NewSplitPage();

            ConfigureGrid(inventory, "目前背包");
            AddColumn(inventory, "PID", 15, true);
            AddColumn(inventory, "物品", 43, true);
            AddColumn(inventory, "類別", 16, true);
            AddColumn(inventory, "數量", 13, false);
            AddColumn(inventory, "狀態", 13, true);
            ConfigureButton(removeInventory, "移除選取項目…", false);
            wrapper.Controls.Add(BuildGridPane("目前背包", inventory, removeInventory), 0, 0);

            var addPane = NewTable(1, 12);
            addPane.AutoScroll = true;
            addPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            addPane.Margin = new Padding(14, 0, 0, 0);
            for (int i = 0; i < 11; i++)
                addPane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            addPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            addPane.Controls.Add(Caption("加入物品"), 0, 0);
            ConfigureCombo(addCategory, "加入物品的類別");
            addCategory.Items.AddRange(new object[]
            {
                new Choice(-1, "全部"), new Choice(0, "護甲"), new Choice(1, "容器"),
                new Choice(2, "藥物"), new Choice(3, "武器"), new Choice(4, "彈藥"),
                new Choice(5, "雜物"), new Choice(6, "鑰匙")
            });
            addCategory.SelectedIndex = 0;
            addPane.Controls.Add(Caption("類別"), 0, 1);
            addPane.Controls.Add(addCategory, 0, 2);

            itemFilter.AccessibleName = "搜尋物品名稱或 PID";
            itemFilter.Dock = DockStyle.Fill;
            itemFilter.Margin = new Padding(0, 4, 6, 4);
            addPane.Controls.Add(Caption("搜尋名稱或 PID"), 0, 3);
            addPane.Controls.Add(itemFilter, 0, 4);

            ConfigureCombo(availableItems, "可加入的物品");
            availableItems.DropDownWidth = 342;
            availableItems.MaxDropDownItems = 12;
            addPane.Controls.Add(Caption("物品"), 0, 5);
            addPane.Controls.Add(availableItems, 0, 6);

            var action = NewTable(3, 1);
            action.AutoSize = true;
            action.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            action.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            action.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            addQuantity.AccessibleName = "加入數量";
            addQuantity.Minimum = 1;
            addQuantity.Maximum = 9999;
            addQuantity.Value = 1;
            addQuantity.Dock = DockStyle.Fill;
            addQuantity.Margin = new Padding(0, 6, 6, 4);
            ConfigureButton(add, "加入背包", true);
            action.Controls.Add(Caption("數量"), 0, 0);
            action.Controls.Add(addQuantity, 1, 0);
            action.Controls.Add(add, 2, 0);
            addPane.Controls.Add(action, 0, 7);

            addHint.Dock = DockStyle.Fill;
            addHint.Margin = new Padding(0, 6, 0, 6);
            addHint.AutoSize = false;
            addHint.Height = 42;
            addHint.ForeColor = Color.DimGray;
            addPane.Controls.Add(addHint, 0, 8);
            gunNote.AutoSize = false;
            gunNote.Height = 64;
            gunNote.AutoEllipsis = true;
            gunNote.Dock = DockStyle.Fill;
            gunNote.ForeColor = Color.SaddleBrown;
            gunNote.Margin = new Padding(0, 5, 6, 4);
            addPane.Controls.Add(gunNote, 0, 9);
            ConfigureButton(addGunArmor, "加入 1 件皮甲到背包草稿", false);
            addGunArmor.Margin = new Padding(0, 2, 0, 3);
            addGunArmor.Click += delegate { AddGunArmor(); };
            addPane.Controls.Add(addGunArmor, 0, 10);
            wrapper.Controls.Add(addPane, 1, 0);
            page.Controls.Add(wrapper);
            return page;
        }

        private static TableLayoutPanel NewSplitPage()
        {
            var layout = NewTable(2, 1);
            layout.Padding = new Padding(8);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return layout;
        }

        private static TableLayoutPanel BuildGridPane(string title, DataGridView grid, Button action = null)
        {
            var pane = NewTable(action == null ? 1 : 2, 2);
            pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pane.Controls.Add(Caption(title), 0, 0);
            pane.Controls.Add(grid, 0, 1);
            if (action != null)
            {
                pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                pane.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                action.Margin = new Padding(4, 0, 0, 5);
                pane.Controls.Add(action, 1, 0);
                pane.SetColumnSpan(grid, 2);
            }
            return pane;
        }

        private static Panel BuildOptionPane(string[] titles, TableLayoutPanel[] rows)
        {
            var pane = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Margin = new Padding(14, 0, 0, 0)
            };
            var content = NewTable(1, rows.Length * 2);
            content.Dock = DockStyle.Top;
            content.AutoSize = true;
            content.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            for (int i = 0; i < rows.Length; i++)
            {
                content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                content.Controls.Add(Caption(titles[i]), 0, i * 2);
                content.Controls.Add(rows[i], 0, i * 2 + 1);
            }
            pane.Controls.Add(content);
            return pane;
        }

        private static TableLayoutPanel NewOptionTable()
        {
            var table = NewTable(2, 0);
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static TableLayoutPanel NewTable(int columns, int rows)
        {
            return new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = columns,
                RowCount = rows,
                Margin = Padding.Empty
            };
        }

        private static Label Caption(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 8, 5)
            };
        }

        private static void ConfigureCombo(ComboBox combo, string name)
        {
            combo.AccessibleName = name;
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.Dock = DockStyle.Fill;
            combo.Margin = new Padding(0, 4, 6, 4);
        }

        private static void ConfigureButton(Button button, string label, bool primary)
        {
            button.Text = label;
            button.AutoSize = true;
            button.MinimumSize = new Size(80, 30);
            button.Margin = new Padding(4, 2, 0, 2);
            button.Padding = new Padding(6, 0, 6, 0);
            button.Cursor = Cursors.Hand;
            if (primary)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.BackColor = Color.FromArgb(13, 112, 106);
                button.ForeColor = Color.White;
                button.UseVisualStyleBackColor = false;
            }
        }

        private static void ConfigureGrid(DataGridView grid, string title)
        {
            grid.AccessibleName = title;
            grid.Dock = DockStyle.Fill;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BorderStyle = BorderStyle.None;
            grid.BackgroundColor = Color.White;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            grid.MultiSelect = false;
            grid.StandardTab = true;
            grid.RowTemplate.Height = 27;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(245, 248, 248);
        }

        private static void AddColumn(DataGridView grid, string name, float weight, bool readOnly)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = name,
                FillWeight = weight,
                MinimumWidth = 45,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                ReadOnly = readOnly
            });
        }

        private void WireEvents()
        {
            slots.SelectedIndexChanged += delegate { ChooseSave(); };
            reload.Click += delegate { if (CanLeaveDocument()) RefreshSlots(CurrentSlotId); };
            save.Click += delegate { WriteSave(); };
            WireNumberGrid(numbers);
            WireNumberGrid(skills);
            WireNumberGrid(bonuses);
            WireNumberGrid(perks);
            WireNumberGrid(misc);
            inventory.CellValidating += ValidateInventoryQuantity;
            inventory.CellEndEdit += delegate(object sender, DataGridViewCellEventArgs args)
            {
                if (!refreshing && document != null && args.RowIndex >= 0)
                {
                    var row = inventory.Rows[args.RowIndex];
                    row.Cells[3].Value = document.Inventory[((SaveInventoryItem)row.Tag).Index].Quantity;
                    row.ErrorText = String.Empty;
                }
            };
            addCategory.SelectedIndexChanged += delegate { RefreshAvailableItems(); };
            itemFilter.TextChanged += delegate { RefreshAvailableItems(); };
            availableItems.SelectedIndexChanged += delegate { UpdateControls(); };
            HoverHelp.Bind(availableItems, option => HoverHelp.Item((ItemTemplate)option));
            add.Click += delegate { AddToInventory(); };
            removeInventory.Click += delegate { RemoveFromInventory(); };
            inventory.CurrentCellChanged += delegate
            {
                if (!refreshing)
                    UpdateInventoryRemoval();
            };
            details.Deselecting += delegate(object sender, TabControlCancelEventArgs args)
            {
                if (!CommitPendingEdits())
                    args.Cancel = true;
            };
        }

        private SaveSlot PopulateSlots(IList<SaveSlot> list, string preferredId)
        {
            refreshing = true;
            slots.BeginUpdate();
            try
            {
                slots.Items.Clear();
                SaveSlot preferred = null;
                foreach (SaveSlot item in list)
                {
                    slots.Items.Add(item);
                    if (String.Equals(item.Id, preferredId, StringComparison.OrdinalIgnoreCase))
                        preferred = item;
                }
                if (preferred != null)
                    slots.SelectedItem = preferred;
                else if (slots.Items.Count != 0)
                    slots.SelectedIndex = 0;
                return slots.SelectedItem as SaveSlot;
            }
            finally
            {
                slots.EndUpdate();
                refreshing = false;
            }
        }

        private void RefreshSlots(string preferredId)
        {
            DisplayDocument(null, null);
            PopulateSlots(new List<SaveSlot>(), null);
            try
            {
                SaveSlot selected = PopulateSlots(SaveRepository.List(catalog), preferredId);
                if (selected == null)
                    SetStatus("這個遊戲資料夾目前沒有存檔。", false);
                else
                    ReadSlot(selected);
            }
            catch (Exception error)
            {
                SetStatus(error.Message, true);
            }
            UpdateControls();
        }

        private void ChooseSave()
        {
            if (refreshing)
                return;
            var selected = slots.SelectedItem as SaveSlot;
            if (selected == null || String.Equals(selected.Id, CurrentSlotId, StringComparison.OrdinalIgnoreCase))
                return;
            if (!CanLeaveDocument())
            {
                RestoreSlotSelection();
                return;
            }
            try
            {
                ReadSlot(selected);
            }
            catch (Exception error)
            {
                RestoreSlotSelection();
                SetStatus(error.Message, true);
            }
        }

        private void RestoreSlotSelection()
        {
            refreshing = true;
            try
            {
                slots.SelectedItem = slots.Items.OfType<SaveSlot>().FirstOrDefault(
                    item => String.Equals(item.Id, CurrentSlotId, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                refreshing = false;
            }
        }

        private void ReadSlot(SaveSlot slot)
        {
            SaveDocument loaded = SaveRepository.Open(catalog, slot.Id);
            DisplayDocument(loaded, slot.Id);
            SetStatus(loaded.RecoveryNotice ?? "點選數值或數量欄即可編輯。", loaded.RecoveryNotice != null);
        }

        private void DisplayDocument(SaveDocument current, string id)
        {
            document = current;
            CurrentSlotId = id;
            character.Text = current == null ? String.Empty :
                String.Format("角色 {0}    存檔 {1}", current.PlayerName, current.SaveName);
            SetSaveState(current == null ? String.Empty : "已載入", false);
            RefreshNumbers();
            RefreshInventory();
            RefreshAvailableItems();
            DisplayParty();
            UpdateControls();
        }

        private void WireNumberGrid(DataGridView grid)
        {
            // In edit mode a reusable TextBox covers the cell and receives the mouse events.
            grid.EditingControlShowing += delegate(object sender, DataGridViewEditingControlShowingEventArgs args)
            {
                SetFieldHelp(args.Control, grid.CurrentCell.ToolTipText);
            };
            grid.CellValidating += delegate(object sender, DataGridViewCellValidatingEventArgs args)
            {
                args.Cancel = !TryUpdateNumber(grid, args.RowIndex, args.ColumnIndex, args.FormattedValue);
            };
            grid.CellEndEdit += delegate(object sender, DataGridViewCellEventArgs args)
            {
                if (refreshing || document == null || args.RowIndex < 0 || args.RowIndex >= grid.Rows.Count)
                    return;
                DataGridViewRow row = grid.Rows[args.RowIndex];
                var binding = row.Tag as NumberBinding;
                if (binding != null)
                    row.Cells[1].Value = NumberRows(binding.Group)[binding.Number.Index].Value;
                row.ErrorText = String.Empty;
            };
        }

        private IList<SaveNumber> NumberRows(NumberGroup group)
        {
            switch (group)
            {
                case NumberGroup.Skills: return document.SkillPercentages();
                case NumberGroup.Bonuses: return document.Bonuses;
                case NumberGroup.Perks: return document.Perks;
                case NumberGroup.Player: return document.PlayerDetails;
                case NumberGroup.Kills: return document.KillCounts;
                case NumberGroup.Location: return document.Location;
                default: return document.Stats;
            }
        }

        private void RefreshNumbers()
        {
            refreshing = true;
            try
            {
                PopulateNumbers(numbers, NumberGroup.Stats);
                PopulateNumbers(skills, NumberGroup.Skills);
                PopulateNumbers(bonuses, NumberGroup.Bonuses);
                PopulateNumbers(perks, NumberGroup.Perks);
                PopulateNumbers(misc, NumberGroup.Player, NumberGroup.Location, NumberGroup.Kills);
                perkNote.Text = document != null && !document.HasPerks ? "此存檔沒有可編輯的特長資料。" : String.Empty;
                PopulateSelections(taggedSkills, document == null ? null : document.TaggedSkills,
                    delegate(int index, int id) { document.SetTaggedSkill(index, id); });
                PopulateSelections(traits, document == null ? null : document.Traits,
                    delegate(int index, int id) { document.SetTrait(index, id); });
                PopulateConditions();
            }
            finally
            {
                refreshing = false;
            }
        }

        private void PopulateNumbers(DataGridView grid, params NumberGroup[] groups)
        {
            grid.Rows.Clear();
            if (document == null)
                return;

            foreach (NumberGroup group in groups)
            {
                foreach (SaveNumber number in NumberRows(group))
                {
                    int index = grid == misc
                        ? grid.Rows.Add(number.Name, number.Value, MiscGroupName(group))
                        : grid.Rows.Add(number.Name, number.Value);
                    DataGridViewRow row = grid.Rows[index];
                    row.Tag = new NumberBinding { Group = group, Number = number };
                    if (group == NumberGroup.Skills)
                    {
                        DisplaySkill(row, number);
                        continue;
                    }
                    string help = NumberHelp(group, number);
                    if (group == NumberGroup.Location && number.Index == 2 && !document.CanChangeElevation)
                    {
                        row.Cells[1].ReadOnly = true;
                        help += "\n這張地圖的存檔只包含目前的階層，無法切換。";
                    }
                    foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = help;
                }
            }
        }

        private string NumberHelp(NumberGroup group, SaveNumber number)
        {
            switch (group)
            {
                case NumberGroup.Stats: return document.StatDescription(number, false);
                case NumberGroup.Bonuses: return document.StatDescription(number, true);
                case NumberGroup.Perks: return document.PerkDescription(number);
                case NumberGroup.Player: return number.Name + "\n" + SaveDocument.PlayerDescription(number);
                case NumberGroup.Kills:
                    return number.Name + "（殺敵數）\n記錄擊殺這類目標的次數。改數字不會讓地圖上的目標消失或復活。";
                case NumberGroup.Location:
                    return number.Name + "\n" + (number.Index == 2
                        ? "目前地圖的樓層，從 0 開始編號。只能選存檔裡有的階層。"
                        : "角色在這張地圖上的位置。X 和 Y 各填 0～199，兩個數字一起決定落腳點。\n座標在範圍內也可能落在牆裡，請先記下原位置。");
                default: return String.Empty;
            }
        }

        private void SetFieldHelp(Control control, string text)
        {
            control.AccessibleDescription = text;
            statusTip.SetToolTip(control, text);
        }

        private void DisplaySkill(DataGridViewRow row, SaveNumber number)
        {
            row.Cells[0].Value = number.Name;
            row.Cells[1].ReadOnly = !document.CanCalculateSkills;
            row.Cells[1].Value = document.CanCalculateSkills ? (object)number.Value : "無法換算";
            SetSkillHelp(row, number.Index);
        }

        private void SetSkillHelp(DataGridViewRow row, int index)
        {
            string text = document.SkillDescription(index);
            row.Cells[0].ToolTipText = text;
            row.Cells[1].ToolTipText = text;
            if (skills.EditingControl != null && skills.CurrentCell == row.Cells[1])
                SetFieldHelp(skills.EditingControl, text);
        }

        private void RefreshSkillValues()
        {
            var values = document.SkillPercentages();
            foreach (DataGridViewRow row in skills.Rows)
                DisplaySkill(row, values[row.Index]);
        }

        private static string MiscGroupName(NumberGroup group)
        {
            switch (group)
            {
                case NumberGroup.Kills: return "殺敵數";
                case NumberGroup.Location: return "區域地圖";
                default: return "玩家";
            }
        }

        private void ClearOptionControls(TableLayoutPanel table)
        {
            while (table.Controls.Count != 0)
            {
                Control control = table.Controls[0];
                statusTip.SetToolTip(control, null);
                table.Controls.RemoveAt(0);
                control.Dispose();
            }
            table.RowStyles.Clear();
            table.RowCount = 0;
        }

        private static void ShowNoOptions(TableLayoutPanel table)
        {
            var empty = Caption("此存檔沒有可編輯的項目。");
            empty.ForeColor = Color.DimGray;
            table.Controls.Add(empty, 0, 0);
            table.SetColumnSpan(empty, 2);
        }

        private void PopulateSelections(TableLayoutPanel table, IList<SaveSelection> selections, Action<int, int> change)
        {
            table.SuspendLayout();
            try
            {
                ClearOptionControls(table);
                if (selections == null)
                    return;
                if (selections.Count == 0)
                {
                    ShowNoOptions(table);
                    return;
                }
                for (int i = 0; i < selections.Count; i++)
                {
                    SaveSelection row = selections[i];
                    var picker = new ComboBox();
                    ConfigureCombo(picker, row.Name);
                    foreach (SaveOption option in row.Options)
                        picker.Items.Add(new Choice(option.Id, option.Name));

                    Choice selected = picker.Items.OfType<Choice>().FirstOrDefault(value => value.Id == row.Value);
                    if (selected == null)
                    {
                        selected = new Choice(row.Value,
                            String.Format(CultureInfo.CurrentCulture, "原值 {0}", row.Value));
                        picker.Items.Add(selected);
                    }
                    picker.SelectedItem = selected;
                    var label = Caption(row.Name);
                    if (table == taggedSkills)
                    {
                        SetFieldHelp(label, "已標記的技能每次提升 2 個百分點。同一項只能選一次。\n換標記會重算技能，建議先選好標記，再填技能百分比。");
                        HoverHelp.Bind(picker, option => document.SkillDescription(((Choice)option).Id, row.Index));
                    }
                    else
                    {
                        SetFieldHelp(label, "特性會改變角色的能力，通常有好處也有代價。\n展開選單看每一項的效果。選「無」可取消這格特性。");
                        HoverHelp.Bind(picker, option => document.TraitDescription(((Choice)option).Id, option.ToString()));
                    }
                    picker.SelectionChangeCommitted += delegate
                    {
                        var chosen = picker.SelectedItem as Choice;
                        if (refreshing || document == null || chosen == null || chosen.Id == row.Value)
                            return;
                        try
                        {
                            change(row.Index, chosen.Id);
                            RefreshSkillValues();
                            MarkEdited();
                        }
                        catch (Exception error)
                        {
                            picker.SelectedItem = picker.Items.OfType<Choice>().FirstOrDefault(
                                value => value.Id == row.Value);
                            SetStatus(error.Message, true);
                        }
                    };
                    table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    table.Controls.Add(label, 0, i);
                    table.Controls.Add(picker, 1, i);
                }
            }
            finally
            {
                table.ResumeLayout(true);
            }
        }

        private void PopulateConditions()
        {
            bodyConditions.SuspendLayout();
            try
            {
                ClearOptionControls(bodyConditions);
                if (document == null)
                    return;
                if (document.BodyConditions.Count == 0)
                {
                    ShowNoOptions(bodyConditions);
                    return;
                }
                for (int i = 0; i < document.BodyConditions.Count; i++)
                {
                    SaveCondition row = document.BodyConditions[i];
                    var check = new CheckBox
                    {
                        Text = row.Name,
                        AccessibleName = row.Name,
                        Checked = row.Value,
                        AutoSize = true,
                        Margin = new Padding(0, 3, 0, 3)
                    };
                    SetFieldHelp(check, SaveDocument.ConditionDescription(row));
                    bool reverting = false;
                    check.CheckedChanged += delegate
                    {
                        if (refreshing || reverting || document == null || check.Checked == row.Value)
                            return;
                        try
                        {
                            document.SetBodyCondition(row.Index, check.Checked);
                            RefreshSkillValues();
                            MarkEdited();
                        }
                        catch (Exception error)
                        {
                            reverting = true;
                            check.Checked = row.Value;
                            reverting = false;
                            SetStatus(error.Message, true);
                        }
                    };
                    bodyConditions.Controls.Add(check, 0, i);
                    bodyConditions.SetColumnSpan(check, 2);
                }
            }
            finally
            {
                bodyConditions.ResumeLayout(true);
            }
        }

        private void RefreshInventory()
        {
            refreshing = true;
            try
            {
                inventory.Rows.Clear();
                if (document == null)
                    return;
                foreach (SaveInventoryItem item in document.Inventory)
                {
                    int index = inventory.Rows.Add(item.Pid, item.Name, ItemKind(item.Kind), item.Quantity,
                        item.IsEquipped ? "已裝備" : String.Empty);
                    var row = inventory.Rows[index];
                    row.Tag = item;
                    string help = HoverHelp.Item(catalog.FindItemPrototype(item.Pid));
                    foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = help;
                    row.Cells[3].ReadOnly = !item.CanChangeQuantity;
                    if (!item.CanChangeQuantity)
                        row.Cells[3].ToolTipText = help + "\n這個項目的數量須保留。";
                }
            }
            finally
            {
                refreshing = false;
            }
        }

        private static string ItemKind(int kind)
        {
            switch (kind)
            {
                case 0: return "護甲";
                case 1: return "容器";
                case 2: return "藥物";
                case 3: return "武器";
                case 4: return "彈藥";
                case 5: return "雜物";
                case 6: return "鑰匙";
                default: return "物品";
            }
        }

        private void RefreshAvailableItems()
        {
            var previous = availableItems.SelectedItem as ItemTemplate;
            var category = addCategory.SelectedItem as Choice;
            string filter = itemFilter.Text.Trim();
            availableItems.BeginUpdate();
            try
            {
                availableItems.Items.Clear();
                if (catalog == null || document == null)
                    return;
                int firstAddable = -1;
                foreach (ItemTemplate item in catalog.InventoryItems)
                {
                    if (category != null && category.Id >= 0 && category.Id != item.Kind)
                        continue;
                    string pid = item.Pid.ToString(CultureInfo.InvariantCulture);
                    if (pid.IndexOf(filter, StringComparison.Ordinal) < 0 &&
                        item.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    int index = availableItems.Items.Add(item);
                    if (firstAddable < 0 && document.CanAddInventory(item.Pid))
                        firstAddable = index;
                    if (previous != null && item.Pid == previous.Pid)
                        availableItems.SelectedIndex = index;
                }
                if (availableItems.SelectedIndex < 0 && availableItems.Items.Count != 0)
                    availableItems.SelectedIndex = firstAddable < 0 ? 0 : firstAddable;
            }
            finally
            {
                availableItems.EndUpdate();
                UpdateControls();
            }
        }

        private bool TryUpdateNumber(DataGridView grid, int rowIndex, int columnIndex, object valueToCommit)
        {
            if (refreshing || document == null || rowIndex < 0 || rowIndex >= grid.Rows.Count || columnIndex != 1)
                return true;
            var row = grid.Rows[rowIndex];
            var binding = row.Tag as NumberBinding;
            if (binding == null || row.Cells[1].ReadOnly)
                return true;
            try
            {
                int index = binding.Number.Index;
                SaveNumber baseline = NumberRows(binding.Group)[index];
                int value = ParseValue(valueToCommit, baseline.Value, baseline.Minimum, baseline.Maximum);
                if (value == baseline.Value)
                    return true;
                SetNumber(binding.Group, index, value);
                MarkEdited();
                return true;
            }
            catch (Exception error)
            {
                return RejectEdit(row, error);
            }
        }

        private void SetNumber(NumberGroup group, int index, int value)
        {
            switch (group)
            {
                case NumberGroup.Skills: document.SetSkillPercentage(index, value); break;
                case NumberGroup.Bonuses: document.SetBonus(index, value); break;
                case NumberGroup.Perks: document.SetPerk(index, value); break;
                case NumberGroup.Player: document.SetPlayerDetail(index, value); break;
                case NumberGroup.Kills: document.SetKillCount(index, value); break;
                case NumberGroup.Location: document.SetLocation(index, value); break;
                default: document.SetStat(index, value); break;
            }
            if (group == NumberGroup.Skills) SetSkillHelp(skills.Rows[index], index);
            else RefreshSkillValues();
        }

        private void ValidateInventoryQuantity(object sender, DataGridViewCellValidatingEventArgs args)
        {
            args.Cancel = !TryUpdateInventoryQuantity(args.RowIndex, args.ColumnIndex, args.FormattedValue);
        }

        private bool TryUpdateInventoryQuantity(int rowIndex, int columnIndex, object valueToCommit)
        {
            if (refreshing || document == null || rowIndex < 0 || columnIndex != 3)
                return true;
            var row = inventory.Rows[rowIndex];
            var displayed = row.Tag as SaveInventoryItem;
            if (displayed == null || !displayed.CanChangeQuantity)
                return true;
            try
            {
                int original = document.Inventory[displayed.Index].Quantity;
                int value = ParseValue(valueToCommit, original, 1, 9999);
                if (value == original)
                    return true;
                document.SetInventoryQuantity(displayed.Index, value);
                MarkEdited();
                return true;
            }
            catch (Exception error)
            {
                return RejectEdit(row, error);
            }
        }

        private static int ParseValue(object formattedValue, int original, int minimum, int maximum)
        {
            int value;
            if (Int32.TryParse(Convert.ToString(formattedValue, CultureInfo.CurrentCulture),
                NumberStyles.Integer, CultureInfo.CurrentCulture, out value)
                && (value == original || (value >= minimum && value <= maximum)))
                return value;

            throw new InvalidDataException(String.Format("請輸入 {0} 到 {1} 之間的整數。按 Esc 可保留原值。",
                minimum, maximum));
        }

        private bool RejectEdit(DataGridViewRow row, Exception error)
        {
            row.ErrorText = error.Message;
            SetStatus(error.Message, true);
            return false;
        }

        private void AddToInventory()
        {
            var item = availableItems.SelectedItem as ItemTemplate;
            if (document == null || item == null || !CommitPendingEdits())
                return;
            StageInventory(item.Pid, Decimal.ToInt32(addQuantity.Value));
        }

        private void AddGunArmor()
        {
            if (document == null || !CommitPendingEdits() ||
                !document.NeedsGunAnimation(availableItems.SelectedItem as ItemTemplate) ||
                !document.CanOfferGunArmor()) return;
            StageInventory(1, 1);
        }

        private void StageInventory(int pid, int quantity)
        {
            try
            {
                document.AddInventory(pid, quantity);
                RefreshInventory();
                if (inventory.Rows.Count != 0)
                    inventory.CurrentCell = inventory.Rows[inventory.Rows.Count - 1].Cells[1];
                MarkEdited();
            }
            catch (Exception error)
            {
                SetStatus(error.Message, true);
            }
        }

        private SaveInventoryItem SelectedInventoryItem()
        {
            return inventory.CurrentRow == null ? null : inventory.CurrentRow.Tag as SaveInventoryItem;
        }

        private void UpdateInventoryRemoval()
        {
            var item = SelectedInventoryItem();
            bool removable = document != null && item != null && document.CanRemoveInventory(item.Index);
            removeInventory.Enabled = removable;
            string detail = item == null ? "先選擇背包項目。" : removable
                ? "移除選到的整疊物品。儲存存檔後才會寫入。"
                : "已裝備、帶腳本、啟用中或內含物品的項目須先處理。";
            removeInventory.AccessibleDescription = detail;
            statusTip.SetToolTip(removeInventory, detail);
        }

        private void RemoveFromInventory()
        {
            if (document == null || !CommitPendingEdits())
                return;
            var item = SelectedInventoryItem();
            if (item == null || !document.CanRemoveInventory(item.Index))
            {
                SetStatus("請選擇可移除的背包項目。已裝備、帶腳本、啟用中或內含物品的項目須先處理。", true);
                return;
            }

            string target = String.IsNullOrWhiteSpace(document.SaveName) ? CurrentSlotId :
                document.SaveName + " (" + CurrentSlotId + ")";
            string question = String.Format("要從「{0}」的背包移除「{1}」× {2}（PID {3}）嗎？" +
                Environment.NewLine + "此操作會移除選到的整疊物品。按「儲存存檔」後才會寫入存檔。",
                target, item.Name, item.Quantity, item.Pid);
            if (MessageBox.Show(FindForm(), question, "移除背包物品", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            try
            {
                document.RemoveInventory(item.Index);
                RefreshInventory();
                if (inventory.Rows.Count > 0)
                    inventory.CurrentCell = inventory.Rows[Math.Min(item.Index, inventory.Rows.Count - 1)].Cells[1];
                MarkEdited();
                string message = HasUnsavedEdits ? "已從背包草稿移除「{0}」× {1}。按「儲存存檔」寫入。"
                    : "已捨棄尚未儲存的「{0}」× {1}，目前存檔沒有變更。";
                SetStatus(String.Format(message, item.Name, item.Quantity), false);
            }
            catch (Exception error)
            {
                SetStatus("移除背包物品失敗。" + error.Message, true);
            }
        }

        private void MarkEdited()
        {
            SetSaveState(HasUnsavedEdits ? "尚未儲存" : "已載入", false);
            SetStatus(HasUnsavedEdits ? "有尚未儲存的修改。按「儲存存檔」寫入目前這個槽位。" :
                "目前數值與存檔相同。", false);
            UpdateControls();
        }

        private bool WriteSave()
        {
            if (!CommitPendingEdits())
            {
                SetSaveState("請修正輸入", true);
                return false;
            }
            if (document == null)
                return true;
            if (!HasUnsavedEdits)
            {
                SetSaveState("沒有尚未儲存的變更", false);
                SetStatus("這次沒有寫入存檔。", false);
                return true;
            }

            string backup;
            string warning = null;
            try
            {
                if (document.HasPartyChanges && !ConfirmPartySave()) return false;
                backup = SaveRepository.Save(catalog, document, backupRoot);
            }
            catch (PartyStorage.CleanupException error)
            {
                backup = error.Backup;
                warning = error.Message;
            }
            catch (Exception error)
            {
                SetSaveState("儲存失敗", true);
                SetStatus(error.Message, true);
                MessageBox.Show(FindForm(), error.Message, "無法儲存存檔", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            bool written = !String.IsNullOrEmpty(backup);
            string caption = written ? "已儲存" : "沒有尚未儲存的變更";
            string target = String.IsNullOrWhiteSpace(document.SaveName) ? CurrentSlotId :
                document.SaveName + " (" + CurrentSlotId + ")";
            string message = written ? "已儲存「" + target + "」。備份位置 " + backup :
                "這次沒有寫入存檔。";
            try
            {
                DisplayDocument(SaveRepository.Open(catalog, CurrentSlotId), CurrentSlotId);
                SetSaveState(warning == null ? caption : "已儲存，清理未完成", warning != null);
                SetStatus(warning ?? message, warning != null);
            }
            catch (Exception error)
            {
                DisplayDocument(null, null);
                SetSaveState(caption + "，重新讀取失敗", true);
                SetStatus(message + " 重新讀取失敗。請按「重新整理」。" + error.Message, true);
            }
            return true;
        }

        private void SetSaveState(string message, bool error)
        {
            saveState.Text = message;
            saveState.ForeColor = error ? Color.Firebrick : Color.FromArgb(41, 83, 79);
        }

        private void SetStatus(string message, bool error)
        {
            status.Text = message;
            status.AccessibleDescription = message;
            status.ForeColor = error ? Color.Firebrick : Color.FromArgb(68, 89, 94);
            statusTip.SetToolTip(status, message);
        }

        private void UpdateControls()
        {
            slots.Enabled = catalog != null && slots.Items.Count != 0;
            reload.Enabled = catalog != null;
            details.Enabled = document != null;
            save.Enabled = document != null;
            save.BackColor = HasUnsavedEdits ? Color.FromArgb(13, 112, 106) : Color.FromArgb(227, 235, 234);
            save.ForeColor = HasUnsavedEdits ? Color.White : Color.FromArgb(37, 72, 69);
            var item = availableItems.SelectedItem as ItemTemplate;
            bool container = item != null && item.Kind == 1;
            addQuantity.Maximum = container ? 1 : 9999;
            add.Enabled = document != null && item != null && document.CanAddInventory(item.Pid);
            addQuantity.Enabled = add.Enabled;
            UpdateInventoryRemoval();
            if (document == null)
                addHint.Text = String.Empty;
            else if (item == null)
                addHint.Text = "找不到符合的物品。";
            else if (!add.Enabled)
                addHint.Text = "此物品的原型或腳本需要由遊戲建立，或尚未套用到遊戲。";
            else
                addHint.Text = container ? "一次可加入 1 個空容器。" : String.Empty;
            addHint.Visible = addHint.Text.Length != 0;
            bool tribal = document != null && document.NeedsGunAnimation(item);
            bool offer = tribal && document.CanOfferGunArmor();
            gunNote.Visible = tribal;
            gunNote.Text = !tribal ? "" : document.Inventory.Any(x => x.Pid == 1)
                ? "背包已有皮甲。儲存後進遊戲讀檔，先穿上皮甲，再重新裝備槍枝。"
                : "部落外觀缺少射擊動作。可先穿上皮甲再裝槍，或取得避難所服後再用槍。";
            addGunArmor.Visible = addGunArmor.Enabled = offer;
        }
    }
}
