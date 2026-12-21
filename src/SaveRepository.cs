using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    public sealed class SaveSlot
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string PlayerName { get; private set; }
        public DateTime Modified { get; private set; }

        internal SaveSlot(string id, string name, string playerName, DateTime modified)
        {
            Id = id;
            Name = name;
            PlayerName = playerName;
            Modified = modified;
        }

        public override string ToString()
        {
            return String.IsNullOrWhiteSpace(Name) ? Id : Name + " (" + Id + ")";
        }
    }

    public static class SaveRepository
    {
        private const string SaveFileName = "SAVE.DAT";
        private const uint MaximumSaveLength = 32 * 1024 * 1024;
        private static readonly Regex SlotPattern = new Regex(@"\ASLOT[0-9]{1,4}\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static readonly Regex SaveWriteTemporary = new Regex(
            @"\A(?:SAVE\.DAT~RF[0-9a-f]+\.TMP(?:\.TMP)?|\.fallout-items-[0-9a-f]{32}\.tmp)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static IList<SaveSlot> List(GameCatalog catalog)
        {
            string root = SaveRoot(catalog);
            var slots = new List<SaveSlot>();
            if (!Directory.Exists(root))
                return slots;

            foreach (string dir in Directory.GetDirectories(root))
            {
                string id = Path.GetFileName(dir);
                if (!IsSlotFolder(id) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    continue;

                string savePath = Path.Combine(dir, SaveFileName);
                if (!File.Exists(savePath) || (File.GetAttributes(savePath) & FileAttributes.ReparsePoint) != 0)
                    continue;

                var header = new byte[91];
                try
                {
                    using (var stream = new FileStream(savePath, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new BinaryReader(stream))
                        header = reader.ReadBytes(header.Length);
                }
                catch (IOException) { continue; }

                SaveHeader metadata;
                try { metadata = SaveDocument.ReadHeader(header, catalog.MessageEncoding); }
                catch (InvalidDataException) { continue; }
                if (metadata.GameNumber == catalog.GameNumber)
                    slots.Add(new SaveSlot(id, metadata.SaveName, metadata.PlayerName, File.GetLastWriteTime(savePath)));
            }

            return slots.OrderBy(slot => Int32.Parse(slot.Id.Substring(4), CultureInfo.InvariantCulture))
                .ThenBy(slot => slot.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static SaveDocument Open(GameCatalog catalog, string slot)
        {
            string path = SavePath(catalog, slot);
            string notice = catalog.GameNumber == 2 ? PartyStorage.CheckPending(Path.GetDirectoryName(path), false) : null;
            SaveDocument document = SaveDocument.Load(path, catalog);
            document.RecoveryNotice = notice;
            return document;
        }

        public static string Save(GameCatalog catalog, SaveDocument document, string backupRoot)
        {
            if (catalog == null || document == null)
                throw new ArgumentNullException(catalog == null ? "catalog" : "document");
            if (catalog.GameNumber != document.GameNumber)
                throw new InvalidOperationException("存檔版本與目前選擇的遊戲不符。");

            string slot = Path.GetFileName(Path.GetDirectoryName(document.SavePath));
            string path = SavePath(catalog, slot);
            if (!String.Equals(path, Path.GetFullPath(document.SavePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("存檔不在目前選擇的遊戲目錄。");

            using (GameWriteLock.Acquire(catalog.GameRoot))
                return SaveOnce(catalog, document, path, slot, backupRoot);
        }

        private static string SaveOnce(GameCatalog catalog, SaveDocument document, string path, string slot, string backupRoot)
        {
            string gameExe = ProjectStore.ChildPath(catalog.GameRoot, catalog.ExeName);
            ProjectStore.RequireGameClosed(gameExe);
            string directory = Path.GetDirectoryName(path);
            if (catalog.GameNumber == 2)
                PartyStorage.CheckPending(directory, true);
            byte[] original = ReadSave(path);
            RequireOriginal(document, original);

            bool party = document.HasPartyChanges;
            Dictionary<string, byte[]> files = null;
            if (party || document.HasAddedInventory)
            {
                GameCatalog current = GameCatalog.Load(catalog.GameRoot);
                if (current.GameNumber != catalog.GameNumber ||
                    !String.Equals(current.DataRoot, catalog.DataRoot, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("遊戲的資料位置已變更。請重新選擇遊戲資料夾。");
                document.VerifyAddedPrototypes(current);
                if (party)
                    files = new Dictionary<string, byte[]>(document.PartyFiles(current), StringComparer.OrdinalIgnoreCase);
            }
            byte[] edited = document.ToBytes();
            if (SaveDocument.ReadHeader(edited).GameNumber != catalog.GameNumber)
                throw new InvalidDataException("編輯後的存檔版本不符。");
            if (party)
                files.Add(SaveFileName, edited);
            else if (original.SequenceEqual(edited))
                return String.Empty;

            string backupParent = Path.GetFullPath(backupRoot);
            string saveParent = SaveRoot(catalog).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if ((backupParent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
                .StartsWith(saveParent, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("備份位置必須設在遊戲存檔資料夾之外。");

            string revision = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string backup = ProjectStore.ChildPath(backupParent, revision, slot);
            if (party)
                return PartyStorage.Commit(directory, backup, gameExe, document.PartySnapshot, files);

            CopySlot(directory, backup);
            string backupSave = ProjectStore.ChildPath(backup, SaveFileName);
            if (!ReadSave(backupSave).SequenceEqual(original))
                throw new IOException("存檔在備份期間已變更，請重新載入。");

            ProjectStore.RequireGameClosed(gameExe);
            RequireOriginal(document, ReadSave(path));
            ProjectStore.WriteAtomic(path, edited, true);
            if (!ReadSave(path).SequenceEqual(edited))
                throw new IOException("存檔寫入後校驗失敗，原始槽位備份位於 " + backup);
            return backup;
        }

        private static void RequireOriginal(SaveDocument document, byte[] bytes)
        {
            if (!String.Equals(PrototypeFields.Hash(bytes), document.OriginalHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("存檔已在別處更新。請重新載入此槽位後再修改。");
        }

        private static string SaveRoot(GameCatalog catalog)
        {
            if (catalog == null)
                throw new ArgumentNullException("catalog");
            return ProjectStore.ChildPath(catalog.DataRoot, "SAVEGAME");
        }

        private static string SavePath(GameCatalog catalog, string slot)
        {
            if (!IsSlotFolder(slot))
                throw new ArgumentException("請選擇有效的存檔槽位。", "slot");
            return ProjectStore.ChildPath(SaveRoot(catalog), slot, SaveFileName);
        }

        internal static bool IsSlotFolder(string slot)
        {
            return !String.IsNullOrEmpty(slot) && SlotPattern.IsMatch(slot);
        }

        private static byte[] ReadSave(string path)
        {
            ProjectStore.EnsureNoReparse(path);
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 91 || stream.Length > MaximumSaveLength)
                    throw new InvalidDataException("存檔大小無效。");
                byte[] data = reader.ReadBytes((int)stream.Length);
                if (data.Length != stream.Length)
                    throw new IOException("讀取存檔時資料長度改變。");
                return data;
            }
        }

        internal static void CopySlot(string source, string destination)
        {
            ProjectStore.EnsureNoReparse(source);
            ProjectStore.EnsureNoReparse(destination);
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                string name = Path.GetFileName(file);
                if (SaveWriteTemporary.IsMatch(name))
                    continue;
                ProjectStore.EnsureNoReparse(file);
                string backup = ProjectStore.ChildPath(destination, name);
                File.Copy(file, backup);
            }

            foreach (string folder in Directory.GetDirectories(source))
            {
                string backup = ProjectStore.ChildPath(destination, Path.GetFileName(folder));
                CopySlot(folder, backup);
            }
        }
    }
}
