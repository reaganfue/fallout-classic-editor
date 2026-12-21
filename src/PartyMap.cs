using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FalloutItemEditor
{
    internal sealed class PartyMap
    {
        private const int MapHeaderSize = 236;
        private const int ElevationTileBytes = 40000;
        private const int ScriptExtentSize = 16;
        private const int MinimumScriptSize = 64;
        private const int MinimumObjectSize = 88;
        private const int MinimumInventoryRecordSize = 4 + MinimumObjectSize;
        private const int CritterObjectSize = 128;
        private const int MaximumInventoryDepth = 64;
        private const int CritterType = 1;
        private const int PartyObjectIdBase = 18000;
        private const string SceneryDirectory = @"proto\scenery\";

        private readonly byte[] data;
        private readonly GameCatalog catalog;
        private readonly HashSet<int> requested = new HashSet<int>();
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly Dictionary<int, int> members = new Dictionary<int, int>();
        private readonly Dictionary<int, int> sceneryKinds = new Dictionary<int, int>();
        private List<string> sceneryFiles;
        private int version;
        private int position;

        private PartyMap(byte[] data, GameCatalog catalog, IEnumerable<int> memberIds)
        {
            this.data = data;
            this.catalog = catalog;
            foreach (int id in memberIds)
            {
                if (id <= PartyObjectIdBase || !requested.Add(id))
                    throw new InvalidDataException("隊友名單的物件 ID 無效或重複。");
            }
        }

        internal static Dictionary<int, int> Locate(byte[] map, string mapName, GameCatalog catalog,
            IEnumerable<int> memberIds, HashSet<int> objectIds)
        {
            if (catalog == null || catalog.GameNumber != 2 || map == null ||
                String.IsNullOrEmpty(mapName) || memberIds == null || objectIds == null)
                throw new InvalidDataException("無法讀取此存檔的二代隊友地圖。");

            var reader = new PartyMap(map, catalog, memberIds);
            reader.ReadHeader(mapName);
            reader.SkipScripts();
            catalog.ReadFallout2Resources(readResource =>
            {
                reader.ReadObjects(readResource);
                return true;
            });
            if (reader.members.Count != reader.requested.Count)
                throw new InvalidDataException("目前地圖缺少名單中的隊友。");

            objectIds.UnionWith(reader.seen);
            return reader.members;
        }

        private void ReadHeader(string mapName)
        {
            Skip(MapHeaderSize);
            version = PrototypeFields.Read(data, 0);
            int flags = PrototypeFields.Read(data, 40);
            string savedName = Encoding.ASCII.GetString(data, 4, 16);
            int terminator = savedName.IndexOf('\0');
            if (terminator >= 0)
                savedName = savedName.Substring(0, terminator);
            if ((version != 19 && version != 20) || (flags & 1) == 0 ||
                !String.Equals(savedName, mapName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("地圖版本、存檔標記或檔名與目前存檔不符。");

            // The map stores global variables before local variables, then tiles for each present elevation.
            SkipVariables(PrototypeFields.Read(data, 48));
            SkipVariables(PrototypeFields.Read(data, 32));
            for (int mask = 2; mask <= 8; mask <<= 1)
            {
                if ((flags & mask) == 0)
                    Skip(ElevationTileBytes);
            }
        }

        private void SkipVariables(int count)
        {
            if (count < 0 || count > (data.Length - position) / 4)
                throw new InvalidDataException("存檔地圖的變數數量無效。");
            Skip(count * 4);
        }

        private void SkipScripts()
        {
            for (int type = 0; type < 5; type++)
            {
                int count = ReadNext();
                if (count < 0 || count > (data.Length - position) / MinimumScriptSize)
                    throw new InvalidDataException("存檔地圖的腳本數量無效。");

                int actual = 0;
                for (int remaining = count; remaining > 0; remaining -= ScriptExtentSize)
                {
                    // An extent always has 16 records, even when its last records are padding.
                    for (int index = 0; index < ScriptExtentSize; index++)
                    {
                        int scriptType = ReadNext() >> 24;
                        Skip(MinimumScriptSize - 4);
                        if (scriptType == 1)
                            Skip(8);
                        else if (scriptType == 2)
                            Skip(4);
                    }
                    int used = ReadNext();
                    if (used < 1 || used > ScriptExtentSize)
                        throw new InvalidDataException("存檔地圖的腳本區塊長度無效。");
                    actual += used;
                    Skip(4);
                }
                if (actual != count)
                    throw new InvalidDataException("存檔地圖的腳本區塊數量不符。");
            }
        }

        private void ReadObjects(Func<string, int, byte[]> readResource)
        {
            int remaining = ReadNext();
            if (remaining < 0 || remaining > (data.Length - position) / MinimumObjectSize)
                throw new InvalidDataException("存檔地圖的物件總數無效。");
            for (int elevation = 0; elevation < 3; elevation++)
            {
                int count = ReadNext();
                if (count < 0 || count > remaining || count > (data.Length - position) / MinimumObjectSize)
                    throw new InvalidDataException("存檔地圖的樓層物件數量無效。");
                for (int index = 0; index < count; index++)
                    ReadObject(0, readResource);
                remaining -= count;
            }
            if (remaining != 0 || position != data.Length)
                throw new InvalidDataException("存檔地圖的物件數量或檔尾不符。");
        }

        private void ReadObject(int depth, Func<string, int, byte[]> readResource)
        {
            if (depth >= MaximumInventoryDepth)
                throw new InvalidDataException("存檔地圖的背包或容器巢狀過深。");

            int start = position;
            Skip(MinimumObjectSize);
            int id = PrototypeFields.Read(data, start);
            int pid = PrototypeFields.Read(data, start + 0x2C);
            int type = pid >> 24;
            int childCount = PrototypeFields.Read(data, start + 0x48);
            int capacity = PrototypeFields.Read(data, start + 0x4C);
            if (childCount < 0 || childCount > capacity)
                throw new InvalidDataException("存檔地圖的背包或容器容量無效。");

            seen.Add(id);
            if (requested.Contains(id))
            {
                if (depth != 0 || type != CritterType || id != PartyObjectIdBase + (pid & 0xFFFFFF)
                    || members.ContainsKey(id))
                    throw new InvalidDataException("隊友物件的身分、位置或物件 ID 無效。");
                members.Add(id, start);
            }

            SkipObjectDetails(pid, type, readResource);
            if (childCount > (data.Length - position) / MinimumInventoryRecordSize)
                throw new InvalidDataException("存檔地圖的背包或容器資料不完整。");
            for (int index = 0; index < childCount; index++)
            {
                if (ReadNext() < 1)
                    throw new InvalidDataException("存檔地圖的背包物品數量無效。");
                ReadObject(depth + 1, readResource);
            }
        }

        private void SkipObjectDetails(int pid, int type, Func<string, int, byte[]> readResource)
        {
            switch (type)
            {
                case 0:
                    ItemTemplate item = catalog.FindItemPrototype(pid);
                    if (item == null || item.Kind < 0 || item.Kind > 6)
                        throw new InvalidDataException("存檔地圖缺少可辨識的物品原型，PID " + pid + "。");
                    if (item.Kind == 3)
                        Skip(8);
                    else if (item.Kind >= 4)
                        Skip(4);
                    return;
                case CritterType:
                    Skip(CritterObjectSize - MinimumObjectSize);
                    return;
                case 2:
                    int kind = GetSceneryKind(pid, readResource);
                    if (kind == 0 || (version == 19 && (kind == 3 || kind == 4)))
                        Skip(4);
                    else if (kind >= 1 && kind <= 4)
                        Skip(8);
                    return;
                case 3: // Wall
                case 4: // Tile
                    return;
                case 5:
                    if (pid >= 0x05000010 && pid <= 0x05000017)
                        Skip(16);
                    return;
                default:
                    // Prototype-less entities such as spatial script objects use PID -1.
                    if (pid != -1)
                        throw new InvalidDataException("存檔地圖含有未知的物件類型，PID " + pid + "。");
                    return;
            }
        }

        private int GetSceneryKind(int pid, Func<string, int, byte[]> readResource)
        {
            int kind;
            if (sceneryKinds.TryGetValue(pid, out kind))
                return kind;

            try
            {
                if (sceneryFiles == null)
                    sceneryFiles = GameCatalog.ReadItemFiles(readResource(SceneryDirectory + "scenery.lst", 8 * 1024 * 1024));
                int index = (pid & 0xFFFFFF) - 1;
                if (index < 0 || index >= sceneryFiles.Count)
                    throw new InvalidDataException("存檔地圖的場景原型不在清單內，PID " + pid + "。");
                byte[] prototype = readResource(SceneryDirectory + sceneryFiles[index], 4096);
                if (prototype.Length < 36 || PrototypeFields.Read(prototype, 0) != pid)
                    throw new InvalidDataException("存檔地圖的場景原型與清單不符，PID " + pid + "。");

                kind = PrototypeFields.Read(prototype, 32);
            }
            catch (FileNotFoundException error)
            {
                throw new InvalidDataException("存檔地圖找不到場景原型，PID " + pid + "。", error);
            }
            if (kind < 0 || kind > 5)
                throw new InvalidDataException("存檔地圖的場景原型無法辨識，PID " + pid + "。");
            sceneryKinds.Add(pid, kind);
            return kind;
        }

        private int ReadNext()
        {
            int start = position;
            Skip(4);
            return PrototypeFields.Read(data, start);
        }

        private void Skip(int count)
        {
            if (count > data.Length - position)
                throw new InvalidDataException("存檔地圖資料提前結束。");
            position += count;
        }
    }
}
