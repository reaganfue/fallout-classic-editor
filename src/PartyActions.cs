using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Member = FalloutItemEditor.SaveDocument.PartyMember;

namespace FalloutItemEditor
{
    public sealed partial class SaveEditorView
    {
        private readonly Button gearRight = new Button(), gearLeft = new Button(), gearArmor = new Button(),
            gearOff = new Button(), gearAmmo = new Button(), gearRemove = new Button();

        private void BuildGearBar()
        {
            GearButton(new Button(), "加入物品", -1);
            GearButton(gearRight, "裝到右手", 1);
            GearButton(gearLeft, "裝到左手", 2);
            GearButton(gearArmor, "穿上護甲", 3);
            GearButton(gearOff, "卸下", 0);
            GearButton(gearAmmo, "調整彈藥", -2);
            GearButton(gearRemove, "移除", -3);
        }

        private void GearButton(Button button, string title, int action)
        {
            ConfigureButton(button, title, action == -1);
            partyBar.Controls.Add(button);
            button.Click += delegate {
                if (member == null || section != PartySection.Bag || !FinishPartyEdit()) return;
                int row = partyGrid.CurrentCell == null ? -1 : partyGrid.CurrentCell.RowIndex;
                try
                {
                    if (action == -1)
                    {
                        if (!EditGear(-1)) return;
                        row = member.Inventory.Count - 1;
                    }
                    else if (row < 0) return;
                    else if (action == -2)
                    {
                        if (!EditGear(row)) return;
                    }
                    else if (action == -3)
                    {
                        var item = member.Inventory[row];
                        if (MessageBox.Show(FindForm(), "從" + member.Name + "的背包移除「" + item.Name + "」× " +
                            item.Quantity + "？\n儲存前可以放棄草稿。", "移除隊友物品", MessageBoxButtons.OKCancel,
                            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                        member.RemoveItem(row);
                    }
                    else member.Equip(row, action);
                    ShowPartySection(row);
                    MarkEdited();
                }
                catch (Exception e) { SetStatus(e.Message, true); }
            };
        }

        private void FillGear()
        {
            AddColumn(partyGrid, "物品", 42, true);
            AddColumn(partyGrid, "數量", 12, false);
            AddColumn(partyGrid, "位置", 14, true);
            AddColumn(partyGrid, "彈藥", 32, true);
            foreach (var item in member.Inventory)
            {
                int i = item.Index;
                var ammo = catalog.FindItemPrototype(member.AmmoPid(i));
                int rounds = member.Rounds(i);
                string load = rounds < 0 ? "" : rounds + "/" + member.MaxRounds(i) + (ammo == null ? "" : " " + ammo.Name);
                var row = partyGrid.Rows[partyGrid.Rows.Add(item.Name, item.Quantity, member.Position(i), load)];
                row.Tag = item;
                row.Cells[1].ReadOnly = !item.CanChangeQuantity;
                if (item.CanChangeQuantity) row.Cells[1].Style.BackColor = Color.FromArgb(233, 247, 244);
                string hint = member.Protected(item) ? "有腳本、容器內容或進行中的效果，請在遊戲處理。" :
                    item.IsEquipped ? "先卸下，才能移除或修改數量。" :
                    item.Kind == 1 ? "容器只能逐件加入。" :
                    item.Kind == 4 ? "數量是整疊的包數。調整彈藥只改其中一包的剩餘發數。" :
                    item.Kind == 3 ? "右手是隊友使用的武器。整疊武器請先改為單件或另加一件。" : "點選數量可直接修改。";
                string help = hint + "\n" + HoverHelp.Item(catalog.FindItemPrototype(item.Pid));
                foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = help;
            }
        }

        private void UpdateGearButtons()
        {
            var item = partyGrid.CurrentRow == null ? null : partyGrid.CurrentRow.Tag as SaveInventoryItem;
            bool editable = item != null && !member.Protected(item);
            bool single = editable && item.Quantity == 1;
            gearRight.Enabled = single && item.Kind == 3 && member.Position(item.Index) != "右手";
            gearLeft.Enabled = single && item.Kind == 3 && member.Position(item.Index) != "左手";
            gearArmor.Enabled = single && item.Kind == 0 && !item.IsEquipped;
            gearOff.Enabled = single && item.IsEquipped;
            gearAmmo.Enabled = editable && member.MaxRounds(item.Index) > 0;
            gearRemove.Enabled = editable && item.CanRemove;
        }

        private Form PartyDialog(string title, int width, int height)
        {
            return new Form { Text = title, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Font,
                ClientSize = new Size(width, height), MinimumSize = new Size(width, height) };
        }

        private static void DialogButtons(Form form, Button ok, string title)
        {
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true, Padding = new Padding(8) };
            var cancel = new Button();
            ConfigureButton(ok, title, true);
            ConfigureButton(cancel, "取消", false);
            cancel.DialogResult = DialogResult.Cancel;
            ok.DialogResult = DialogResult.OK;
            actions.Controls.Add(cancel);
            actions.Controls.Add(ok);
            form.Controls.Add(actions);
            form.CancelButton = cancel;
        }

        private bool EditGear(int index)
        {
            bool adding = index < 0;
            bool box = !adding && member.Inventory[index].Kind == 4;
            using (var dialog = PartyDialog(member.Name + (adding ? " · 加入物品" : " · 調整彈藥"), 550, 302))
            {
                var body = NewTable(1, 5);
                body.Padding = new Padding(12);
                for (int i = 0; i < 4; ++i) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                dialog.Controls.Add(body);
                var ok = new Button();
                DialogButtons(dialog, ok, adding ? "加入背包" : "套用到草稿");
                var search = new TextBox { Dock = DockStyle.Fill, AccessibleName = "搜尋名稱或編號" };
                var options = new ComboBox();
                ConfigureCombo(options, adding ? "加入物品" : "彈藥種類");
                var quantity = new NumericUpDown { Minimum = !adding && !box ? 0 : 1, Maximum = adding ? 9999 : member.MaxRounds(index),
                    AccessibleName = adding ? "數量" : "發數" };
                quantity.Value = adding ? 1 : Math.Max(quantity.Minimum, Math.Min(quantity.Maximum, member.Rounds(index)));
                var info = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
                    ScrollBars = ScrollBars.Vertical, AccessibleName = "物品說明" };
                body.Controls.Add(Caption(adding ? "輸入物品名稱或編號搜尋" : member.Inventory[index].Name + " · 直接指定剩餘發數，背包存量不變。"), 0, 0);
                if (adding) body.Controls.Add(search, 0, 1);
                body.Controls.Add(options, 0, 2);
                var countRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
                countRow.Controls.Add(Caption(adding ? "數量" : (box ? "其中一包的剩餘發數" : "彈匣內發數") + "（最多 " + quantity.Maximum + "）"));
                countRow.Controls.Add(quantity);
                body.Controls.Add(countRow, 0, 3);
                body.Controls.Add(info, 0, 4);
                var available = adding ? catalog.InventoryItems.Where(i => member.Body.CanAddInventory(i.Pid)).ToArray() :
                    box ? new[] { catalog.FindItemPrototype(member.Inventory[index].Pid) } : member.AmmoTypes(index).ToArray();
                int wanted = adding || box ? -1 : member.AmmoPid(index);
                HoverHelp.Bind(options, obj => HoverHelp.Item(obj as ItemTemplate));
                Action refresh = delegate {
                    var item = options.SelectedItem as ItemTemplate;
                    ok.Enabled = item != null;
                    if (adding) quantity.Maximum = item != null && item.Kind == 1 ? 1 : 9999;
                    info.Text = item == null ? "沒有符合條件的可用物品。" :
                        HoverHelp.Item(item).Replace("\r", "").Replace("\n", Environment.NewLine);
                };
                options.SelectedIndexChanged += delegate { refresh(); };
                Action filter = delegate {
                    options.BeginUpdate();
                    options.Items.Clear();
                    foreach (var item in available)
                        if (item.ToString().IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                            options.Items.Add(item);
                    if (options.Items.Count > 0)
                        options.SelectedIndex = Math.Max(0, options.Items.Cast<ItemTemplate>().ToList().FindIndex(x => x.Pid == wanted));
                    options.EndUpdate();
                    refresh();
                };
                search.TextChanged += delegate { filter(); };
                filter();
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK || options.SelectedItem == null) return false;
                int pid = ((ItemTemplate)options.SelectedItem).Pid;
                if (adding) member.AddItem(pid, (int)quantity.Value);
                else member.SetAmmo(index, (int)quantity.Value, pid);
                return true;
            }
        }

        private static string OptionText(SaveSelection setting)
        {
            var current = setting.Options.FirstOrDefault(o => o.Id == setting.Value);
            return current == null ? "沿用遊戲設定（" + setting.Value + "）" : current.Name;
        }

        private void ShowTactics()
        {
            partyNotice.Text = member.Combat.Note;
            tacticPanel.SuspendLayout();
            try
            {
                while (tacticPanel.Controls.Count != 0)
                {
                    var control = tacticPanel.Controls[0];
                    statusTip.SetToolTip(control, null);
                    tacticPanel.Controls.Remove(control);
                    control.Dispose();
                }
                tacticPanel.RowStyles.Clear();
                tacticPanel.RowCount = 0;
                foreach (var setting in member.Tactics)
                {
                    int index = setting.Index;
                    tacticPanel.RowCount++;
                    tacticPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    var combo = new ComboBox();
                    ConfigureCombo(combo, setting.Name);
                    foreach (var option in setting.Options) combo.Items.Add(new Choice(option.Id, option.Name));
                    int currentIndex = combo.Items.Cast<Choice>().ToList().FindIndex(o => o.Id == setting.Value);
                    if (currentIndex < 0) currentIndex = combo.Items.Add(new Choice(setting.Value, OptionText(setting)));
                    combo.SelectedIndex = currentIndex;
                    combo.Enabled = combo.Items.Count > 1;
                    string help = member.Combat.Help(index);
                    SetFieldHelp(combo, help);
                    var label = Caption(setting.Name);
                    SetFieldHelp(label, help);
                    var text = Caption(help);
                    text.MaximumSize = new Size(550, 0);
                    tacticPanel.Controls.Add(label, 0, index);
                    tacticPanel.Controls.Add(combo, 1, index);
                    tacticPanel.Controls.Add(text, 2, index);
                    combo.SelectionChangeCommitted += delegate {
                        if (loadingParty || combo.SelectedItem == null) return;
                        try
                        {
                            member.SetCombat(index, ((Choice)combo.SelectedItem).Id);
                            MarkEdited();
                            UpdatePartySummary();
                        }
                        catch (Exception error) { SetStatus(error.Message, true); }
                        if (IsHandleCreated) BeginInvoke((Action)delegate {
                            if (!IsDisposed && member != null && section == PartySection.Tactics) ShowTactics();
                        });
                    };
                }
            }
            finally { tacticPanel.ResumeLayout(true); }
        }

        private static string FieldKey(PartySection group, SaveNumber row)
        {
            return SectionNames[(int)group] + " · " + row.Name + " [" + (row.Index + 1) + "]";
        }

        private Dictionary<string,string> DescribeParty(Member target)
        {
            var values = new Dictionary<string,string>();
            foreach (PartySection group in Enum.GetValues(typeof(PartySection)))
            {
                if (group == PartySection.Tactics || group == PartySection.Bag) continue;
                foreach (var row in NumbersFor(target, group)) values.Add(FieldKey(group, row), row.Value.ToString());
            }
            foreach (var item in target.Inventory)
            {
                int i = item.Index;
                int pid = target.AmmoPid(i);
                var ammo = pid > 0 ? catalog.FindItemPrototype(pid) : null;
                string detail = target.Position(i) + " × " + item.Quantity;
                if (target.MaxRounds(i) > 0) detail += "　" + (ammo == null ? "" : ammo.Name) + target.Rounds(i) + " 發";
                values.Add("背包 · " + item.Name + " [" + (item.AddedRecord == null ? item.Offset.ToString() :
                    "+" + PrototypeFields.Read(item.AddedRecord, 4)) + "]", detail);
            }
            foreach (var item in target.Tactics.Take(1)) values.Add("戰鬥 · " + item.Name, OptionText(item));
            foreach (var item in target.Combat.StoredTactics()) values.Add("自訂戰術 · " + item.Key, item.Value);
            return values;
        }

        private bool ConfirmPartySave()
        {
            var lines = new List<string>();
            foreach (var entry in document.Party.Where(p => p.IsDirty))
            {
                var old = partyOriginal[entry.Id];
                var current = DescribeParty(entry);
                lines.Add("【" + entry.Name + "】");
                foreach (string key in old.Keys.Union(current.Keys))
                {
                    string a, b;
                    if (!old.TryGetValue(key, out a)) a = "未持有";
                    if (!current.TryGetValue(key, out b)) b = "移除";
                    if (a != b) lines.Add(key.Substring(0, key.LastIndexOf(" [", StringComparison.Ordinal) < 0 ?
                        key.Length : key.LastIndexOf(" [", StringComparison.Ordinal)) + "　" + a + " → " + b);
                }
                lines.Add("");
            }
            using (var form = PartyDialog("確認寫入 " + CurrentSlotId, 635, 374))
            {
                var preview = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
                    BackColor = Color.White, Text = String.Join(Environment.NewLine, lines), AccessibleName = "隊友差異" };
                form.Controls.Add(preview);
                var title = Caption("核對隊友變更。其他分頁的草稿也會一起儲存，完成後請在遊戲重新讀取此槽。");
                title.Dock = DockStyle.Top;
                title.Padding = new Padding(8);
                form.Controls.Add(title);
                DialogButtons(form, new Button(), "備份並儲存");
                return form.ShowDialog(FindForm()) == DialogResult.OK;
            }
        }
    }
}
