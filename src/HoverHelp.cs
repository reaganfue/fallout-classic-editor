using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    internal static class HoverHelp
    {
        public static string Item(ItemTemplate item)
        {
            return item == null ? "" : Item(item.Name, item.Description, item.Kind, item.Data);
        }

        public static string Item(string name, string description, int kind, byte[] data)
        {
            string text = name;
            if (kind == 3 && data != null && data.Length >= 122)
            {
                text += String.Format("\n傷害 {0}–{1}　主攻擊距離 {2}　消耗 {3} AP　力量需求 {4}",
                    PrototypeFields.Read(data, 0x3D), PrototypeFields.Read(data, 0x41),
                    PrototypeFields.Read(data, 0x49), PrototypeFields.Read(data, 0x59), PrototypeFields.Read(data, 0x55));
                int ammo = PrototypeFields.Read(data, 0x71);
                if (ammo > 0)
                    text += String.Format("\n彈匣容量 {0} 發　預設彈藥 PID {1}", PrototypeFields.Read(data, 0x75), ammo);
            }
            return text + "\n" + (String.IsNullOrWhiteSpace(description) ? "尚無物品說明。" : "物品原文　" + description);
        }

        // The open list is a separate native window and does not raise ComboBox.MouseMove.
        [StructLayout(LayoutKind.Sequential)]
        private struct ComboInfo
        {
            public int Size;
            public Rectangle ItemBounds, ButtonBounds;
            public int ButtonState;
            public IntPtr Combo, Edit, List;
        }

        [DllImport("user32.dll")]
        private static extern bool GetComboBoxInfo(IntPtr combo, ref ComboInfo info);
        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr window, ref Point point);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private static int DropDownIndex(ComboBox combo, Point point)
        {
            var info = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) };
            if (!GetComboBoxInfo(combo.Handle, ref info) || info.List == IntPtr.Zero ||
                !ScreenToClient(info.List, ref point) || point.X < 0 || point.Y < 0) return -1;
            const int LB_ITEMFROMPOINT = 0x01A9;
            int hit = SendMessage(info.List, LB_ITEMFROMPOINT, IntPtr.Zero,
                new IntPtr((point.Y << 16) | (point.X & 0xFFFF))).ToInt32();
            return hit >= 0 && hit < combo.Items.Count ? hit : -1;
        }

        public static void Bind(ComboBox combo, Func<object, string> describe)
        {
            var tip = new ToolTip { ShowAlways = true, AutoPopDelay = 15000 };
            var timer = new Timer { Interval = 120 };
            int previous = -1;
            Action update = delegate {
                string text = combo.SelectedItem == null ? "" : describe(combo.SelectedItem);
                combo.AccessibleDescription = text;
                if (tip.GetToolTip(combo) != text) tip.SetToolTip(combo, text);
            };
            // Items.Clear() and changes to a skill's modifiers can leave the index unchanged.
            combo.MouseEnter += delegate { if (!combo.DroppedDown) update(); };
            combo.SelectedIndexChanged += delegate { if (!combo.DroppedDown) update(); };
            combo.DropDown += delegate {
                tip.SetToolTip(combo, null);
                previous = -1;
                timer.Start();
            };
            timer.Tick += delegate {
                if (!combo.DroppedDown) { timer.Stop(); return; }
                Point cursor = Cursor.Position;
                int index = DropDownIndex(combo, cursor);
                if (index == previous) return;
                tip.Hide(combo);
                previous = index;
                if (index < 0) return;
                string text = describe(combo.Items[index]);
                Point position = combo.PointToClient(cursor);
                if (!String.IsNullOrEmpty(text))
                    tip.Show(text, combo, position.X + 16, position.Y + 22, 15000);
            };
            combo.DropDownClosed += delegate {
                timer.Stop();
                tip.Hide(combo);
                update();
            };
            combo.Disposed += delegate { timer.Dispose(); tip.Dispose(); };
            update();
        }
    }
}
