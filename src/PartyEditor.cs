using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Member = FalloutItemEditor.SaveDocument.PartyMember;

namespace FalloutItemEditor
{
    public sealed partial class SaveEditorView
    {
        private enum PartySection { State, Stats, Bonuses, Skills, Perks, Bag, Growth, Tactics }
        private static readonly string[] SectionNames = { "狀態", "屬性", "屬性加成", "技能", "特長", "背包與裝備", "成長", "戰鬥設定" };
        private readonly TabPage partyPage = new TabPage("隊友");
        private readonly ComboBox partyPicker = new ComboBox();
        private readonly Label partySummary = Caption("");
        private readonly Label partyNotice = Caption("");
        private readonly TabControl partyTabs = new TabControl();
        private readonly DataGridView partyGrid = new DataGridView();
        private readonly TableLayoutPanel partyPanel = NewTable(2, 2);
        private readonly FlowLayoutPanel partyBar = new FlowLayoutPanel();
        private readonly TableLayoutPanel tacticPanel = NewTable(3, 0);
        private readonly TextBox partyHelp = new TextBox();
        private Member member;
        private bool loadingParty;
        private PartySection section;
        private readonly Dictionary<int, Dictionary<string, string>> partyOriginal = new Dictionary<int, Dictionary<string, string>>();

        private void BuildPartyPage()
        {
            var pane = NewTable(1, 3);
            pane.Padding = new Padding(6, 4, 6, 4);
            pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var top = NewTable(3, 1);
            top.AutoSize = true;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.Controls.Add(Caption("在隊成員"), 0, 0);
            ConfigureCombo(partyPicker, "在隊成員");
            top.Controls.Add(partyPicker, 1, 0);
            top.Controls.Add(partySummary, 2, 0);
            partySummary.ForeColor = Color.FromArgb(13, 93, 90);
            pane.Controls.Add(top, 0, 0);
            partyNotice.ForeColor = Color.FromArgb(90, 72, 35);
            pane.Controls.Add(partyNotice, 0, 1);
            partyTabs.Dock = DockStyle.Fill;
            partyTabs.AccessibleName = "隊友資料";
            foreach (string category in SectionNames) partyTabs.TabPages.Add(category);
            // Populate the first table even before the hidden tab has a window handle.
            partyTabs.SelectedIndex = 0;
            pane.Controls.Add(partyTabs, 0, 2);
            partyPage.Controls.Add(pane);
            partyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            partyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            partyPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            partyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ConfigureGrid(partyGrid, "隊友數值");
            partyPanel.Controls.Add(partyGrid, 0, 0);
            partyHelp.Dock = DockStyle.Fill;
            partyHelp.ReadOnly = true;
            partyHelp.Multiline = true;
            partyHelp.TabStop = false;
            partyHelp.ScrollBars = ScrollBars.Vertical;
            partyHelp.AccessibleName = "目前欄位說明";
            partyHelp.BorderStyle = BorderStyle.None;
            partyHelp.BackColor = Color.FromArgb(244, 248, 248);
            partyHelp.ForeColor = Color.FromArgb(35, 69, 69);
            partyHelp.Margin = new Padding(10, 6, 6, 6);
            partyPanel.Controls.Add(partyHelp, 1, 0);
            partyBar.AutoSize = true;
            partyBar.Dock = DockStyle.Fill;
            partyPanel.Controls.Add(partyBar, 0, 1);
            partyPanel.SetColumnSpan(partyBar, 2);
            BuildGearBar();
            tacticPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tacticPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
            tacticPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tacticPanel.AutoScroll = true;
            partyTabs.TabPages[(int)PartySection.Tactics].Controls.Add(tacticPanel);
            partyTabs.TabPages[0].Controls.Add(partyPanel);

            partyPicker.SelectedIndexChanged += delegate {
                if (loadingParty) return;
                if (!FinishPartyEdit())
                {
                    loadingParty = true;
                    partyPicker.SelectedItem = member;
                    loadingParty = false;
                    return;
                }
                member = partyPicker.SelectedItem as Member;
                ShowPartySection(0);
            };
            partyTabs.Deselecting += delegate(object sender, TabControlCancelEventArgs e) {
                if (!loadingParty && !FinishPartyEdit()) e.Cancel = true;
            };
            partyTabs.SelectedIndexChanged += delegate { if (!loadingParty) ShowPartySection(0); };
            partyGrid.CurrentCellChanged += delegate { if (!loadingParty) ShowPartyHelp(); };
            partyGrid.EditingControlShowing += delegate(object sender, DataGridViewEditingControlShowingEventArgs e) {
                if (partyGrid.CurrentCell != null) SetFieldHelp(e.Control, partyGrid.CurrentCell.ToolTipText);
            };
            partyGrid.CellValidating += delegate(object sender, DataGridViewCellValidatingEventArgs e) {
                if (!loadingParty && e.RowIndex >= 0 && e.ColumnIndex == 1 && partyGrid.IsCurrentCellInEditMode)
                    e.Cancel = !UpdatePartyValue(e.RowIndex, e.FormattedValue);
            };
            partyGrid.CellEndEdit += delegate(object sender, DataGridViewCellEventArgs e) {
                if (loadingParty || member == null || e.RowIndex < 0 || e.RowIndex >= partyGrid.RowCount) return;
                var row = partyGrid.Rows[e.RowIndex];
                row.ErrorText = "";
                row.Cells[1].Value = section == PartySection.Bag ? member.Inventory[e.RowIndex].Quantity :
                    NumbersFor(member, section)[e.RowIndex].Value;
                ShowPartyHelp();
            };
        }

        private void DisplayParty()
        {
            loadingParty = true;
            int retained = member == null ? -1 : member.Id;
            try
            {
                partyGrid.CancelEdit();
                partyGrid.Rows.Clear();
                partyPicker.Items.Clear();
                partyOriginal.Clear();
                member = null;
                if (catalog == null || catalog.GameNumber != 2)
                {
                    details.TabPages.Remove(partyPage);
                    return;
                }
                if (!details.TabPages.Contains(partyPage)) details.TabPages.Add(partyPage);
                if (document != null)
                    foreach (var entry in document.Party)
                    {
                        partyPicker.Items.Add(entry);
                        partyOriginal.Add(entry.Id, DescribeParty(entry));
                        if (entry.Id == retained) member = entry;
                    }
                if (member == null && partyPicker.Items.Count > 0) member = (Member)partyPicker.Items[0];
                partyPicker.SelectedItem = member;
                partyPicker.Enabled = partyTabs.Visible = member != null;
                partySummary.Text = member == null ? "沒有可編輯的在隊成員" : "";
                partyNotice.Text = document == null ? "請選擇存檔。" : document.PartyNote;
                if (member == null) return;
            }
            finally { loadingParty = false; }
            ShowPartySection(0);
        }

        private static IList<SaveNumber> NumbersFor(Member target, PartySection category)
        {
            switch (category)
            {
                case PartySection.State: return target.State;
                case PartySection.Stats: return target.Stats;
                case PartySection.Bonuses: return target.Bonuses;
                case PartySection.Skills: return target.Skills;
                case PartySection.Perks: return target.Perks;
                case PartySection.Growth: return target.Growth;
                default: throw new InvalidOperationException("請先選擇數值欄位。");
            }
        }

        private void UpdatePartySummary()
        {
            int dirty = document.Party.Count(m => m.IsDirty);
            partySummary.Text = String.Format("生命 {0} / {1}     背包 {2} 項     裝備 {3} 件     {4}",
                member.State[0].Value, member.MaxHp, member.Inventory.Count, member.Equipment.Count,
                dirty == 0 ? "只編輯選定隊友" : dirty + " 名隊友尚未儲存");
        }

        private void ShowPartySection(int selected)
        {
            if (member == null || partyTabs.SelectedIndex < 0) return;
            loadingParty = true;
            partyPanel.SuspendLayout();
            try
            {
                UpdatePartySummary();
                section = (PartySection)partyTabs.SelectedIndex;
                bool bag = section == PartySection.Bag;
                partyGrid.Rows.Clear();
                partyGrid.Columns.Clear();
                if (section == PartySection.Tactics)
                {
                    ShowTactics();
                    return;
                }
                partyTabs.SelectedTab.Controls.Add(partyPanel);
                partyBar.Visible = bag;
                partyGrid.AccessibleName = member.Name + "的" + SectionNames[(int)section];
                if (bag)
                {
                    partyNotice.Text = "先選物品再換裝。隊友會依戰術改用其他武器，無法使用的動作會在換裝時提醒。";
                    FillGear();
                }
                else
                {
                    partyNotice.Text = section == PartySection.Growth ? member.GrowthNote :
                        section == PartySection.Skills ? "輸入目標百分比，最高 200%。屬性和眼傷會影響技能，建議先設定屬性。" :
                        section == PartySection.Perks ? "有加成的特長會連動數值。裝備提供的效果請到「背包與裝備」換裝，避免重複加成。" :
                        section == PartySection.Bonuses ? "加成包含已穿戴的護甲效果。換裝時會扣除舊護甲，再加上新護甲。" :
                        section == PartySection.State ? "生命值請填數字。傷勢填 0 表示健康，填 1 表示受傷。" :
                        "數值和加成分開保存。隊友自然升階時，遊戲可能用新階段的能力取代目前數值。";
                    AddColumn(partyGrid, "項目", 44, true);
                    AddColumn(partyGrid, section == PartySection.Skills ? "目標 (%)" : "數值", 18, false);
                    AddColumn(partyGrid, "原值", 16, true);
                    AddColumn(partyGrid, "可填範圍", 22, true);
                    foreach (var number in NumbersFor(member, section))
                    {
                        string key = FieldKey(section, number);
                        bool locked = section == PartySection.Growth && !member.CanGrow;
                        string range = number.Minimum + "～" + number.Maximum;
                        if (section == PartySection.Growth && number.Index == 0 && !locked)
                            range = (number.Maximum > 2 ? "0～" + (number.Maximum - 2) + " 或 " :
                                number.Maximum == 2 ? "0 或 " : "") + number.Maximum;
                        var row = partyGrid.Rows[partyGrid.Rows.Add(number.Name, number.Value, partyOriginal[member.Id][key],
                            locked ? "無成長" : range)];
                        row.Tag = number;
                        row.Cells[1].ReadOnly = locked;
                        string text = PartyDescription(number);
                        foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = text;
                        StylePartyValue(row);
                    }
                }
                if (partyGrid.RowCount != 0)
                    partyGrid.CurrentCell = partyGrid.Rows[Math.Min(Math.Max(selected, 0), partyGrid.RowCount-1)].Cells[0];
            }
            finally
            {
                partyPanel.ResumeLayout(true);
                loadingParty = false;
            }
            ShowPartyHelp();
        }

        private void ShowPartyHelp()
        {
            var cell = partyGrid.CurrentCell;
            string help = cell == null ? "背包是空的。按「加入物品」可以挑選武器、彈藥或補給。" : cell.ToolTipText;
            partyHelp.Text = help.Replace("\r", "").Replace("\n", Environment.NewLine);
            if (section == PartySection.Bag) UpdateGearButtons();
        }

        private static void StylePartyValue(DataGridViewRow row)
        {
            row.Cells[1].Style.BackColor = row.Cells[1].ReadOnly ? Color.Gainsboro :
                Convert.ToString(row.Cells[1].Value) == Convert.ToString(row.Cells[2].Value)
                ? Color.FromArgb(233, 247, 244) : Color.FromArgb(255, 235, 186);
        }

        private bool FinishPartyEdit()
        {
            if (loadingParty || !partyGrid.IsCurrentCellInEditMode || member == null) return true;
            var cell = partyGrid.CurrentCell;
            if (!UpdatePartyValue(cell.RowIndex, cell.EditedFormattedValue)) return false;
            partyGrid.CancelEdit();
            cell.Value = section == PartySection.Bag ? member.Inventory[cell.RowIndex].Quantity :
                NumbersFor(member, section)[cell.RowIndex].Value;
            if (section != PartySection.Bag) StylePartyValue(cell.OwningRow);
            return true;
        }

        private bool UpdatePartyValue(int index, object input)
        {
            var row = partyGrid.Rows[index];
            if (row.Cells[1].ReadOnly) return true;
            try
            {
                if (section == PartySection.Bag)
                {
                    int before = member.Inventory[index].Quantity;
                    int after = ParseValue(input, before, 1, 9999);
                    if (before == after) return true;
                    member.SetQuantity(index, after);
                    UpdateGearButtons();
                }
                else
                {
                    var field = NumbersFor(member, section)[index];
                    int value = ParseValue(input, field.Value, field.Minimum, field.Maximum);
                    if (value == field.Value) return true;
                    switch (section)
                    {
                        case PartySection.Stats: member.SetStat(index, value); break;
                        case PartySection.Bonuses: member.SetBonus(index, value); break;
                        case PartySection.Skills: member.SetSkill(index, value); break;
                        case PartySection.Perks: member.SetPerk(index, value); break;
                        case PartySection.Growth: member.SetGrowth(index, value); break;
                        case PartySection.State: member.SetState(index, value); break;
                    }
                    row.Cells[1].Style.BackColor = value.ToString() == Convert.ToString(row.Cells[2].Value) ?
                        Color.FromArgb(233, 247, 244) : Color.FromArgb(255, 235, 186);
                }
                row.ErrorText = "";
                UpdatePartySummary();
                MarkEdited();
                return true;
            }
            catch (Exception error) { return RejectEdit(row, error); }
        }

        private string PartyDescription(SaveNumber row)
        {
            int i = row.Index;
            switch (section)
            {
                case PartySection.Skills:
                    return row.Name + "\n" + document.MemberSkillHelp(i) + "\n這名隊友目前最少 " + row.Minimum +
                        "%，最多可填 200%。填 150 就是 150%，不消耗主角的技能點數。";
                case PartySection.State:
                    if (i >= 3) return SaveDocument.ConditionDescription(document.BodyConditions[i-3])
                        .Replace("勾選代表受傷。取消勾選可解除這處傷勢", "填 1 代表受傷，填 0 可解除這處傷勢");
                    return row.Name + "\n" + (i == 0 ? "調整現在的血量，最高到這名隊友的生命上限。要提高上限，請改「屬性」或「屬性加成」的最大生命值。" :
                        "填 0 可清掉目前劑量，不會補回已失去的生命，也不會取消已排定的事件。");
                case PartySection.Perks:
                    if (i == 62 || i == 63 || i == 68 || i == 69 || i == 72)
                        return row.Name + "\n這格會額外套用護甲的能力加成，不會加入或穿戴護甲。若已穿戴同款裝備，兩份加成會疊加。要換裝請到「背包與裝備」。";
                    if (i == 51 || i == 52 || i == 92 || (i >= 84 && i <= 90))
                        return row.Name + "\n這項遊戲效果主要用於主角。更改隊友紀錄不會開放主角的選單、升級或改動基本能力。";
                    return document.PerkDescription(row) + "\n隊友只會套用遊戲支援的效果。";
                case PartySection.Growth:
                    return row.Name + "\n" + (i == 0 ? "填 0 從第一階段開始計算。填到上限，遊戲會停止後續自然成長。改階段不會直接換掉現在的能力。" :
                        i == 1 ? "這是主角升級時，這名隊友符合成長條件的累計次數。遊戲還會檢查機率，改次數不保證立刻升階。" :
                        "1 表示這一輪已提前升階，遊戲會跳過同一輪的再次成長。填 0 可清除此紀錄。");
                default:
                    bool bonus = section == PartySection.Bonuses;
                    if (i == 7) return "最大生命值\n基礎值加上加成決定血量上限，遊戲最多計入 999 點。調高上限後可回「狀態」補血。";
                    if (i == 4) return "智力\n影響隊友的科學、維修、急救和醫療。主角升級時取得的技能點數不受影響。";
                    if (i == 33 || i == 34) return row.Name + "\n" + (i == 33 ? "年齡會隨遊戲年份增加。" :
                        "0 代表男性，1 代表女性。改數字不會替換隊友的外觀和專屬動作。");
                    return document.StatDescription(row, bonus).Replace("遊戲重算最大生命值時也會看基礎力量。\n", "")
                        .Replace("「雜項」", "「狀態」").Replace("遊戲內基本屬性改變時，這項基礎值可能會重算。", "遊戲自然升階可能取代這項數值。");
            }
        }
    }
}
