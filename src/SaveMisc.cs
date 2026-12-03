using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FalloutItemEditor
{
    public sealed class SaveCondition
    {
        public int Index { get; internal set; }
        public string Name { get; internal set; }
        public bool Value { get; internal set; }
        internal int Offset { get; set; }
        internal int Mask { get; set; }
    }

    public sealed partial class SaveDocument
    {
        private const int PlayerTile = 0x04;
        private const int PlayerElevation = 0x28;
        private const int CombatResults = 0x64;
        private const int CurrentHitPoints = 0x74;
        private const int Radiation = 0x78;
        private const int Poison = 0x7C;
        private const int HeaderElevationAndMap = 0x6F;
        private const int HeaderMapName = 0x73;
        private const int MapSize = 200;
        private int elevationMask;

        private static readonly string[] KillTypeNames = {
            "男人", "女人", "小孩", "超級變種人", "殭屍", "雙頭牛", "毒蠍子", "老鼠",
            "浮游特", "多腳獸", "機器人", "狗", "螳螂", "死亡爪", "植物",
            "蜥蜴", "外星人", "大螞蟻", "大教主"
        };

        public IList<SaveNumber> PlayerDetails { get; private set; }
        public IList<SaveNumber> KillCounts { get; private set; }
        public IList<SaveNumber> Location { get; private set; }
        public IList<SaveCondition> BodyConditions { get; private set; }
        public bool CanChangeElevation { get { return (elevationMask & (elevationMask - 1)) != 0; } }

        public void SetPlayerDetail(int index, int value) { SetNumber(PlayerDetails[index], value); }
        public void SetKillCount(int index, int value) { SetNumber(KillCounts[index], value); }

        public void SetLocation(int index, int value)
        {
            SaveNumber field = Location[index];
            if (field.Value == value)
                return;
            if (value < field.Minimum || value > field.Maximum)
                throw new ArgumentOutOfRangeException("value", field.Name + "超出地圖座標範圍。");

            if (index == 2)
            {
                if ((elevationMask & (1 << value)) == 0)
                    throw new ArgumentOutOfRangeException("value", "目前存檔的地圖沒有這個階層。");
                int map = ReadAt(HeaderElevationAndMap) & 0xFFFF;
                SetChange(HeaderElevationAndMap, (value << 16) | map);
                SetChange(playerStart + PlayerElevation, value);
                foreach (byte[] item in addedItems)
                    PrototypeFields.Write(item, 0x2C, value);
            }
            else
            {
                int x = index == 0 ? value : Location[0].Value;
                int y = index == 1 ? value : Location[1].Value;
                int tile = y * MapSize + x;
                SetChange(playerStart + PlayerTile, tile);
                int previousTile = ReadAt(playerStart + PlayerTile);
                SetChange(inventoryEnd, tile == previousTile ? ReadAt(inventoryEnd) : tile);
            }
            field.Value = value;
        }

        public void SetBodyCondition(int index, bool value)
        {
            SaveCondition condition = BodyConditions[index];
            if (condition.Value == value)
                return;
            int flags;
            if (!changes.TryGetValue(condition.Offset, out flags))
                flags = ReadAt(condition.Offset);
            SetChange(condition.Offset, value ? flags | condition.Mask : flags & ~condition.Mask);
            condition.Value = value;
        }

        private void ReadMisc(int statsStart, int statsSize)
        {
            var player = new List<SaveNumber>();
            if (PlayerPcStatsOffset >= 0)
            {
                AddMiscNumber(player, "經驗值", PlayerPcStatsOffset + 8, 0, Int32.MaxValue);
                AddMiscNumber(player, "等級", PlayerPcStatsOffset + 4, 1, GameNumber == 1 ? 21 : 99);
                AddMiscNumber(player, "可用技能點數", PlayerPcStatsOffset, 0, Int32.MaxValue);
            }
            AddMiscNumber(player, "目前生命值", playerStart + CurrentHitPoints, 0, 9999);
            AddMiscNumber(player, "輻射劑量", playerStart + Radiation, 0, 9999);
            AddMiscNumber(player, "中毒劑量", playerStart + Poison, 0, 9999);
            PlayerDetails = player.AsReadOnly();

            int killCount = GameNumber == 1 ? 15 : 19;
            int killStart = statsStart + statsSize;
            CheckRange(original, killStart, killCount * 4);
            var kills = new List<SaveNumber>();
            var names = ReadKillTypeNames();
            int firstId = GameNumber == 1 ? 450 : 1450;
            for (int i = 0; i < killCount; i++)
            {
                string name;
                if (!names.TryGetValue(firstId + i, out name) || String.IsNullOrWhiteSpace(name))
                    name = KillTypeNames[i];
                AddMiscNumber(kills, name, killStart + i * 4, 0, Int32.MaxValue);
            }
            KillCounts = kills.AsReadOnly();

            var location = new List<SaveNumber>();
            int tile = ReadAt(playerStart + PlayerTile);
            int elevation = ReadAt(playerStart + PlayerElevation);
            if (tile >= 0 && tile < MapSize * MapSize && elevation >= 0 && elevation <= 2 &&
                elevation == (ReadAt(HeaderElevationAndMap) >> 16))
            {
                location.Add(new SaveNumber { Index = 0, Name = "X 座標", Value = tile % MapSize, Maximum = MapSize - 1 });
                location.Add(new SaveNumber { Index = 1, Name = "Y 座標", Value = tile / MapSize, Maximum = MapSize - 1 });
                location.Add(new SaveNumber { Index = 2, Name = "階層", Value = elevation, Maximum = 2 });
                elevationMask = ReadMapElevations() | (1 << elevation);
            }
            Location = location.AsReadOnly();

            var body = new List<SaveCondition>();
            AddCondition(body, "眼部受傷", CombatResults, 0x40);
            AddCondition(body, "右臂傷殘", CombatResults, 0x20);
            AddCondition(body, "左臂傷殘", CombatResults, 0x10);
            AddCondition(body, "右腿傷殘", CombatResults, 0x08);
            AddCondition(body, "左腿傷殘", CombatResults, 0x04);
            BodyConditions = body.AsReadOnly();
        }

        private Dictionary<int, string> ReadKillTypeNames()
        {
            try
            {
                string path = Path.Combine(Path.GetDirectoryName(catalog.MessageRelativePath), "proto.msg");
                return GameCatalog.ReadMessageEntries(catalog.ReadEffectiveResource(path), catalog.MessageEncoding);
            }
            catch (FileNotFoundException) { return new Dictionary<int, string>(); }
            catch (DecoderFallbackException) { return new Dictionary<int, string>(); }
        }

        private int ReadMapElevations()
        {
            string name = ReadName(original, HeaderMapName, 16, Encoding.ASCII);
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !name.EndsWith(".SAV", StringComparison.OrdinalIgnoreCase))
                return 0;

            string path = Path.Combine(Path.GetDirectoryName(SavePath), name);
            try
            {
                using (var file = File.OpenRead(path))
                {
                    bool compressed = file.ReadByte() == 0x1F && file.ReadByte() == 0x8B;
                    file.Position = 0;
                    if (!compressed)
                        return ReadMapHeaderElevations(file, name);
                    using (var archive = new GZipStream(file, CompressionMode.Decompress))
                        return ReadMapHeaderElevations(archive, name);
                }
            }
            catch (InvalidDataException) { return 0; }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        private static int ReadMapHeaderElevations(Stream stream, string expectedName)
        {
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                byte[] header = reader.ReadBytes(44);
                if (header.Length != 44)
                    return 0;
                int version = PrototypeFields.Read(header, 0);
                string name = ReadName(header, 4, 16, Encoding.ASCII);
                if ((version != 19 && version != 20) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !String.Equals(Path.GetFileNameWithoutExtension(name),
                        Path.GetFileNameWithoutExtension(expectedName), StringComparison.OrdinalIgnoreCase))
                    return 0;
                // The map header marks each empty floor with one bit starting at bit 1.
                return (~PrototypeFields.Read(header, 0x28) >> 1) & 7;
            }
        }

        private void AddMiscNumber(List<SaveNumber> group, string name, int offset, int minimum, int maximum)
        {
            group.Add(new SaveNumber {
                Index = group.Count, Name = name, Offset = offset, Value = ReadAt(offset), Minimum = minimum, Maximum = maximum
            });
        }

        private void AddCondition(List<SaveCondition> group, string name, int relative, int mask)
        {
            int offset = playerStart + relative;
            group.Add(new SaveCondition {
                Index = group.Count, Name = name, Value = (ReadAt(offset) & mask) != 0, Offset = offset, Mask = mask
            });
        }
    }
}
