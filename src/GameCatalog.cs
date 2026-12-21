using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    public sealed class ItemTemplate
    {
        public int Pid { get; set; }
        public int Kind { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public byte[] Data { get; set; }

        public override string ToString()
        {
            return Name + " (PID " + Pid.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    public sealed class GameCatalog
    {
        private const string ItemDirectory = @"proto\items";
        private const string ItemRegistry = @"proto\items\items.lst";
        private const string ItemMessages = @"text\english\game\pro_item.msg";
        private const int MaximumTableSize = 8 * 1024 * 1024;
        private const int MaximumProtoSize = 4096;
        private const int MaximumItemCount = 25000;
        private static readonly Encoding Gbk =
            Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        private static readonly Regex FileNamePattern =
            new Regex(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\.pro\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex MessagePattern =
            new Regex(@"\{\s*(?<id>-?\d+)\s*\}\{[^{}]*\}\{(?<body>[^{}]*)\}", RegexOptions.CultureInvariant);

        private readonly Dictionary<int, ItemTemplate> allItems = new Dictionary<int, ItemTemplate>();
        private readonly Dictionary<string, byte[]> saveResources =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> archiveOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> workshopFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<int> volatilePrototypes = new HashSet<int>();
        private static readonly Regex PatchNamePattern =
            new Regex(@"\Apatch\d{3}\.dat\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public int GameNumber { get; private set; }
        public string ExeName { get; private set; }
        public string MessageRelativePath { get; private set; }
        public Encoding MessageEncoding { get; private set; }
        public string GameRoot { get; private set; }
        public string DataRoot { get; private set; }
        public string MasterPath { get; private set; }
        internal string CritterPath { get; private set; }
        public byte[] ItemsListBytes { get; private set; }
        public byte[] MessageBytes { get; private set; }
        public List<string> ItemFiles { get; private set; }
        public List<ItemTemplate> Items { get; private set; }
        public IList<ItemTemplate> InventoryItems { get; private set; }
        public int StockCount { get; private set; }
        internal string WorkshopPatchPath { get; private set; }

        public bool IsDurablyInstalled(int pid)
        {
            return allItems.ContainsKey(pid) && !volatilePrototypes.Contains(pid);
        }

        public bool IsRetiredPrototype(int pid)
        {
            return pid > StockCount && pid <= ItemFiles.Count &&
                String.Equals(ItemFiles[pid - 1], RetiredPrototypeName(pid), StringComparison.OrdinalIgnoreCase);
        }

        internal static string RetiredPrototypeName(int pid)
        {
            return "retired_" + pid.ToString("D8", CultureInfo.InvariantCulture) + ".pro";
        }

        internal bool IsMissingCustomPrototype(int pid)
        {
            return GameNumber == 2 && pid > StockCount && pid <= ItemFiles.Count &&
                !allItems.ContainsKey(pid) && !IsRetiredPrototype(pid);
        }

        internal bool HasArchivedPrototype(string relativePath)
        {
            string relative = relativePath.Replace('/', Path.DirectorySeparatorChar);
            return archiveOverrides.Contains(relative) || workshopFiles.Contains(relative);
        }

        public bool IsArchiveOverride(string relativePath)
        {
            return archiveOverrides.Contains(relativePath.Replace('/', '\\'));
        }

        public static GameCatalog Load(string gameRoot)
        {
            if (String.IsNullOrWhiteSpace(gameRoot))
                throw new ArgumentException("請選擇繁中 CE 遊戲資料夾。", "gameRoot");

            string root = Path.GetFullPath(gameRoot);
            bool firstGame = File.Exists(Path.Combine(root, "fallout-ce.exe"));
            bool secondGame = File.Exists(Path.Combine(root, "fallout2-ce.exe"));
            if (firstGame == secondGame)
                throw new InvalidDataException("請選擇只含 fallout-ce.exe 或 fallout2-ce.exe 的繁中 CE 資料夾：" + root);

            var catalog = new GameCatalog
            {
                GameRoot = root,
                GameNumber = firstGame ? 1 : 2,
                ExeName = firstGame ? "fallout-ce.exe" : "fallout2-ce.exe",
                MessageRelativePath = firstGame ? ItemMessages : @"text\cht\game\pro_item.msg",
                MessageEncoding = firstGame ? Gbk : new UTF8Encoding(false, true)
            };

            if (secondGame)
                RequireStandardFallout2Paths(root);

            string configPath = GameInstall.ConfigurationFile(firstGame ? 1 : 2, root);
            if (!File.Exists(configPath))
                throw new InvalidDataException("找不到遊戲設定檔：" + configPath);

            Dictionary<string, string> settings = ReadIniSection(configPath, "system");
            string language = GetSetting(settings, "language", "english");
            if (firstGame && (GetSetting(settings, "gbk_messages", "0") != "1"
                || !language.Equals("english", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("目前支援使用 GBK 設定及 english 文字目錄的初代繁中 CE。");
            if (secondGame && !language.Equals("cht", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("目前支援使用 UTF-8 及 cht 文字目錄的二代繁中 CE。");

            catalog.MasterPath = ResolveSettingPath(root, GetSetting(settings, "master_dat", "master.dat"));
            if (secondGame)
                catalog.CritterPath = ResolveSettingPath(root, GetSetting(settings, "critter_dat", "critter.dat"));
            catalog.DataRoot = ResolveSettingPath(root, GetSetting(settings, "master_patches", "data"));
            if (firstGame)
            {
                using (var archive = new MasterArchive(catalog.MasterPath))
                    catalog.ReadContents(archive.Read, null);
            }
            else
            {
                catalog.ReadFallout2(delegate(Func<string, int, byte[]> master, Func<string, int, byte[]> patch)
                {
                    catalog.ReadContents(master, patch);
                    return true;
                });
            }
            return catalog;
        }

        internal T ReadFallout2Resources<T>(Func<Func<string, int, byte[]>, T> useResources,
            Func<string, int, byte[]> beforeMaster = null)
        {
            return ReadFallout2((master, patch) => useResources(
                (relative, limit) => ReadResource(relative, limit, beforeMaster == null ? master :
                    (name, size) => beforeMaster(name, size) ?? master(name, size), patch)));
        }

        private T ReadFallout2<T>(Func<Func<string, int, byte[]>, Func<string, int, byte[]>, T> useArchives)
        {
            var patches = new List<Fallout2Archive>();
            try
            {
                var patchPaths = new List<string>();
                foreach (string file in Directory.GetFiles(GameRoot, "*.dat"))
                {
                    if (PatchNamePattern.IsMatch(Path.GetFileName(file)))
                        patchPaths.Add(file);
                }
                patchPaths.Sort(StringComparer.OrdinalIgnoreCase);
                string resolutionPatch = Path.Combine(GameRoot, "f2_res.dat");
                if (File.Exists(resolutionPatch))
                    patchPaths.Add(resolutionPatch);

                // In Fallout 2 CE, numbered patches load after loose data and later archives win.
                for (int i = patchPaths.Count - 1; i >= 0; i--)
                {
                    var patch = new Fallout2Archive(patchPaths[i], MessageRelativePath);
                    patches.Add(patch);
                    if (PatchNamePattern.IsMatch(Path.GetFileName(patchPaths[i])) && patch.IsWorkshopArchive())
                    {
                        if (WorkshopPatchPath != null && !String.Equals(WorkshopPatchPath, patchPaths[i], StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("找到兩份物品編輯器補丁。請先清查重複的 patch 檔再繼續。");
                        WorkshopPatchPath = patchPaths[i];
                        workshopFiles.UnionWith(patch.EntryPaths);
                    }
                    else
                        archiveOverrides.UnionWith(patch.EntryPaths);
                }

                using (var archive = new Fallout2Archive(MasterPath, MessageRelativePath))
                {
                    return useArchives(archive.Read, (relative, limit) =>
                    {
                        foreach (Fallout2Archive patch in patches)
                        {
                            byte[] contents;
                            if (patch.TryRead(relative, limit, out contents))
                                return contents;
                        }
                        return null;
                    });
                }
            }
            finally
            {
                foreach (Fallout2Archive patch in patches)
                    patch.Dispose();
            }
        }

        private void ReadContents(Func<string, int, byte[]> readArchive,
            Func<string, int, byte[]> readOverride)
        {
            StockCount = ReadItemFiles(readArchive(ItemRegistry, MaximumTableSize)).Count;
            ItemsListBytes = ReadResource(ItemRegistry, MaximumTableSize, readArchive, readOverride);
            MessageBytes = ReadResource(MessageRelativePath, MaximumTableSize, readArchive, readOverride);
            ItemFiles = ReadItemFiles(ItemsListBytes);
            Dictionary<int, string> names = ReadMessageEntries(MessageBytes, MessageEncoding);
            Items = new List<ItemTemplate>();
            var inventoryItems = new List<ItemTemplate>();

            for (int i = 0; i < ItemFiles.Count; i++)
            {
                int pid = i + 1;
                if (IsRetiredPrototype(pid))
                    continue;
                string relative = ItemDirectory + "\\" + ItemFiles[i];
                byte[] prototype;
                try
                {
                    prototype = ReadResource(relative, MaximumProtoSize, readArchive, readOverride);
                }
                catch (FileNotFoundException)
                {
                    if (GameNumber != 2 || pid <= StockCount)
                        throw;
                    // Fallout 2 CE clears loose prototypes. The entry remains reserved
                    // so the owning project can restore it without assigning a new PID.
                    continue;
                }
                if (prototype.Length < 36)
                    throw new InvalidDataException("原型檔缺少標頭：" + relative);

                int kind = ReadInt32(prototype, 32);
                int requiredLength = kind == 0 ? 129 : kind == 3 ? 122 : kind == 4 ? 81 : 36;
                bool editable = kind == 0 || kind == 3 || kind == 4;
                if (prototype.Length < requiredLength || (editable && ReadInt32(prototype, 0) != pid))
                    throw new InvalidDataException("原型檔尺寸或物品 ID 和清單不符：" + relative + " (PID " + pid + ")");

                int messageId = ReadInt32(prototype, 4);
                string name;
                string description;
                if (!names.TryGetValue(messageId, out name) || String.IsNullOrWhiteSpace(name))
                    name = Path.GetFileNameWithoutExtension(ItemFiles[i]);
                if (messageId == Int32.MaxValue || !names.TryGetValue(messageId + 1, out description))
                    description = String.Empty;

                var item = new ItemTemplate
                {
                    Pid = pid,
                    Kind = kind,
                    Name = name,
                    Description = description,
                    Data = prototype
                };
                if (GameNumber == 2 && !archiveOverrides.Contains(relative) && !workshopFiles.Contains(relative) &&
                    File.Exists(Path.Combine(DataRoot, relative)))
                    volatilePrototypes.Add(pid);
                allItems.Add(pid, item);
                if (kind >= 0 && kind <= 6)
                    inventoryItems.Add(item);
                if (editable)
                    Items.Add(item);
            }
            InventoryItems = inventoryItems.AsReadOnly();
        }

        public ItemTemplate FindItemPrototype(int pid)
        {
            ItemTemplate item;
            return allItems.TryGetValue(pid, out item) ? item : null;
        }

        public byte[] ReadEffectiveResource(string relative)
        {
            if (String.IsNullOrWhiteSpace(relative))
                throw new ArgumentException("缺少遊戲資料路徑。", "relative");
            relative = relative.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative))
                throw new InvalidDataException("遊戲資料路徑必須是相對路徑。");
            foreach (string part in relative.Split(Path.DirectorySeparatorChar))
                if (part.Length == 0 || part == "." || part == ".." ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
                    throw new InvalidDataException("遊戲資料路徑無效。");

            if (String.Equals(relative, ItemRegistry, StringComparison.OrdinalIgnoreCase))
                return (byte[])ItemsListBytes.Clone();
            if (String.Equals(relative, MessageRelativePath, StringComparison.OrdinalIgnoreCase))
                return (byte[])MessageBytes.Clone();

            byte[] bytes;
            if (!saveResources.TryGetValue(relative, out bytes))
            {
                if (GameNumber == 1)
                {
                    using (var archive = new MasterArchive(MasterPath))
                        bytes = ReadResource(relative, MaximumTableSize, archive.Read, null);
                }
                else
                {
                    bytes = ReadFallout2((master, patch) => ReadResource(relative, MaximumTableSize, master, patch));
                }
                saveResources.Add(relative, bytes);
            }
            return (byte[])bytes.Clone();
        }

        private byte[] ReadResource(string relative, int limit, Func<string, int, byte[]> readArchive,
            Func<string, int, byte[]> readOverride)
        {
            if (readOverride != null)
            {
                byte[] contents = readOverride(relative, limit);
                if (contents != null)
                    return contents;
            }

            string loose = Path.Combine(DataRoot, relative);
            if (File.Exists(loose))
            {
                using (FileStream stream = File.OpenRead(loose))
                {
                    if (stream.Length <= 0 || stream.Length > limit)
                        throw new InvalidDataException("資料檔的大小無效：" + loose);
                    return ReadExact(stream, (int)stream.Length);
                }
            }
            return readArchive(relative, limit);
        }

        public static List<string> ReadItemFiles(byte[] data)
        {
            List<string> names = new List<string>();
            using (StringReader reader = new StringReader(Encoding.ASCII.GetString(data)))
            {
                string row;
                while ((row = reader.ReadLine()) != null)
                {
                    // The engine uses the physical line number as the PID and ends the filename at the first space.
                    int comment = row.IndexOf(' ');
                    string name = comment < 0 ? row : row.Substring(0, comment);
                    if (row.Length > 254 || !FileNamePattern.IsMatch(name))
                        throw new InvalidDataException("物品清單第 " + (names.Count + 1) + " 行的原型檔名無效。");
                    names.Add(name);
                    if (names.Count > MaximumItemCount)
                        throw new InvalidDataException("物品清單超過可讀取的大小。");
                }
            }
            if (names.Count == 0)
                throw new InvalidDataException("物品清單是空的。");
            return names;
        }

        public static Dictionary<int, string> ReadMessageEntries(byte[] data)
        {
            return ReadMessageEntries(data, Gbk);
        }

        public static Dictionary<int, string> ReadMessageEntries(byte[] data, Encoding encoding)
        {
            string text = encoding.GetString(data);
            Dictionary<int, string> messages = new Dictionary<int, string>();
            foreach (Match entry in MessagePattern.Matches(text))
            {
                int id;
                if (!Int32.TryParse(entry.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    throw new InvalidDataException("物品文字檔含有無效的文字 ID。");
                messages[id] = entry.Groups["body"].Value;
            }
            if (messages.Count == 0)
                throw new InvalidDataException("物品文字檔沒有可讀取的項目。");
            return messages;
        }

        private static void RequireStandardFallout2Paths(string root)
        {
            string sfallConfig = Path.Combine(root, "ddraw.ini");
            if (!File.Exists(sfallConfig))
                return;

            Dictionary<string, string> misc = ReadIniSection(sfallConfig, "Misc");
            string template = GetSetting(misc, "PatchFile", "patch%03d.dat");
            if (!String.Equals(template, "patch%03d.dat", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ddraw.ini 的 PatchFile 設定使用自訂補丁名稱，目前僅支援 patch%03d.dat。");
            string configFile = GetSetting(misc, "ConfigFile", "fallout2.cfg");
            if (!String.Equals(configFile, "fallout2.cfg", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ddraw.ini 的 ConfigFile 設定指定了其他二代設定檔。");
        }

        private static Dictionary<string, string> ReadIniSection(string path, string section)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool insideSection = false;
            foreach (string source in File.ReadLines(path, Encoding.Default))
            {
                int endComment = source.IndexOf(';');
                string line = (endComment < 0 ? source : source.Substring(0, endComment)).Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    int endSection = line.IndexOf(']');
                    if (endSection > 0)
                        insideSection = line.Substring(1, endSection - 1).Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!insideSection || line.StartsWith("#", StringComparison.Ordinal))
                    continue;

                int separator = line.IndexOf('=');
                if (separator > 0)
                    values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
            }
            return values;
        }

        private static string GetSetting(Dictionary<string, string> settings, string key, string fallback)
        {
            string value;
            return settings.TryGetValue(key, out value) && value.Length > 0 ? value : fallback;
        }

        private static string ResolveSettingPath(string root, string value)
        {
            return Path.GetFullPath(Path.Combine(root, value));
        }

        private static int ReadInt32(byte[] buffer, int offset)
        {
            return unchecked((int)(((uint)buffer[offset] << 24) | ((uint)buffer[offset + 1] << 16)
                | ((uint)buffer[offset + 2] << 8) | buffer[offset + 3]));
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int position = 0;
            while (position < buffer.Length)
            {
                int read = stream.Read(buffer, position, buffer.Length - position);
                if (read == 0)
                    throw new EndOfStreamException("Fallout 資料檔提前結束。");
                position += read;
            }
            return buffer;
        }

        private sealed class MasterArchive : IDisposable
        {
            private sealed class Entry
            {
                public uint Flags;
                public uint Offset;
                public uint Size;
                public uint StoredSize;
            }

            private readonly FileStream stream;
            private readonly Dictionary<string, Entry> items = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

            public MasterArchive(string path)
            {
                stream = File.OpenRead(path);
                try
                {
                    ReadIndex();
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }

            private void ReadIndex()
            {
                if (stream.Length < 16)
                    throw new InvalidDataException("MASTER.DAT 檔案太短。");

                uint directoryCount = ReadUInt32();
                uint signature = ReadUInt32();
                uint reserved = ReadUInt32();
                if (directoryCount == 0 || directoryCount > 10000 || signature == 0 || reserved != 0)
                    throw new InvalidDataException("MASTER.DAT 的目錄標頭不是初代 Fallout 格式。");

                stream.Position = 16;
                string[] directories = new string[directoryCount];
                for (int i = 0; i < directories.Length; i++)
                    directories[i] = ReadArchiveName();

                foreach (string directory in directories)
                {
                    uint fileCount = ReadUInt32();
                    if (fileCount > 100000 || stream.Length - stream.Position < 12 + 17L * fileCount)
                        throw new InvalidDataException("MASTER.DAT 目錄的檔案數無效：" + directory);
                    stream.Position += 12;
                    for (uint i = 0; i < fileCount; i++)
                    {
                        string name = ReadArchiveName();
                        string key = directory == "." ? name : directory + "\\" + name;
                        uint flags = ReadUInt32();
                        uint offset = ReadUInt32();
                        uint size = ReadUInt32();
                        uint storedSize = ReadUInt32();
                        if (!key.StartsWith(ItemDirectory + "\\", StringComparison.OrdinalIgnoreCase)
                            && !key.StartsWith(@"data", StringComparison.OrdinalIgnoreCase)
                            && !key.StartsWith(@"text\english\game", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (items.ContainsKey(key))
                            throw new InvalidDataException("MASTER.DAT 有重複的物品資料：" + key);
                        items.Add(key, new Entry { Flags = flags, Offset = offset, Size = size, StoredSize = storedSize });
                    }
                }
            }

            public byte[] Read(string relative, int maximumDecodedBytes)
            {
                Entry item;
                if (!items.TryGetValue(relative, out item))
                    throw new FileNotFoundException("找不到物品資料：" + relative);

                bool raw = item.Flags == 0x20;
                uint length = raw ? item.Size : item.StoredSize;
                if ((!raw && item.Flags != 0x40) || item.Size == 0 || item.Size > maximumDecodedBytes
                    || length == 0 || length > maximumDecodedBytes * 2L
                    || item.Offset > stream.Length || length > stream.Length - item.Offset)
                {
                    throw new InvalidDataException("MASTER.DAT 的物品資料範圍或編碼無效：" + relative);
                }

                stream.Position = item.Offset;
                byte[] rawData = ReadExact(stream, (int)length);
                return raw ? rawData : Decompress(rawData, (int)item.Size);
            }

            private uint ReadUInt32()
            {
                int b1 = stream.ReadByte();
                int b2 = stream.ReadByte();
                int b3 = stream.ReadByte();
                int b4 = stream.ReadByte();
                if (b4 < 0)
                    throw new EndOfStreamException("MASTER.DAT 的目錄提前結束。");
                return ((uint)b1 << 24) | ((uint)b2 << 16) | ((uint)b3 << 8) | (uint)b4;
            }

            private string ReadArchiveName()
            {
                int length = stream.ReadByte();
                if (length <= 0)
                    throw new InvalidDataException("MASTER.DAT 目錄含有空的檔名。");
                byte[] name = ReadExact(stream, length);
                foreach (byte character in name)
                {
                    if (character < 0x20 || character > 0x7e)
                        throw new InvalidDataException("MASTER.DAT 的目錄或檔名含有非 ASCII 字元。");
                }
                return Encoding.ASCII.GetString(name).Replace('/', '\\');
            }

            private static byte[] Decompress(byte[] input, int expandedSize)
            {
                byte[] output = new byte[expandedSize];
                int position = 0;
                int written = 0;

                while (position < input.Length)
                {
                    if (input.Length - position < 2)
                        throw new InvalidDataException("MASTER.DAT 的 LZSS 區段缺少長度。");
                    int count = unchecked((short)((input[position] << 8) | input[position + 1]));
                    position += 2;
                    if (count == 0)
                        break;
                    int stored = Math.Abs(count);
                    if (stored > input.Length - position)
                        throw new InvalidDataException("MASTER.DAT 的 LZSS 區段超過資料範圍。");

                    int end = position + stored;
                    if (count < 0)
                    {
                        if (stored > output.Length - written)
                            throw new InvalidDataException("MASTER.DAT 的實際解壓大小超過目錄宣告。");
                        Buffer.BlockCopy(input, position, output, written, stored);
                        written += stored;
                        position = end;
                    }
                    else
                    {
                        DecodeBlock(input, ref position, end, output, ref written);
                    }
                }

                if (written != expandedSize)
                    throw new InvalidDataException("MASTER.DAT 的實際解壓大小與目錄不同。");
                return output;
            }

            private static void DecodeBlock(byte[] input, ref int position, int end, byte[] output, ref int written)
            {
                byte[] dictionary = new byte[4096];
                for (int index = 0; index < 4078; index++)
                    dictionary[index] = 0x20;
                int next = 4078;
                while (position < end)
                {
                    int mask = input[position++];
                    for (int bit = 0; bit < 8 && position < end; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                        {
                            Append(input[position++], dictionary, ref next, output, ref written);
                        }
                        else
                        {
                            if (end - position < 2)
                                throw new InvalidDataException("MASTER.DAT 的 LZSS 區段含有不完整的索引。");
                            int lower = input[position++];
                            int upper = input[position++];
                            int index = lower | ((upper & 0xF0) << 4);
                            int count = (upper & 0x0F) + 3;
                            for (int i = 0; i < count; i++)
                                Append(dictionary[(index + i) & 0xFFF], dictionary, ref next, output, ref written);
                        }
                    }
                }
            }

            private static void Append(byte value, byte[] dictionary, ref int next, byte[] output, ref int written)
            {
                if (written >= output.Length)
                    throw new InvalidDataException("MASTER.DAT 的實際解壓大小超過目錄宣告。");
                output[written++] = value;
                dictionary[next] = value;
                next = (next + 1) & 0xFFF;
            }

            public void Dispose()
            {
                stream.Dispose();
            }
        }
    }
}
