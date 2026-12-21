using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FalloutItemEditor
{
    public sealed partial class SaveDocument
    {
        public sealed partial class PartyMember
        {
            private const int Right = 0x02000000, Left = 0x01000000, Worn = 0x04000000;
            public IList<SaveInventoryItem> Inventory { get { return Body.Inventory; } }
            public IList<SaveInventoryItem> Equipment { get { return Inventory.Where(i => i.IsEquipped).ToList().AsReadOnly(); } }

            private int ItemValue(SaveInventoryItem item, int field)
            {
                if (item.AddedRecord != null) return PrototypeFields.Read(item.AddedRecord, field);
                int value;
                return Body.changes.TryGetValue(item.Offset + field, out value) ? value : Body.ReadAt(item.Offset + field);
            }

            private void SetItem(SaveInventoryItem item, int field, int value)
            {
                if (item.AddedRecord != null) PrototypeFields.Write(item.AddedRecord, field, value);
                else Body.SetChange(item.Offset + field, value);
            }

            private int GearFlags(SaveInventoryItem item) { return ItemValue(item, ItemFlagsOffset) & EquippedFlags; }

            internal bool Protected(SaveInventoryItem item)
            {
                return ItemValue(item, ItemScriptOffset) != -1 || ItemValue(item, ItemChildCountOffset) != 0 ||
                    (ItemValue(item, ItemFlagsOffset) & ItemUsedFlag) != 0 ||
                    owner.queuedItems.Contains(ItemValue(item, ItemIdOffset)) ||
                    PrototypeFields.Read(owner.catalog.FindItemPrototype(item.Pid).Data, 0x1C) != -1;
            }

            private void RefreshGear()
            {
                foreach (var item in Inventory)
                {
                    item.IsEquipped = GearFlags(item) != 0;
                    item.CanRemove = !item.IsEquipped && !Protected(item);
                    item.CanChangeQuantity = item.CanRemove && item.Kind != 1;
                }
            }

            public string Position(int index)
            {
                int value = GearFlags(Inventory[index]);
                return value == Worn ? "穿戴" : value == Right ? "右手" : value == Left ? "左手" :
                    value == 0 ? "背包" : "特殊裝備";
            }

            public void AddItem(int pid, int quantity)
            {
                Body.AddInventory(pid, quantity);
                RefreshGear();
            }
            public void RemoveItem(int index) { Body.RemoveInventory(index); }
            public void SetQuantity(int index, int quantity) { Body.SetInventoryQuantity(index, quantity); }

            internal int MaxRounds(int index)
            {
                var item = Inventory[index];
                if (item.Kind != 3 && item.Kind != 4) return 0;
                var template = owner.catalog.FindItemPrototype(item.Pid);
                return PrototypeFields.Read(template.Data, item.Kind == 3 ? 0x75 : 0x3D);
            }
            public int Rounds(int index)
            {
                return MaxRounds(index) > 0 ? ItemValue(Inventory[index], ItemDataOffset) : -1;
            }
            public int AmmoPid(int index)
            {
                return Inventory[index].Kind == 3 ? ItemValue(Inventory[index], ItemDataOffset + 4) : -1;
            }
            internal IEnumerable<ItemTemplate> AmmoTypes(int index)
            {
                var gun = owner.catalog.FindItemPrototype(Inventory[index].Pid);
                if (gun.Kind != 3 || MaxRounds(index) <= 0) return Enumerable.Empty<ItemTemplate>();
                int caliber = PrototypeFields.Read(gun.Data, 0x6D);
                return owner.catalog.InventoryItems.Where(x => x.Kind == 4 && owner.catalog.IsDurablyInstalled(x.Pid)
                    && PrototypeFields.Read(x.Data, 0x39) == caliber);
            }
            public void SetAmmo(int index, int rounds, int ammoPid)
            {
                var item = Inventory[index];
                int max = MaxRounds(index);
                if (Protected(item) || max < 1 || rounds < (item.Kind == 4 ? 1 : 0) || rounds > max)
                    throw new InvalidOperationException("請確認物品可以修改，且發數在容量內。");
                if (item.Kind == 3)
                {
                    if (!(rounds == 0 && ammoPid == AmmoPid(index)) && !AmmoTypes(index).Any(x => x.Pid == ammoPid))
                        throw new InvalidOperationException("這種彈藥不符合武器口徑。");
                    SetItem(item, ItemDataOffset + 4, ammoPid);
                }
                SetItem(item, ItemDataOffset, rounds);
            }

            private static void ArmorBonuses(ItemTemplate armor, int sign, int[] delta)
            {
                if (armor == null) return;
                if (armor.Kind != 0) throw new InvalidDataException("原穿戴欄不是護甲。");
                byte[] data = armor.Data;
                checked
                {
                    delta[9] += sign * PrototypeFields.Read(data, 57);
                    for (int i = 0; i < 7; i++)
                    {
                        delta[24 + i] += sign * PrototypeFields.Read(data, 61 + i * 4);
                        delta[17 + i] += sign * PrototypeFields.Read(data, 89 + i * 4);
                    }
                    int perk = PrototypeFields.Read(data, 117);
                    switch (perk)
                    {
                        case -1: break;
                        case 62: case 63: case 68: case 69: case 72:
                            PerkBonuses(perk, sign, delta);
                            break;
                        default: throw new InvalidOperationException("無法核對這件護甲的額外效果，請在遊戲裡換裝。");
                    }
                }
            }

            // 0 = backpack, 1 = right hand, 2 = left hand, 3 = armor.
            public void Equip(int index, int slot)
            {
                var item = Inventory[index];
                int previous = GearFlags(item);
                int target = slot == 0 ? 0 : slot == 1 ? Right : slot == 2 ? Left : slot == 3 ? Worn : -1;
                if (previous == target) return;
                if (target == -1 || item.Quantity != 1 || Protected(item) ||
                    (previous != 0 && previous != Worn && previous != Right && previous != Left) ||
                    (target == Worn ? item.Kind != 0 : target != 0 && item.Kind != 3))
                    throw new InvalidOperationException("只能裝備單件、沒有腳本或進行中效果的武器和護甲。");
                if ((previous == Worn && item.Kind != 0) || (previous != Worn && previous != 0 && item.Kind != 3))
                    throw new InvalidOperationException("這件物品的穿戴方式特殊，請在遊戲處理。");
                var conflicts = Inventory.Where(x => x != item && (GearFlags(x) & target) != 0).ToList();
                if (conflicts.Count > 1 || conflicts.Any(x => Protected(x) || GearFlags(x) != target || x.Quantity != 1 ||
                    x.Kind != item.Kind))
                    throw new InvalidOperationException("原有裝備帶有特殊效果或腳本，請在遊戲裡換下。");
                var old = conflicts.FirstOrDefault();
                var template = owner.catalog.FindItemPrototype(item.Pid);
                int newFid = Body.ReadAt(0x20);
                bool handChanged = target == Right || previous == Right;
                if (item.Kind == 3 && target != 0)
                {
                    if (State[4].Value + State[5].Value == 2 ||
                        ((PrototypeFields.Read(template.Data, 0x18) & 0x200) != 0 && State[4].Value + State[5].Value != 0))
                        throw new InvalidOperationException("手臂傷勢妨礙使用這把武器，請先在狀態解除傷勢。");
                    PartyWeaponArt.Require(owner.catalog, newFid, template);
                }
                if (handChanged)
                {
                    if ((newFid & 0xFF0000) != 0)
                        throw new InvalidOperationException("隊友正在做動作，請等站穩後再存檔換武器。");
                    int code = target == Right ? PrototypeFields.Read(template.Data, 0x39) : 0;
                    if (code < 0 || code > 15) throw new InvalidDataException("武器動作代碼無效。");
                    newFid = (newFid & ~0xF000) | (code << 12);
                }
                if (item.Kind == 0)
                {
                    if (target == Worn && PrototypeFields.Read(Prototype, 0x188) != 0)
                        throw new InvalidOperationException("這名隊友的體型不適合一般護甲。");
                    var delta = new int[StatCount];
                    ArmorBonuses(previous == Worn ? template : old == null ? null : owner.catalog.FindItemPrototype(old.Pid), -1, delta);
                    ArmorBonuses(target == Worn ? template : null, 1, delta);
                    ApplyBonuses(delta);
                }
                if (handChanged) Body.SetChange(0x20, newFid);
                if (old != null) SetItem(old, ItemFlagsOffset, ItemValue(old, ItemFlagsOffset) & ~EquippedFlags);
                SetItem(item, ItemFlagsOffset, (ItemValue(item, ItemFlagsOffset) & ~EquippedFlags) | target);
                RefreshGear();
            }

            private void ValidateGear(GameCatalog current)
            {
                foreach (int pid in Body.originalInventoryReferences.Concat(Inventory.Select(i => i.Pid))
                    .Concat(Inventory.Where(i => i.Kind == 3).Select(i => AmmoPid(i.Index))).Where(p => p > 0).Distinct())
                {
                    ItemTemplate item = current.FindItemPrototype(pid);
                    ItemTemplate before = owner.catalog.FindItemPrototype(pid);
                    if (before == null && item == null) continue;
                    if (item == null || before == null || !item.Data.SequenceEqual(before.Data))
                        throw new IOException(Name + "的物品定義已變更。請重新讀取存檔。");
                }
                foreach (var item in Inventory.Where(i => i.Kind == 3 && i.IsEquipped))
                    if (item.AddedRecord != null || Body.changes.ContainsKey(item.Offset + ItemFlagsOffset))
                        PartyWeaponArt.Require(current, Body.ReadAt(0x20), current.FindItemPrototype(item.Pid));
            }
        }
    }
}
