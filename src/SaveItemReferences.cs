using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FalloutItemEditor
{
    public static class SaveItemReferences
    {
        private const int MaxFileSize = 128 * 1024 * 1024;
        private const int ObjectPid = 0x2C;
        private const int WeaponAmmoPid = 0x5C;

        public static void RequireUnreferenced(GameCatalog catalog, int pid)
        {
            if (catalog == null)
                throw new ArgumentNullException("catalog");
            if (pid <= 0 || pid > 0xFFFFFF)
                throw new ArgumentOutOfRangeException("pid");

            var referencedBy = new List<string>();
            string saveRoot = Path.Combine(catalog.DataRoot, "SAVEGAME");
            ProjectStore.EnsureNoReparse(saveRoot);
            if (Directory.Exists(saveRoot))
            {
                foreach (string slot in Directory.GetDirectories(saveRoot))
                {
                    if (!SaveRepository.IsSlotFolder(Path.GetFileName(slot)))
                        continue;
                    ProjectStore.EnsureNoReparse(slot);
                    string save = Path.Combine(slot, "SAVE.DAT");
                    if (File.Exists(save))
                        CheckFile(catalog, pid, save, true, referencedBy);
                    CheckMapDirectory(catalog, pid, slot, referencedBy);
                }
            }
            CheckMapDirectory(catalog, pid, Path.Combine(catalog.DataRoot, "MAPS"), referencedBy);
            if (referencedBy.Count != 0)
                throw new InvalidOperationException("物品 PID " + pid + " 仍在存檔、裝填的武器或地圖中使用。" +
                    Environment.NewLine + String.Join(Environment.NewLine, referencedBy) +
                    Environment.NewLine + "請先清除這些引用並儲存，再移除遊戲物品。");
        }

        private static void CheckMapDirectory(GameCatalog catalog, int pid, string directory, List<string> referencedBy)
        {
            ProjectStore.EnsureNoReparse(directory);
            if (!Directory.Exists(directory))
                return;
            foreach (string path in Directory.GetFiles(directory))
            {
                string extension = Path.GetExtension(path);
                if ((!extension.Equals(".SAV", StringComparison.OrdinalIgnoreCase) &&
                     !extension.Equals(".MAP", StringComparison.OrdinalIgnoreCase)) ||
                    Path.GetFileName(path).Equals("AUTOMAP.SAV", StringComparison.OrdinalIgnoreCase))
                    continue;
                CheckFile(catalog, pid, path, false, referencedBy);
            }
        }

        private static void CheckFile(GameCatalog catalog, int pid, string path, bool save, List<string> referencedBy)
        {
            string label = Path.Combine(Path.GetFileName(Path.GetDirectoryName(path)), Path.GetFileName(path));
            try
            {
                ProjectStore.EnsureNoReparse(path);
                byte[] bytes = ReadFile(path);
                int first;
                if (save)
                {
                    if (SaveDocument.ReadHeader(bytes, catalog.MessageEncoding).GameNumber != catalog.GameNumber)
                        throw new InvalidDataException("存檔版本與遊戲不一致。");
                    first = 0x7563;
                    if (bytes.Length < first + 4)
                        throw new InvalidDataException("存檔標頭不完整。");
                }
                else
                {
                    first = 0xEC;
                    if (bytes.Length < first ||
                        (PrototypeFields.Read(bytes, 0) != 19 && PrototypeFields.Read(bytes, 0) != 20))
                        throw new InvalidDataException("地圖格式無法確認。");
                }
                if ((save && SaveDocument.OriginalInventoryReferences(path, bytes, catalog, pid)) ||
                    ContainsItemReference(bytes, first, pid, catalog.FindItemPrototype))
                    referencedBy.Add(label);
            }
            catch (IOException error)
            {
                throw new IOException("無法檢查「" + label + "」是否使用此物品。" + Environment.NewLine + error.Message, error);
            }
            catch (InvalidDataException error)
            {
                throw new IOException("無法檢查「" + label + "」是否使用此物品。" + Environment.NewLine + error.Message, error);
            }
        }

        private static byte[] ReadFile(string path)
        {
            using (var file = File.OpenRead(path))
            {
                bool compressed = file.ReadByte() == 0x1F && file.ReadByte() == 0x8B;
                file.Position = 0;
                if (!compressed)
                    return ReadBounded(file);
                using (var zip = new GZipStream(file, CompressionMode.Decompress))
                    return ReadBounded(zip);
            }
        }

        private static byte[] ReadBounded(Stream file)
        {
            var buffer = new byte[81920];
            using (var result = new MemoryStream())
            {
                int count;
                while ((count = file.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (result.Length + count > MaxFileSize)
                        throw new InvalidDataException("檔案大小超出可檢查範圍。");
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }

        private static bool ContainsItemReference(byte[] data, int first, int pid, Func<int, ItemTemplate> findItem)
        {
            byte high = (byte)(pid >> 16);
            byte mid = (byte)(pid >> 8);
            byte low = (byte)pid;
            for (int position = first + ObjectPid; position <= data.Length - 4; position++)
            {
                if (data[position] != 0 || data[position + 1] != high ||
                    data[position + 2] != mid || data[position + 3] != low)
                    continue;

                if (LooksLikeItem(data, position - ObjectPid, first))
                    return true;

                int weaponStart = position - WeaponAmmoPid;
                if (LooksLikeItem(data, weaponStart, first))
                {
                    int weaponPid = PrototypeFields.Read(data, weaponStart + ObjectPid);
                    ItemTemplate weapon = findItem(weaponPid);
                    if (weapon != null && weapon.Kind == 3)
                        return true;
                }
            }
            return false;
        }

        // The map and inventory serializers share this object header, without
        // the stack quantity word that precedes inventory objects.
        private static bool LooksLikeItem(byte[] data, int start, int first)
        {
            if (start < first || start > data.Length - 0x58)
                return false;

            int tile = PrototypeFields.Read(data, start + 4);
            int frame = PrototypeFields.Read(data, start + 0x18);
            int rotation = PrototypeFields.Read(data, start + 0x1C);
            int fid = PrototypeFields.Read(data, start + 0x20);
            int elevation = PrototypeFields.Read(data, start + 0x28);
            int count = PrototypeFields.Read(data, start + 0x48);
            int capacity = PrototypeFields.Read(data, start + 0x4C);
            return tile >= -1 && tile < 40000 && frame >= -1 && frame < 65536 &&
                rotation >= -1 && rotation <= 5 && fid >= 0 && ((fid >> 24) & 15) == 0 &&
                elevation >= -1 && elevation <= 2 && count >= 0 && count <= capacity && capacity <= 10000;
        }
    }
}
