using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    internal sealed class SaveTargetDialog : Form
    {
        private readonly ComboBox slotPicker = new ComboBox();
        private readonly NumericUpDown quantity = new NumericUpDown();
        private readonly Label slotInfo = new Label();
        private readonly TextBox saveFile = new TextBox();
        private readonly string dataRoot;
        private readonly Button confirm = new Button();

        public SaveSlot SelectedSlot { get { return slotPicker.SelectedItem as SaveSlot; } }
        public int Quantity { get { return Decimal.ToInt32(quantity.Value); } }

        public SaveTargetDialog(string gameTitle, GameCatalog catalog, WorkshopItem item,
            IList<SaveSlot> slots, bool applyFirst)
        {
            dataRoot = catalog.DataRoot;
            Text = "加入存檔";
            Font = new Font("Microsoft JhengHei UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(655, 330);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 8,
                Padding = new Padding(18)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var name = new TextBox
            {
                Text = String.Format(CultureInfo.CurrentCulture, "{0}　·　{1}（PID {2}）",
                    gameTitle, item.Name, item.Pid),
                ReadOnly = true,
                AccessibleName = "要加入的物品",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10)
            };
            layout.Controls.Add(name, 0, 0);
            layout.SetColumnSpan(name, 2);

            var gamePath = new TextBox { Text = catalog.GameRoot };
            ConfigurePath(gamePath, "遊戲資料夾");
            layout.Controls.Add(Caption("遊戲資料夾"), 0, 1);
            layout.Controls.Add(gamePath, 1, 1);

            slotPicker.AccessibleName = "目標存檔槽";
            slotPicker.DropDownStyle = ComboBoxStyle.DropDownList;
            slotPicker.Dock = DockStyle.Fill;
            slotPicker.Margin = new Padding(0, 3, 0, 2);
            foreach (SaveSlot slot in slots)
                slotPicker.Items.Add(slot);
            layout.Controls.Add(Caption("目標存檔"), 0, 2);
            layout.Controls.Add(slotPicker, 1, 2);

            slotInfo.Text = "請選擇要寫入的存檔。";
            slotInfo.AutoEllipsis = true;
            slotInfo.Dock = DockStyle.Fill;
            slotInfo.ForeColor = Color.DimGray;
            layout.Controls.Add(slotInfo, 1, 3);
            ConfigurePath(saveFile, "存檔位置");
            layout.Controls.Add(Caption("存檔位置"), 0, 4);
            layout.Controls.Add(saveFile, 1, 4);

            quantity.AccessibleName = "加入數量";
            quantity.AutoSize = false;
            quantity.Width = 110;
            quantity.Minimum = 1;
            quantity.Maximum = 9999;
            quantity.Value = 1;
            quantity.Anchor = AnchorStyles.Left;
            quantity.Margin = new Padding(0, 3, 0, 4);
            layout.Controls.Add(Caption("數量"), 0, 5);
            layout.Controls.Add(quantity, 1, 5);

            var actionNote = new Label
            {
                Text = applyFirst
                    ? "確認後會先將目前的物品專案套用到遊戲，再備份您選擇的存檔並加入物品。"
                    : "確認後會備份您選擇的存檔，並將物品加入該角色的背包。",
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray,
                TextAlign = ContentAlignment.MiddleLeft
            };
            layout.Controls.Add(actionNote, 0, 6);
            layout.SetColumnSpan(actionNote, 2);

            var controls = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = Padding.Empty,
                WrapContents = false
            };
            confirm.Text = applyFirst ? "套用並加入" : "加入並儲存";
            confirm.Enabled = false;
            confirm.AutoSize = true;
            confirm.MinimumSize = new Size(94, 31);
            confirm.DialogResult = DialogResult.OK;
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
            controls.Controls.Add(confirm);
            controls.Controls.Add(cancel);
            layout.Controls.Add(controls, 0, 7);
            layout.SetColumnSpan(controls, 2);
            AcceptButton = confirm;
            CancelButton = cancel;
            slotPicker.SelectedIndex = -1;
            ActiveControl = slotPicker;
            slotPicker.SelectedIndexChanged += delegate { UpdateSelection(); };
        }

        private static void ConfigurePath(TextBox field, string caption)
        {
            field.ReadOnly = true;
            field.AccessibleName = caption;
            field.Dock = DockStyle.Fill;
            field.Margin = new Padding(0, 3, 0, 5);
        }

        private static Label Caption(string label)
        {
            return new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 12, 4)
            };
        }

        private void UpdateSelection()
        {
            SaveSlot slot = SelectedSlot;
            confirm.Enabled = slot != null;
            saveFile.Text = slot == null ? String.Empty : Path.Combine(dataRoot, "SAVEGAME", slot.Id, "SAVE.DAT");
            saveFile.AccessibleDescription = saveFile.Text;
            slotInfo.Text = slot == null ? "請選擇要寫入的存檔。"
                : String.Format(CultureInfo.CurrentCulture, "角色 {0}　·　{1:g}", slot.PlayerName, slot.Modified);
            slotInfo.AccessibleDescription = slotInfo.Text;
        }
    }
}
