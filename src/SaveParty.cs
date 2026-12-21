using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    public sealed partial class SaveDocument
    {
        private bool activeMapListed;
        private byte[] partyMap;
        private string partyMapName;
        private bool mapCompressed;
        private readonly HashSet<int> queuedItems = new HashSet<int>();
        public IList<PartyMember> Party { get; private set; }
        public string PartyNote { get; private set; }
        internal string RecoveryNotice { get; set; }
        internal Dictionary<string, string> PartySnapshot { get; private set; }
        internal bool HasPartyChanges { get { return Party != null && Party.Any(x => x.IsDirty); } }

        private void ReadParty()
        {
            Party = new PartyMember[0];
            if (GameNumber != 2) return;
            try
            {
                if (!HasPerks || !HasTraits || PlayerPcStatsOffset < 0)
                    throw new InvalidDataException("無法確認角色和特長資料的位置。");
                var sections = ReadCharacterIni(@"data\party.txt");
                int banks = ReadPartyPerkBankCount();
                var byObjectId = new Dictionary<int, int>();
                var pids = new int[banks];
                for (int i = 1; i < banks; ++i)
                {
                    if (!ReadCharacterIniNumber(sections["Party Member " + i], "party_member_pid", out pids[i]))
                        throw new InvalidDataException("找不到隊伍成員定義。");
                    if (pids[i] <= 0) continue;
                    int id = (pids[i] & 0xFFFFFF) + 18000;
                    if (byObjectId.ContainsKey(id)) throw new InvalidDataException("隊員編號重複。");
                    byObjectId.Add(id, i);
                }

                int roster = RosterStart();
                int count = ReadCount(roster, banks, "隊伍人數");
                if (count < 1 || ReadAt(roster + 4) < 20000)
                    throw new InvalidDataException("無法確認隊伍人數或物品序號。");
                int growth = roster + 8 + 4 * (count - 1);
                CheckRange(original, roster, growth - roster + (banks - 1) * 12);
                CheckPartyTail(growth + (banks - 1) * 12);
                var ids = new List<int>();
                for (int i = 1; i < count; ++i)
                {
                    int id = ReadAt(roster + 4 + i * 4);
                    int index;
                    if (!byObjectId.TryGetValue(id, out index) || ids.Contains(id))
                        throw new InvalidDataException("隊伍中有未識別或重複的成員。");
                    if ((pids[index] >> 24) == 1) ids.Add(id); // The car trunk is an item.
                }
                if (ids.Count == 0)
                {
                    PartyNote = "目前沒有隊友。請先在遊戲招募同伴、存檔，再重新整理。";
                    return;
                }
                if (!activeMapListed || !String.Equals(Path.GetFileName(SavePath), "SAVE.DAT", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("請開啟包含目前地圖及角色資料的完整存檔槽。");

                string directory = Path.GetDirectoryName(SavePath);
                PartySnapshot = PartyStorage.Snapshot(directory);
                if (!PartySnapshot.ContainsKey("SAVE.DAT") || PartySnapshot["SAVE.DAT"] != OriginalHash)
                    throw new IOException("主存檔在讀取期間有變動，請重新整理。");
                partyMapName = ReadName(original, HeaderMapName, 16, Encoding.ASCII);
                partyMap = ReadPartyFile(partyMapName, MaxSaveLength, out mapCompressed);
                var positions = PartyMap.Locate(partyMap, partyMapName, catalog, ids, objectIds);
                string[] files = Encoding.ASCII.GetString(catalog.ReadEffectiveResource(@"proto\critters\critters.lst")).Split('\n');
                var names = ReadCharacterNames("pro_crit.msg");
                int aiStart = ReadCharacterCombatEnd(Perks[0].Offset + banks * Fo2PerkRanks.Length * 4);
                var members = new List<PartyMember>();
                foreach (int id in ids)
                {
                    int slot = byObjectId[id], pid = pids[slot], offset;
                    if (!positions.TryGetValue(id, out offset) || PrototypeFields.Read(partyMap, offset + 44) != pid)
                        throw new InvalidDataException("名單與目前地圖上的隊員不相符。");
                    int number = pid & 0xFFFFFF;
                    string file = number < 1 || number > files.Length ? "" : files[number - 1].Trim().Split(' ', '\t')[0];
                    if (!Regex.IsMatch(file, @"\A[a-zA-Z0-9_.-]+\.[pP][rR][oO]\z"))
                        throw new InvalidDataException("角色資料檔名無效。");
                    string relative = Path.Combine("proto", "critters", file);
                    if (catalog.IsArchiveOverride(relative))
                        throw new InvalidDataException("補丁會覆蓋隊員資料，無法確認讀檔結果。");
                    bool zipped;
                    byte[] proto = ReadPartyFile(relative, 416, out zipped);
                    if ((proto.Length != 416 && proto.Length != 412) || PrototypeFields.Read(proto, 0) != pid)
                        throw new InvalidDataException("角色檔與隊員身分不符。");
                    string name;
                    if (!names.TryGetValue(PrototypeFields.Read(proto, 4), out name) || String.IsNullOrWhiteSpace(name))
                        name = "隊友 #" + number;
                    members.Add(new PartyMember(this, id, name, offset, relative, proto, zipped, slot,
                        sections["Party Member " + slot], growth + (slot - 1) * 12, aiStart));
                }
                Party = members.AsReadOnly();
            }
            catch (InvalidDataException e) { PartyNote = e.Message; }
            catch (IOException e) { PartyNote = e.Message; }
            catch (UnauthorizedAccessException e) { PartyNote = e.Message; }
        }

        // Skip character editor, variable-sized world data, movies and skill usage in CE save order.
        private int RosterStart()
        {
            int at = PlayerPcStatsOffset + CharacterPcStatsSize + 8 + 4 + 80 + 5;
            int cities = ReadCount(at + 44, 10000, "城市數");
            at += 48;
            for (int n = 0; n < cities; n++)
                at += 20 + ReadCount(at + 16, 10000, "入口數") * 4;
            int tiles = ReadCount(at, 10000, "世界地圖區塊");
            at += 8 + tiles * 7 * 6 * 4;
            at += 4 + ReadCount(at, MaxSaveLength / 12, "隨機遭遇") * 12;
            return at + 17 + 18 * 3 * 4;
        }

        private void CheckPartyTail(int at)
        {
            int events = ReadCount(at, original.Length / 12, "排程數");
            at += 4;
            int[] extra = { 24, 0, 12, 8, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0 };
            for (int e = 0; e < events; ++e)
            {
                int type = ReadCount(at + 4, extra.Length - 1, "排程類別");
                int id = ReadAt(at + 8);
                if (id > 0)
                {
                    // Timed script events carry a separate SID. A critter script can share a
                    // numeric object ID with an unscripted inventory item on this map.
                    if (type != 3 || (ReadAt(at + 12) >> 24) == 3) queuedItems.Add(id);
                    objectIds.Add(id);
                }
                at += 12 + extra[type];
            }
            if (at != original.Length - 16) throw new InvalidDataException("存檔結尾與隊伍資料不符。");
            for (int i = 0; i < 4; i++) ReadCount(at + 4 * i, 1, "介面狀態");
        }

        private byte[] ReadPartyFile(string relative, int maximum, out bool zipped)
        {
            string path = ProjectStore.ChildPath(Path.GetDirectoryName(SavePath), relative.Split('\\'));
            string expected;
            if (!PartySnapshot.TryGetValue(relative, out expected))
                throw new InvalidDataException("存檔缺少 " + relative + "，請使用完整的槽位備份。");
            byte[] bytes;
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                long length = reader.BaseStream.Length;
                if (length < 2 || length > maximum * 2L) throw new InvalidDataException("存檔配套檔大小不符。");
                bytes = reader.ReadBytes((int)length);
            }
            if (PrototypeFields.Hash(bytes) != expected) throw new IOException("隊友資料在讀取期間有變動。");
            zipped = bytes[0] == 31 && bytes[1] == 139;
            if (!zipped && bytes.Length <= maximum) return bytes;
            if (!zipped || bytes.Length < 18) throw new InvalidDataException("隊友檔案格式不符。");
            using (var input = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
            using (var result = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (result.Length + n > maximum) throw new InvalidDataException("解壓後的隊友資料過大。");
                    result.Write(buffer, 0, n);
                }
                if (result.Length != BitConverter.ToUInt32(bytes, bytes.Length - 4))
                    throw new InvalidDataException("隊友檔案不完整。");
                return result.ToArray();
            }
        }

        private static byte[] EncodePartyFile(byte[] bytes, bool zipped)
        {
            if (!zipped) return bytes;
            using (var stream = new MemoryStream())
            {
                using (var zip = new GZipStream(stream, CompressionMode.Compress, true))
                    zip.Write(bytes, 0, bytes.Length);
                return stream.ToArray();
            }
        }

        internal Dictionary<string, byte[]> PartyFiles(GameCatalog current)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (!HasPartyChanges) return result;
            foreach (string key in new[] { @"data\party.txt", @"data\ai.txt", @"proto\critters\critters.lst" })
                if (!current.ReadEffectiveResource(key).SequenceEqual(catalog.ReadEffectiveResource(key)))
                    throw new IOException("隊伍設定已更新。請重新載入存檔。");
            using (var output = new MemoryStream())
            {
                int start = 0;
                foreach (PartyMember member in Party.Where(m => m.IsDirty).OrderBy(m => m.MapOffset))
                {
                    member.Validate(current);
                    if (member.ProtoChanged)
                        result.Add(member.FileName, EncodePartyFile(member.Prototype, member.Compressed));
                    if (!member.Body.IsDirty) continue;
                    byte[] data = member.Body.ToBytes();
                    output.Write(partyMap, start, member.MapOffset - start);
                    output.Write(data, 0, data.Length);
                    start = member.MapOffset + member.Body.original.Length;
                }
                if (start > 0)
                {
                    output.Write(partyMap, start, partyMap.Length - start);
                    if (output.Length > MaxSaveLength) throw new InvalidDataException("修改後地圖太大。");
                    byte[] map = output.ToArray();
                    var ids = Party.Select(m => m.Id).ToList();
                    PartyMap.Locate(map, partyMapName, current, ids, new HashSet<int>());
                    result.Add(partyMapName, EncodePartyFile(map, mapCompressed));
                }
            }
            return result;
        }

        // A map critter and the player have the same inventory record format. Keep its edits local.
        private SaveDocument(SaveDocument owner, int offset)
        {
            GameNumber = 2;
            catalog = owner.catalog;
            objectIds = owner.objectIds;
            original = owner.partyMap;
            Inventory = inventory.AsReadOnly();
            Location = new SaveNumber[0];
            int count = ReadCount(offset + PlayerInventoryLengthOffset, InventoryMaxCount, "隊友背包");
            int end = offset + PlayerFirstItemOffset, total = 0;
            for (int i = 0; i < count; i++) end = ReadItem(end, 0, ref total);
            foreach (var item in inventory) item.Offset -= offset;
            inventoryEnd = end - offset;
            original = new byte[inventoryEnd];
            Buffer.BlockCopy(owner.partyMap, offset, original, 0, inventoryEnd);
        }
    }
}
