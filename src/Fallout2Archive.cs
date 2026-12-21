using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    internal sealed class Fallout2Archive : IDisposable
    {
        private sealed class Entry
        {
            public byte Compression;
            public uint DecodedSize;
            public uint StoredSize;
            public uint Offset;
        }

        private const string WorkshopMarker = @"proto\items\f12se_workshop_v1.id";
        private static readonly byte[] WorkshopSignature = Encoding.ASCII.GetBytes("F12se Item Workshop - Fallout 2 - v1");
        private static readonly Regex WorkshopProtoPath = new Regex(
            @"\Aproto\\items\\[a-z0-9_][a-z0-9_.-]*\.pro\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly FileStream stream;
        private readonly string path;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private long dataStart;
        private long directoryStart;
        private uint directoryCount;

        public Fallout2Archive(string path, string messageRelativePath)
        {
            this.path = path;
            stream = File.OpenRead(path);
            try
            {
                ReadDirectory(messageRelativePath);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public IEnumerable<string> EntryPaths { get { return entries.Keys; } }

        private void ReadDirectory(string messageRelativePath)
        {
            const int footerLength = sizeof(uint) * 2;
            const int maximumDirectoryBytes = 32 * 1024 * 1024;
            if (stream.Length < footerLength + sizeof(uint))
                throw InvalidArchive("檔案太短");

            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                stream.Position = stream.Length - footerLength;
                uint directorySize = reader.ReadUInt32();
                uint archiveSize = reader.ReadUInt32();
                if (directorySize < sizeof(uint) || directorySize > maximumDirectoryBytes
                    || archiveSize > stream.Length || archiveSize < (long)directorySize + footerLength)
                    throw InvalidArchive("目錄範圍無效");

                dataStart = stream.Length - archiveSize;
                directoryStart = stream.Length - directorySize - footerLength;
                stream.Position = directoryStart;
                uint count = directoryCount = reader.ReadUInt32();
                long directoryEnd = stream.Length - footerLength;
                if (count > 300000 || count * 18L > directoryEnd - stream.Position)
                    throw InvalidArchive("目錄項目數無效");

                for (uint i = 0; i < count; i++)
                {
                    if (directoryEnd - stream.Position < 18)
                        throw InvalidArchive("目錄提前結束");
                    uint pathLength = reader.ReadUInt32();
                    if (pathLength == 0 || pathLength > 4096 || pathLength + 13L > directoryEnd - stream.Position)
                        throw InvalidArchive("目錄路徑長度無效");

                    string relative = Encoding.ASCII.GetString(reader.ReadBytes((int)pathLength)).Replace('/', '\\');
                    var entry = new Entry
                    {
                        Compression = reader.ReadByte(),
                        DecodedSize = reader.ReadUInt32(),
                        StoredSize = reader.ReadUInt32(),
                        Offset = reader.ReadUInt32()
                    };
                    if (!relative.StartsWith(@"proto\items\", StringComparison.OrdinalIgnoreCase)
                        && !relative.StartsWith(@"proto\scenery\", StringComparison.OrdinalIgnoreCase)
                        && !relative.StartsWith(@"proto\critters\", StringComparison.OrdinalIgnoreCase)
                        && !relative.StartsWith(@"art\critters\", StringComparison.OrdinalIgnoreCase)
                        && !relative.StartsWith(@"data\", StringComparison.OrdinalIgnoreCase)
                        && !relative.StartsWith(Path.GetDirectoryName(messageRelativePath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (entries.ContainsKey(relative))
                        throw InvalidArchive("有重複的物品檔案「" + relative + "」");
                    entries.Add(relative, entry);
                }

                if (stream.Position != directoryEnd)
                    throw InvalidArchive("目錄長度與檔尾記錄不同");
            }
        }

        public byte[] Read(string relative, int maximumDecodedBytes)
        {
            byte[] content;
            if (!TryRead(relative, maximumDecodedBytes, out content))
                throw new FileNotFoundException("找不到物品資料：" + relative, path);
            return content;
        }

        public bool TryRead(string relative, int maximumDecodedBytes, out byte[] content)
        {
            content = null;
            Entry entry;
            if (!entries.TryGetValue(relative, out entry))
                return false;

            long start = dataStart + entry.Offset;
            bool compressed = entry.Compression == 1;
            if (entry.Compression > 1 || entry.DecodedSize == 0 || entry.DecodedSize > maximumDecodedBytes
                || entry.StoredSize == 0 || entry.StoredSize > maximumDecodedBytes * 2L
                || (!compressed && entry.StoredSize != entry.DecodedSize)
                || start > directoryStart || entry.StoredSize > directoryStart - start)
                throw InvalidArchive("物品資料範圍或編碼無效「" + relative + "」");

            stream.Position = start;
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                byte[] stored = reader.ReadBytes((int)entry.StoredSize);
                if (stored.Length != (int)entry.StoredSize)
                    throw InvalidArchive("物品資料提前結束「" + relative + "」");
                content = compressed ? InflateZlib(stored, (int)entry.DecodedSize, relative) : stored;
            }
            return true;
        }

        private byte[] InflateZlib(byte[] stored, int size, string relative)
        {
            const int headerLength = 2;
            const int checksumLength = 4;
            if (stored.Length <= headerLength + checksumLength
                || (stored[0] & 0x0F) != 8 || (stored[0] >> 4) > 7
                || ((stored[0] << 8) | stored[1]) % 31 != 0 || (stored[1] & 0x20) != 0)
                throw InvalidArchive("物品資料的 zlib 標頭無效「" + relative + "」");

            byte[] output = new byte[size];
            using (var body = new MemoryStream(stored, headerLength, stored.Length - headerLength - checksumLength, false))
            using (var decoded = new DeflateStream(body, CompressionMode.Decompress))
            {
                int position = 0;
                while (position < output.Length)
                {
                    int read = decoded.Read(output, position, output.Length - position);
                    if (read == 0)
                        throw InvalidArchive("物品解壓長度小於目錄宣告「" + relative + "」");
                    position += read;
                }
                if (decoded.ReadByte() != -1)
                    throw InvalidArchive("物品解壓長度大於目錄宣告「" + relative + "」");
            }

            const uint divisor = 65521;
            uint a = 1;
            uint b = 0;
            foreach (byte value in output)
            {
                a = (a + value) % divisor;
                b = (b + a) % divisor;
            }
            int checksum = stored.Length - checksumLength;
            uint expected = ((uint)stored[checksum] << 24) | ((uint)stored[checksum + 1] << 16)
                | ((uint)stored[checksum + 2] << 8) | stored[checksum + 3];
            if (expected != ((b << 16) | a))
                throw InvalidArchive("物品資料的 zlib 校驗值不符「" + relative + "」");
            return output;
        }

        public bool IsWorkshopArchive()
        {
            byte[] marker;
            if (!TryRead(WorkshopMarker, 256, out marker) || marker.Length != WorkshopSignature.Length)
                return false;
            for (int i = 0; i < marker.Length; i++)
                if (marker[i] != WorkshopSignature[i])
                    return false;
            return true;
        }

        public Dictionary<string, byte[]> ReadWorkshopPrototypes()
        {
            if (!IsWorkshopArchive() || directoryCount != entries.Count)
                throw InvalidArchive("物品編輯器的補丁識別碼不符，或含其他用途的檔案");
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string relative in entries.Keys)
            {
                if (String.Equals(relative, WorkshopMarker, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!WorkshopProtoPath.IsMatch(relative))
                    throw InvalidArchive("物品編輯器的補丁含無法辨識的檔案「" + relative + "」");
                files.Add(relative, Read(relative, 4096));
            }
            return files;
        }

        public static byte[] CreateWorkshopPatch(IDictionary<string, byte[]> prototypes)
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            files.Add(WorkshopMarker, WorkshopSignature);
            foreach (KeyValuePair<string, byte[]> item in prototypes)
            {
                string relative = item.Key.Replace('/', '\\').ToLowerInvariant();
                if (!WorkshopProtoPath.IsMatch(relative) || item.Value == null ||
                    item.Value.Length < 36 || item.Value.Length > 4096)
                    throw new InvalidDataException("無法寫入 Fallout 2 物品補丁：" + item.Key);
                files.Add(relative, item.Value);
            }

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
            {
                var offsets = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, byte[]> entry in files)
                {
                    offsets.Add(entry.Key, checked((uint)stream.Position));
                    writer.Write(entry.Value);
                }

                long indexStart = stream.Position;
                writer.Write((uint)files.Count);
                foreach (KeyValuePair<string, byte[]> entry in files)
                {
                    byte[] name = Encoding.ASCII.GetBytes(entry.Key);
                    uint length = (uint)entry.Value.Length;
                    writer.Write((uint)name.Length);
                    writer.Write(name);
                    writer.Write((byte)0); // Store these small assets uncompressed.
                    writer.Write(length);
                    writer.Write(length);
                    writer.Write(offsets[entry.Key]);
                }
                uint indexLength = checked((uint)(stream.Position - indexStart));
                uint fileLength = checked((uint)(stream.Position + sizeof(uint) * 2));
                writer.Write(indexLength);
                writer.Write(fileLength);
                writer.Flush();
                return stream.ToArray();
            }
        }

        private InvalidDataException InvalidArchive(string reason)
        {
            return new InvalidDataException("二代 DAT 的" + reason + "：" + path);
        }

        public void Dispose()
        {
            stream.Dispose();
        }
    }
}
