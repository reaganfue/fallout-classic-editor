using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FalloutItemEditor
{
    public sealed class SaveHeader
    {
        public int GameNumber { get; private set; }
        public string PlayerName { get; private set; }
        public string SaveName { get; private set; }

        internal SaveHeader(int gameNumber, string playerName, string saveName)
        {
            GameNumber = gameNumber;
            PlayerName = playerName;
            SaveName = saveName;
        }
    }

    public sealed class SaveNumber
    {
        public int Index { get; internal set; }
        public string Name { get; internal set; }
        public int Value { get; internal set; }
        public int Minimum { get; internal set; }
        public int Maximum { get; internal set; }
        internal int Offset { get; set; }
    }

    public sealed class SaveInventoryItem
    {
        public int Index { get; internal set; }
        public int Pid { get; internal set; }
        public string Name { get; internal set; }
        public int Quantity { get; internal set; }
        public int Kind { get; internal set; }
        public bool IsEquipped { get; internal set; }
        public bool CanChangeQuantity { get; internal set; }
        public bool CanRemove { get; internal set; }
        internal int Offset { get; set; }
        internal byte[] AddedRecord { get; set; }
    }

    /// <summary>Reads the supported PC retail and Community Edition player/save layout.</summary>
    public sealed partial class SaveDocument
    {
        private const int SaveHeaderSize = 0x7563;
        private const int MaxSaveLength = 32 * 1024 * 1024;
        private const int InventoryMaxCount = 10000;
        private const int InventoryMaxQuantity = 9999;
        private const int MaximumInventoryDepth = 64;
        private const int EquippedFlags = 0x07000000;
        private const int ItemUsedFlag = 0x00002000;
        private const int PlayerInventoryLengthOffset = 0x48;
        private const int PlayerInventoryCapacityOffset = 0x4C;
        private const int PlayerFirstItemOffset = 0x80;
        private const int ItemIdOffset = 0x04;
        private const int ItemFidOffset = 0x24;
        private const int ItemFlagsOffset = 0x28;
        private const int ItemPidOffset = 0x30;
        private const int ItemScriptOffset = 0x44;
        private const int ItemChildCountOffset = 0x4C;
        private const int ItemChildCapacityOffset = 0x50;
        private const int ItemDataOffset = 0x5C;
        private const int BaseStatsOffset = 0x08;
        private const int BonusStatsOffset = 0x94;
        private const int SkillsOffset = 0x120;
        private const int StatCount = 35;
        private const int SkillCount = 18;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("FALLOUT SAVE FILE");
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly string[] StatNames = {
            "力量", "感知", "耐力", "魅力", "智力", "敏捷", "幸運",
            "最大生命值", "最大行動點數", "護甲等級", "徒手傷害", "近戰傷害",
            "負重能力", "先攻順序", "恢復速度", "暴擊機率", "更佳暴擊",
            "普通傷害閾值", "雷射傷害閾值", "火焰傷害閾值", "電漿傷害閾值",
            "電擊傷害閾值", "EMP 傷害閾值", "爆炸傷害閾值",
            "普通傷害抗性", "雷射傷害抗性", "火焰傷害抗性", "電漿傷害抗性",
            "電擊傷害抗性", "EMP 傷害抗性", "爆炸傷害抗性",
            "輻射抗性", "毒素抗性", "年齡", "性別"
        };
        private static readonly string[] SkillNames = {
            "小型槍械", "大型槍械", "能量武器", "徒手", "近戰武器", "投擲",
            "急救", "醫療", "潛行", "開鎖", "偷竊", "陷阱", "科學", "修理",
            "口才", "交易", "賭博", "野外求生"
        };

        private readonly byte[] original;
        private readonly GameCatalog catalog;
        private readonly Dictionary<int, int> changes = new Dictionary<int, int>();
        private readonly List<SaveInventoryItem> inventory = new List<SaveInventoryItem>();
        private readonly List<byte[]> addedItems = new List<byte[]>();
        private readonly SortedDictionary<int, int> removedItems = new SortedDictionary<int, int>();
        private readonly HashSet<int> objectIds = new HashSet<int>();
        private readonly HashSet<int> originalInventoryReferences = new HashSet<int>();
        private int playerStart;
        private int inventoryEnd;

        public int GameNumber { get; private set; }
        public string SavePath { get; private set; }
        public string PlayerName { get; private set; }
        public string SaveName { get; private set; }
        public string OriginalHash { get; private set; }
        public bool IsDirty { get { return changes.Count != 0 || addedItems.Count != 0 || removedItems.Count != 0 || HasPartyChanges; } }
        public IList<SaveNumber> Stats { get; private set; }
        public IList<SaveNumber> Bonuses { get; private set; }
        public IList<SaveNumber> Skills { get; private set; }
        public IList<SaveInventoryItem> Inventory { get; private set; }

        private SaveDocument(string path, byte[] bytes, GameCatalog gameCatalog)
        {
            SavePath = path;
            original = bytes;
            catalog = gameCatalog;

            SaveHeader header = ReadHeader(bytes, catalog.MessageEncoding);
            if (header.GameNumber != catalog.GameNumber)
                throw new InvalidDataException("這份存檔與目前選擇的 Fallout 版本不同。");
            GameNumber = header.GameNumber;
            PlayerName = header.PlayerName;
            SaveName = header.SaveName;
            OriginalHash = PrototypeFields.Hash(original);
            Inventory = inventory.AsReadOnly();
            ReadPlayer();
            ReadParty();
        }

        public static SaveHeader ReadHeader(byte[] bytes)
        {
            return ReadHeader(bytes, null);
        }

        public static SaveHeader ReadHeader(byte[] bytes, Encoding encoding)
        {
            CheckRange(bytes, 0, 0x5B);
            for (int i = 0; i < Magic.Length; i++)
                if (bytes[i] != Magic[i])
                    throw new InvalidDataException("檔案缺少 Fallout 存檔標記。");
            for (int i = Magic.Length; i < 0x18; i++)
                if (bytes[i] != 0)
                    throw new InvalidDataException("Fallout 存檔標記無效。");

            int major = (bytes[0x18] << 8) | bytes[0x19];
            int minor = (bytes[0x1A] << 8) | bytes[0x1B];
            if (major != 1 || (minor != 1 && minor != 2) || bytes[0x1C] != 'R')
                throw new InvalidDataException("此存檔使用尚未支援的 Fallout 版本。");

            return new SaveHeader(minor, ReadName(bytes, 0x1D, 0x20, encoding),
                ReadName(bytes, 0x3D, 0x1E, encoding));
        }

        public static SaveDocument Load(string savePath, GameCatalog catalog)
        {
            if (catalog == null)
                throw new ArgumentNullException("catalog");
            string path = Path.GetFullPath(savePath);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length < SaveHeaderSize || stream.Length > MaxSaveLength)
                    throw new InvalidDataException("存檔長度超出支援範圍。");
                var data = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = stream.Read(data, offset, data.Length - offset);
                    if (read == 0)
                        throw new InvalidDataException("存檔資料不完整。");
                    offset += read;
                }
                return new SaveDocument(path, data, catalog);
            }
        }

        internal static bool OriginalInventoryReferences(string path, byte[] bytes, GameCatalog catalog, int pid)
        {
            return new SaveDocument(path, bytes, catalog).originalInventoryReferences.Contains(pid);
        }

        internal void VerifyAddedPrototypes(GameCatalog current)
        {
            foreach (SaveInventoryItem entry in inventory)
            {
                if (entry.AddedRecord == null)
                    continue;
                ItemTemplate item = current.FindItemPrototype(entry.Pid);
                if (item == null || item.Kind != entry.Kind || !current.IsDurablyInstalled(entry.Pid))
                    throw new IOException("待加入的物品「" + entry.Name + "」已從遊戲移除。請重新整理存檔。");
                if (entry.Kind == 3)
                {
                    int ammoPid = PrototypeFields.Read(entry.AddedRecord, ItemDataOffset + 4);
                    if (ammoPid > 0 && !current.IsDurablyInstalled(ammoPid))
                        throw new IOException("待加入武器的彈藥已從遊戲移除。請重新整理存檔。");
                }
            }
        }

        internal bool HasAddedInventory { get { return addedItems.Count != 0; } }

        public void SetStat(int index, int value) { SetNumber(Stats[index], value); }
        public void SetBonus(int index, int value) { SetNumber(Bonuses[index], value); }
        public void SetSkill(int index, int value) { SetNumber(Skills[index], value); }

        public void SetInventoryQuantity(int index, int quantity)
        {
            SaveInventoryItem item = inventory[index];
            if (item.Quantity == quantity)
                return;
            CheckQuantity(quantity);
            if (!item.CanChangeQuantity)
                throw new InvalidOperationException("這個已裝備、帶腳本或可裝物品的欄位不能改數量。");

            if (item.AddedRecord == null)
                SetChange(item.Offset, quantity);
            else
                PrototypeFields.Write(item.AddedRecord, 0, quantity);
            item.Quantity = quantity;
        }

        public bool CanRemoveInventory(int index)
        {
            return index >= 0 && index < inventory.Count && inventory[index].CanRemove;
        }

        public void RemoveInventory(int index)
        {
            if (!CanRemoveInventory(index))
                throw new InvalidOperationException("請先卸下裝備、取出容器內容，或在遊戲中處理帶腳本或啟用中的物品。");

            SaveInventoryItem item = inventory[index];
            if (item.AddedRecord == null)
            {
                removedItems.Add(item.Offset, ItemRecordLength(item.Kind));
                changes.Remove(item.Offset);
            }
            else
            {
                addedItems.Remove(item.AddedRecord);
                objectIds.Remove(PrototypeFields.Read(item.AddedRecord, ItemIdOffset));
            }
            inventory.RemoveAt(index);
            for (int i = index; i < inventory.Count; i++)
                inventory[i].Index = i;
        }

        public bool CanAddInventory(int pid)
        {
            ItemTemplate item = catalog.FindItemPrototype(pid);
            return inventory.Count < InventoryMaxCount && catalog.IsDurablyInstalled(pid) &&
                InventoryImportIssue(item) == null;
        }

        // Fallout 2 stock tribal sprites (hfprim and hmwarr) have spear moves but no gun moves.
        // The inventory screen uses the equipped armor's art instead of the native appearance.
        internal bool NeedsGunAnimation(ItemTemplate candidate)
        {
            if (GameNumber != 2) return false;
            int art = ReadAt(playerStart + 0x20) & 0xFFF;
            if (art != 61 && art != 62) return false;
            bool hasGun = IsFirearm(candidate);
            foreach (var item in inventory)
            {
                if (item.Kind == 0 && item.IsEquipped && (ReadAt(item.Offset + ItemFlagsOffset) & 0x04000000) != 0)
                    return false;
                if (!hasGun && item.Kind == 3) hasGun = IsFirearm(catalog.FindItemPrototype(item.Pid));
            }
            return hasGun;
        }

        private static bool IsFirearm(ItemTemplate item)
        {
            if (item == null || item.Kind != 3) return false;
            int attacks = item.Data[0x1B];
            int primary = attacks & 15, secondary = attacks >> 4;
            return (primary >= 6 && primary <= 8) || (secondary >= 6 && secondary <= 8);
        }

        internal bool CanOfferGunArmor()
        {
            const int leather = 1;
            ItemTemplate armor = catalog.FindItemPrototype(leather);
            return GameNumber == 2 && armor != null && armor.Kind == 0 &&
                (PrototypeFields.Read(armor.Data, 0x79) & 0xFFF) == 12 &&
                (PrototypeFields.Read(armor.Data, 0x7D) & 0xFFF) == 5 &&
                !inventory.Exists(item => item.Pid == leather) && CanAddInventory(leather);
        }

        public void AddInventory(int pid, int quantity)
        {
            CheckQuantity(quantity);
            if (inventory.Count >= InventoryMaxCount)
                throw new InvalidOperationException("背包已達工具支援的項目上限。");

            ItemTemplate item = catalog.FindItemPrototype(pid);
            if (item != null && !catalog.IsDurablyInstalled(pid))
                throw new InvalidDataException("這件二代物品會在遊戲讀檔時消失。請先在「物品設計」套用物品專案。");
            string issue = InventoryImportIssue(item);
            if (issue != null)
                throw new InvalidDataException(issue);
            if (item.Kind == 1 && quantity != 1)
                throw new InvalidDataException("每次只能加入一個空容器。");

            byte[] prototype = item.Data;
            int fid = PrototypeFields.Read(prototype, 0x08);

            var record = new byte[ItemRecordLength(item.Kind)];
            // A detached inventory item has no map tile, combat ID, or attached script.
            int objectId = AllocateItemId();
            PrototypeFields.Write(record, 0, quantity);
            PrototypeFields.Write(record, ItemIdOffset, objectId);
            PrototypeFields.Write(record, 0x08, -1);
            PrototypeFields.Write(record, ItemFidOffset, fid);
            PrototypeFields.Write(record, 0x2C, Location.Count == 3 ? Location[2].Value : ReadAt(playerStart + 0x28));
            PrototypeFields.Write(record, ItemPidOffset, pid);
            PrototypeFields.Write(record, 0x34, -1);
            PrototypeFields.Write(record, ItemScriptOffset, -1);
            PrototypeFields.Write(record, 0x48, -1);
            if (item.Kind == 3)
            {
                int ammo = PrototypeFields.Read(prototype, 0x71);
                int magazine = PrototypeFields.Read(prototype, 0x75);
                PrototypeFields.Write(record, ItemDataOffset, ammo > 0 ? magazine : 0);
                PrototypeFields.Write(record, ItemDataOffset + 4, ammo > 0 ? ammo : -1);
            }
            else if (item.Kind == 4)
                PrototypeFields.Write(record, ItemDataOffset, PrototypeFields.Read(prototype, 0x3D));
            else if (item.Kind == 5)
                PrototypeFields.Write(record, ItemDataOffset, PrototypeFields.Read(prototype, 0x41));
            else if (item.Kind == 6)
                PrototypeFields.Write(record, ItemDataOffset, PrototypeFields.Read(prototype, 0x39));

            objectIds.Add(objectId);
            addedItems.Add(record);
            inventory.Add(new SaveInventoryItem {
                Index = inventory.Count, Pid = item.Pid, Name = item.Name,
                Quantity = quantity, Kind = item.Kind, CanChangeQuantity = item.Kind != 1,
                CanRemove = true, AddedRecord = record
            });
        }

        private string InventoryImportIssue(ItemTemplate item)
        {
            if (item == null || item.Kind < 0 || item.Kind > 6)
                return "請選擇這套遊戲已安裝的物品。";
            byte[] prototype = item.Data;
            int fid = PrototypeFields.Read(prototype, 0x08);
            if (PrototypeFields.Read(prototype, 0) != item.Pid || fid <= 0 ||
                ((fid >> 24) & 0x0F) != 0 || PrototypeFields.Read(prototype, 0x1C) != -1)
                return "此物品帶有專用腳本或原型資料不完整，無法直接加入存檔。";

            if (item.Kind == 3)
            {
                int ammo = PrototypeFields.Read(prototype, 0x71);
                int magazine = PrototypeFields.Read(prototype, 0x75);
                ItemTemplate ammoPrototype = ammo > 0 ? catalog.FindItemPrototype(ammo) : null;
                if (magazine < 0 || magazine > 10000 ||
                    (ammo > 0 && (ammoPrototype == null || ammoPrototype.Kind != 4 ||
                    !catalog.IsDurablyInstalled(ammo) ||
                    PrototypeFields.Read(ammoPrototype.Data, 0x39) != PrototypeFields.Read(prototype, 0x6D))) ||
                    (ammo != -1 && ammo <= 0 && magazine > 0))
                    return "武器的彈匣或預設彈藥設定無效。";
            }
            else if (item.Kind == 4)
            {
                int packSize = PrototypeFields.Read(prototype, 0x3D);
                if (packSize < 1 || packSize > 10000)
                    return "彈藥的每包發數設定無效。";
            }
            else if ((item.Kind == 5 && prototype.Length < 0x45) ||
                (item.Kind == 6 && prototype.Length < 0x3D))
                return "雜物或鑰匙的原型缺少必要數值。";

            return null;
        }

        public byte[] ToBytes()
        {
            int removedSize = 0;
            foreach (int length in removedItems.Values)
                removedSize += length;
            int addedSize = 0;
            foreach (byte[] record in addedItems)
                addedSize = checked(addedSize + record.Length);
            int newLength = checked(original.Length - removedSize + addedSize);
            if (newLength > MaxSaveLength)
                throw new InvalidDataException("新物品讓存檔長度超出支援範圍。");

            var result = new byte[newLength];
            int sourcePosition = 0;
            int position = 0;
            foreach (KeyValuePair<int, int> item in removedItems)
            {
                int count = item.Key - sourcePosition;
                Buffer.BlockCopy(original, sourcePosition, result, position, count);
                sourcePosition = item.Key + item.Value;
                position += count;
            }
            int remaining = inventoryEnd - sourcePosition;
            Buffer.BlockCopy(original, sourcePosition, result, position, remaining);
            position += remaining;
            foreach (byte[] record in addedItems)
            {
                Buffer.BlockCopy(record, 0, result, position, record.Length);
                position += record.Length;
            }
            Buffer.BlockCopy(original, inventoryEnd, result, position, original.Length - inventoryEnd);

            foreach (KeyValuePair<int, int> change in changes)
            {
                int offset = RelocateOffset(change.Key, addedSize);
                if (offset >= 0)
                    PrototypeFields.Write(result, offset, change.Value);
            }
            if (addedItems.Count != 0 || removedItems.Count != 0)
            {
                int lengthOffset = playerStart + PlayerInventoryLengthOffset;
                int capacityOffset = playerStart + PlayerInventoryCapacityOffset;
                int capacity = PrototypeFields.Read(original, capacityOffset);
                PrototypeFields.Write(result, lengthOffset, inventory.Count);
                if (capacity < inventory.Count)
                    PrototypeFields.Write(result, capacityOffset, Math.Min(InventoryMaxCount, ((inventory.Count + 9) / 10) * 10));
            }
            return result;
        }

        private int RelocateOffset(int originalOffset, int addedSize)
        {
            int removedBefore = 0;
            foreach (KeyValuePair<int, int> item in removedItems)
            {
                if (originalOffset < item.Key)
                    break;
                if (originalOffset < item.Key + item.Value)
                    return -1;
                removedBefore += item.Value;
            }
            return originalOffset - removedBefore + (originalOffset >= inventoryEnd ? addedSize : 0);
        }

        private void ReadPlayer()
        {
            int globalCount = ReadGlobalCount(catalog.ReadEffectiveResource(@"data\vault13.gam"));
            int globalBytes = checked(globalCount * 4 + (GameNumber == 1 ? 1 : 0));
            int firstGlobals = SaveHeaderSize + 4;
            int position = checked(firstGlobals + globalBytes);
            int maps = ReadCount(position, 128, "存檔地圖");
            if (maps == 0)
                throw new InvalidDataException("存檔沒有可確認的地圖資料。");
            position += 4;
            for (int i = 0; i < maps; i++)
            {
                int start = position;
                position = ReadMapNameEnd(position);
                if (GameNumber == 2 && String.Equals(Encoding.ASCII.GetString(original, start, position - start - 1),
                    ReadName(original, HeaderMapName, 16, Encoding.ASCII), StringComparison.OrdinalIgnoreCase))
                    activeMapListed = true;
            }
            ReadAt(position); // Automap saved size follows the list of maps.
            position += 4;

            CheckRange(original, position, globalBytes);
            for (int i = 0; i < globalBytes; i++)
                if (original[firstGlobals + i] != original[position + i])
                    throw new InvalidDataException("存檔的兩份全域資料不一致，請核對遊戲及模組版本。");

            playerStart = position + globalBytes;
            CheckRange(original, playerStart, PlayerFirstItemOffset);
            if (ReadAt(playerStart) != 18000 || ReadAt(playerStart + 0x2C) != 0x01000000)
                throw new InvalidDataException("找不到可確認的玩家資料區塊。");
            objectIds.Add(18000);
            int count = ReadCount(playerStart + PlayerInventoryLengthOffset, InventoryMaxCount, "背包項目");
            int capacity = ReadCount(playerStart + PlayerInventoryCapacityOffset, InventoryMaxCount, "背包容量");
            if (count > capacity)
                throw new InvalidDataException("存檔背包項目超出容量。");
            int total = 0;
            position = playerStart + PlayerFirstItemOffset;
            for (int i = 0; i < count; i++)
                position = ReadItem(position, 0, ref total);
            inventoryEnd = position;

            int cameraTile = ReadAt(position);
            if (cameraTile < -1 || cameraTile >= 40000)
                throw new InvalidDataException("背包後的地圖座標無效，無法確認屬性區塊。");

            int statsStart = position + 4;
            int statsSize = GameNumber == 1 ? 0x174 : 0x178;
            CheckRange(original, statsStart, statsSize + 16);
            for (int i = 0; i < 7; i++)
            {
                int value = ReadAt(statsStart + BaseStatsOffset + i * 4);
                if (value < 1 || value > 1000)
                    throw new InvalidDataException("無法確認角色的基礎屬性區塊。");
            }
            int hp = ReadAt(statsStart + BaseStatsOffset + 7 * 4);
            int ap = ReadAt(statsStart + BaseStatsOffset + 8 * 4);
            if (hp < 1 || hp > 500000 || ap < 1 || ap > 10000)
                throw new InvalidDataException("存檔的生命值或行動點超出可辨識範圍。");

            Stats = MakeNumbers(StatNames, StatCount, statsStart + BaseStatsOffset, 0);
            Bonuses = MakeNumbers(StatNames, StatCount, statsStart + BonusStatsOffset, 1);
            Skills = MakeNumbers(SkillNames, SkillCount, statsStart + SkillsOffset, 2);
            ReadCharacterPerks(statsStart, statsSize);
            ReadMisc(statsStart, statsSize);
            ReadSkillMessages();
        }

        private static int ReadGlobalCount(byte[] gam)
        {
            int count = 0;
            using (var reader = new StringReader(Encoding.ASCII.GetString(gam)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int assignment = line.IndexOf(":=", StringComparison.Ordinal);
                    int comment = line.IndexOf("//", StringComparison.Ordinal);
                    if (assignment >= 0 && (comment < 0 || assignment < comment))
                        count++;
                }
            }
            if (count < 1 || count > 10000)
                throw new InvalidDataException("無法確認這套遊戲的全域變數配置。");
            return count;
        }

        private int ReadMapNameEnd(int start)
        {
            const int maximumNameLength = 64;
            int cap = Math.Min(original.Length, start + maximumNameLength);
            int end = start;
            while (end < cap && original[end] != 0)
            {
                byte next = original[end];
                bool isLetter = next >= 'A' && next <= 'Z' || next >= 'a' && next <= 'z';
                bool isDigit = next >= '0' && next <= '9';
                if (!isLetter && !isDigit && next != '.' && next != '_' && next != '-' && next != ' ')
                    throw new InvalidDataException("存檔內的地圖名稱格式無效。");
                end++;
            }
            if (end == cap || end - start < 5 ||
                !Encoding.ASCII.GetString(original, start, end - start).EndsWith(".SAV", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("存檔內的地圖名稱格式無效。");
            return end + 1;
        }

        private int ReadItem(int position, int depth, ref int total)
        {
            if (depth >= MaximumInventoryDepth || ++total > InventoryMaxCount)
                throw new InvalidDataException("背包記錄超出工具支援的深度或項目上限。");

            CheckRange(original, position, ItemDataOffset);
            int quantity = ReadCount(position, Int32.MaxValue, "物品數量");
            if (quantity < 1)
                throw new InvalidDataException("存檔內有數量無效的背包物品。");
            int pid = ReadAt(position + ItemPidOffset);
            ItemTemplate prototype = catalog.FindItemPrototype(pid);
            if (prototype == null)
            {
                string recovery = "請確認已安裝對應模組。";
                if (catalog.IsRetiredPrototype(pid))
                    recovery = "這個物品已移除。請先用移除時的備份還原對應的遊戲資料，再讀取這個舊存檔。";
                else if (catalog.IsMissingCustomPrototype(pid))
                    recovery = "請開啟原物品專案，按「套用到遊戲」後重新整理存檔。";
                throw new InvalidDataException("在這套遊戲找不到背包物品 PID " + pid + "。" + recovery);
            }
            int length = ItemRecordLength(prototype.Kind);
            CheckRange(original, position, length);
            originalInventoryReferences.Add(pid);
            if (prototype.Kind == 3)
            {
                int ammoPid = ReadAt(position + ItemDataOffset + 4);
                if (ammoPid > 0)
                    originalInventoryReferences.Add(ammoPid);
            }
            int children = ReadCount(position + ItemChildCountOffset, InventoryMaxCount, "容器內容");
            int capacity = ReadCount(position + ItemChildCapacityOffset, InventoryMaxCount, "容器容量");
            if (children > capacity || (children != 0 && prototype.Kind != 1))
                throw new InvalidDataException("背包容器資料不完整或超出支援範圍。");

            int flags = ReadAt(position + ItemFlagsOffset);
            bool equipped = (flags & EquippedFlags) != 0;
            int script = ReadAt(position + ItemScriptOffset);
            objectIds.Add(ReadAt(position + ItemIdOffset));
            if (depth == 0)
                inventory.Add(new SaveInventoryItem {
                    Index = inventory.Count, Pid = pid, Name = prototype.Name, Kind = prototype.Kind,
                    Quantity = quantity, Offset = position, IsEquipped = equipped,
                    CanChangeQuantity = !equipped && prototype.Kind != 1 && script == -1,
                    CanRemove = !equipped && (flags & ItemUsedFlag) == 0 && children == 0 && script == -1 &&
                        PrototypeFields.Read(prototype.Data, 0x1C) == -1
                });

            int next = position + length;
            for (int i = 0; i < children; i++)
                next = ReadItem(next, depth + 1, ref total);
            return next;
        }

        private static int ItemRecordLength(int kind)
        {
            switch (kind)
            {
                case 0: case 1: case 2: return 0x5C;
                case 3: return 0x64;
                case 4: case 5: case 6: return 0x60;
                default: throw new InvalidDataException("存檔內有尚未支援的物品類型。");
            }
        }

        private int AllocateItemId()
        {
            // The engine reserves the 18000+ range for the player/party.
            // Use unused high IDs below that range for new, unscripted inventory objects.
            for (int id = 17999; id >= 17000; id--)
                if (!objectIds.Contains(id))
                    return id;
            throw new InvalidOperationException("存檔的可用物品編號已用完。");
        }

        private IList<SaveNumber> MakeNumbers(string[] fallback, int count, int start, int group)
        {
            var rows = new List<SaveNumber>(count);
            for (int i = 0; i < count; i++)
            {
                int offset = start + i * 4;
                int min = 0;
                int max = 300;
                if (group == 0)
                {
                    if (i < 7) { min = 1; max = 100; }
                    else if (i == 7 || i == 8) { min = 1; max = i == 7 ? 9999 : 99; }
                    else if (i == 12) max = 9999;
                    else if (i == 34) max = 1;
                    else if (i == 33) { min = 16; max = 99; }
                }
                else if (group == 1)
                {
                    max = i < 7 ? 10 : (i == 7 || i == 12 ? 9999 : 300);
                    min = -max;
                }
                rows.Add(new SaveNumber {
                    Index = i, Offset = offset, Name = fallback[i],
                    Value = ReadAt(offset), Minimum = min, Maximum = max
                });
            }
            return rows.AsReadOnly();
        }

        private void SetNumber(SaveNumber row, int value)
        {
            if (row.Value == value)
                return;
            if (value != ReadAt(row.Offset) && (value < row.Minimum || value > row.Maximum))
                throw new ArgumentOutOfRangeException("value", row.Name + "的數值超出可編輯範圍。");
            SetChange(row.Offset, value);
            row.Value = value;
        }

        private void SetChange(int offset, int value)
        {
            if (ReadAt(offset) == value)
                changes.Remove(offset);
            else
                changes[offset] = value;
        }

        private int ReadAt(int position) { return PrototypeFields.Read(original, position); }

        private int ReadCount(int position, int maximum, string label)
        {
            int value = ReadAt(position);
            if (value < 0 || value > maximum)
                throw new InvalidDataException(label + "超出支援範圍。");
            return value;
        }

        private static void CheckQuantity(int quantity)
        {
            if (quantity < 1 || quantity > InventoryMaxQuantity)
                throw new ArgumentOutOfRangeException("quantity", "物品數量須介於 1 和 9,999。");
        }

        private static string ReadName(byte[] bytes, int start, int limit, Encoding encoding)
        {
            int end = start;
            while (end < start + limit && bytes[end] != 0)
                end++;
            try { return (encoding ?? StrictUtf8).GetString(bytes, start, end - start); }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(950).GetString(bytes, start, end - start);
            }
        }

        private static void CheckRange(byte[] bytes, int position, int size)
        {
            if (bytes == null || position < 0 || size < 0 || position > bytes.Length - size)
                throw new InvalidDataException("存檔資料不完整，無法確認欄位位置。");
        }
    }
}
