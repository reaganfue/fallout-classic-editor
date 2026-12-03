using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    public static partial class ProjectStore
    {
        public static WorkshopProject RemoveUnpublished(GameCatalog catalog, WorkshopProject project, int pid)
        {
            GameCatalog current = ReloadForRemoval(catalog, project);
            WorkshopItem selected = FindRemovalItem(project, pid);
            if (!String.IsNullOrEmpty(selected.ExpectedHash) || selected.Pid <= current.ItemFiles.Count)
                throw new InvalidOperationException("這件物品曾套用或已登錄，請使用已套用物品的移除流程。");

            var provisional = project.Items.Where(item => item.Pid > current.ItemFiles.Count)
                .OrderBy(item => item.Pid).ToList();
            var movedPids = new Dictionary<int, int>();
            var knownFileNames = new HashSet<string>(current.ItemFiles, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < provisional.Count; i++)
            {
                WorkshopItem item = provisional[i];
                if (item.Pid != current.ItemFiles.Count + 1 + i ||
                    !String.IsNullOrEmpty(item.ExpectedHash) ||
                    !String.Equals(item.FileName, ProtoFileNameForPid(item.Pid), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("專案含不連續或曾登錄的物品草稿，無法安全調整草稿編號。");

                EnsurePrototypeNameUnused(current, item.FileName, knownFileNames);
                if (item.Pid > pid)
                    movedPids.Add(item.Pid, item.Pid - 1);
            }
            EnsureNoProjectAmmoReference(project, pid);

            var result = new WorkshopProject { GameNumber = project.GameNumber };
            foreach (WorkshopItem original in project.Items)
            {
                if (Object.ReferenceEquals(original, selected))
                    continue;

                var item = new WorkshopItem {
                    Pid = original.Pid, Kind = original.Kind, FileName = original.FileName,
                    Name = original.Name, Description = original.Description,
                    Data = (byte[])original.Data.Clone(), ExpectedHash = original.ExpectedHash
                };
                int replacement;
                if (movedPids.TryGetValue(item.Pid, out replacement))
                {
                    item.Pid = replacement;
                    item.FileName = ProtoFileNameForPid(replacement);
                    PrototypeFields.Write(item.Data, 0, replacement);
                    PrototypeFields.Write(item.Data, 4, replacement * 100);
                }
                if (item.Kind == 3 && movedPids.TryGetValue(ReadInt32(item.Data, 113), out replacement))
                    PrototypeFields.Write(item.Data, 113, replacement);
                result.Items.Add(item);
            }
            ValidateProject(result);
            return result;
        }

        public static string RemovePublished(GameCatalog catalog, WorkshopProject project, int pid,
            string editorRoot, string backupRoot, Action<GameCatalog, int> verifyUnreferenced,
            string projectPath = null)
        {
            if (verifyUnreferenced == null)
                throw new ArgumentNullException("verifyUnreferenced");
            if (catalog == null)
                throw new ArgumentNullException("catalog");
            using (GameWriteLock.Acquire(catalog.GameRoot))
                return RemovePublishedWithGameLock(catalog, project, pid, editorRoot, backupRoot, verifyUnreferenced, projectPath);
        }

        private static string RemovePublishedWithGameLock(GameCatalog catalog, WorkshopProject project, int pid,
            string editorRoot, string backupRoot, Action<GameCatalog, int> verifyUnreferenced, string projectPath)
        {
            string gameExe = ChildPath(catalog.GameRoot, catalog.ExeName);
            RequireGameClosed(gameExe);

            GameCatalog current = ReloadForRemoval(catalog, project);
            WorkshopItem selected = FindRemovalItem(project, pid);
            if (pid <= current.StockCount || pid > current.ItemFiles.Count || current.IsRetiredPrototype(pid))
                throw new InvalidOperationException("這個物品 ID 並非可移除的已套用自訂物品。");
            if (String.IsNullOrEmpty(selected.ExpectedHash) ||
                !String.Equals(current.ItemFiles[pid - 1], selected.FileName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("無法從專案確認這件物品的來源。請先存好正確版本的物品專案。");
            if (current.GameNumber == 2 && !String.IsNullOrWhiteSpace(editorRoot))
                throw new InvalidDataException("初代 F12se 文字設定不能用於二代專案。");

            EnsureNoProjectAmmoReference(project, pid);
            foreach (ItemTemplate installed in current.InventoryItems)
                if (installed.Pid != pid && installed.Kind == 3 && ReadInt32(installed.Data, 113) == pid)
                    throw new InvalidOperationException("遊戲中的「" + installed.Name + "」仍使用這件彈藥，請先修改武器。");

            string itemRelative = @"proto\items\" + selected.FileName;
            if (current.IsArchiveOverride(itemRelative))
                throw new IOException("另一份補丁 DAT 含有此物品原型。為保留其他模組，無法移除。");

            var knownFileNames = new HashSet<string>(current.ItemFiles, StringComparer.OrdinalIgnoreCase);
            string retiredName = GameCatalog.RetiredPrototypeName(pid);
            EnsurePrototypeNameUnused(current, retiredName, knownFileNames);
            string listPath = ChildPath(current.DataRoot, "PROTO", "ITEMS", "ITEMS.LST");
            string[] messageParts = current.MessageRelativePath.Split('/', '\\');
            string msgPath = ChildPath(current.DataRoot, messageParts);
            byte[] listBefore = ReadExisting(listPath);
            byte[] msgBefore = ReadExisting(msgPath);
            if (!Equal(listBefore, current.ItemsListBytes) || !Equal(msgBefore, current.MessageBytes))
                throw new IOException("無法確認現有物品清單與文字檔由專案管理，或檔案剛被更動。請重新載入後再試。");

            var messages = GameCatalog.ReadMessageEntries(current.MessageBytes, current.MessageEncoding);
            ItemTemplate effective = current.FindItemPrototype(pid);
            if (effective == null)
            {
                if (!current.IsMissingCustomPrototype(pid) || !CanRestoreMissingPrototype(selected, messages))
                    throw PrototypeConflict(selected);
            }
            else if (!String.Equals(BaselineHash(effective), selected.ExpectedHash, StringComparison.OrdinalIgnoreCase))
                throw PrototypeConflict(selected);

            byte[] retiredRegistry = ReplacePrototypeRegistryLine(listBefore, pid, selected.FileName, retiredName);
            byte[] retainedMessages = RemovePrototypeMessages(msgBefore, pid, current.MessageEncoding);
            var writes = new List<WritePlan>();
            AddGameWrite(current, writes, listPath, "PROTO/ITEMS/ITEMS.LST", listBefore, retiredRegistry);
            AddGameWrite(current, writes, msgPath, String.Join("/", messageParts), msgBefore, retainedMessages);

            if (!String.IsNullOrWhiteSpace(editorRoot))
            {
                string alias = ChildPath(Path.GetFullPath(editorRoot), "Fallout-CE", "Text", "chs", "game", "pro_item.msg");
                byte[] aliasBefore = ReadExisting(alias);
                if (!Equal(aliasBefore, msgBefore))
                    throw new IOException("初代 F12se 的物品文字與遊戲不同。請先同步，才能安全移除。");
                writes.Add(new WritePlan(alias, "F12se", "Fallout-CE/Text/chs/game/pro_item.msg",
                    aliasBefore, retainedMessages));
            }

            bool removesArchived = PlanWorkshopPrototypeRemoval(current, itemRelative, effective, writes);
            string rawPrototype = ChildPath(current.DataRoot, "PROTO", "ITEMS", selected.FileName);
            byte[] rawBytes = ReadExisting(rawPrototype);
            if (rawBytes != null)
            {
                if (effective == null || !Equal(rawBytes, effective.Data))
                    throw new IOException("相同檔名有不同版本的散裝原型。無法確認其所有權，未移除。");
                AddGameWrite(current, writes, rawPrototype, "PROTO/ITEMS/" + selected.FileName, rawBytes, null);
            }
            else if (effective != null && !removesArchived)
                throw new IOException("找不到可由這個專案移除的原型檔案。");

            var remainingProject = new WorkshopProject { GameNumber = project.GameNumber,
                Items = project.Items.Where(item => !Object.ReferenceEquals(item, selected)).ToList() };
            if (!String.IsNullOrWhiteSpace(projectPath))
                PlanProjectRemoval(projectPath, project, remainingProject, writes);

            string backup = CommitGameWrites(writes, gameExe, backupRoot,
                () => verifyUnreferenced(current, pid),
                () => VerifyRetiredPrototype(current, pid));
            project.Items.Remove(selected);
            return backup;
        }

        private static bool PlanWorkshopPrototypeRemoval(GameCatalog catalog, string relative, ItemTemplate effective,
            ICollection<WritePlan> writes)
        {
            if (catalog.WorkshopPatchPath == null)
                return false;
            string patchPath = ChildPath(catalog.GameRoot, Path.GetFileName(catalog.WorkshopPatchPath));
            byte[] before = ReadWorkshopPatchBytes(patchPath);
            if (before == null)
                throw new IOException("物品補丁在確認前已變更，請重新載入再試。");

            Dictionary<string, byte[]> entries;
            using (var patch = new Fallout2Archive(patchPath, catalog.MessageRelativePath))
                entries = patch.ReadWorkshopPrototypes();
            if (!Equal(before, ReadWorkshopPatchBytes(patchPath)))
                throw new IOException("物品補丁在確認前已變更，請重新載入再試。");

            byte[] archived;
            if (!entries.TryGetValue(relative, out archived))
                return false;
            if (effective == null || !Equal(archived, effective.Data))
                throw new IOException("物品補丁中的原型版本與目前讀到的物品不同。");

            entries.Remove(relative);
            // Keep our ownership marker even when the last custom object is retired.
            byte[] after = Fallout2Archive.CreateWorkshopPatch(entries);
            writes.Add(new WritePlan(patchPath, "遊戲封存檔", Path.GetFileName(patchPath), before, after));
            return true;
        }

        private static void PlanProjectRemoval(string projectPath, WorkshopProject original,
            WorkshopProject remaining, ICollection<WritePlan> writes)
        {
            string target = Path.GetFullPath(projectPath);
            byte[] before = ReadExisting(target);
            if (before == null)
                throw new IOException("請先儲存物品專案，再移除已套用的物品。");

            WorkshopProject saved;
            using (var input = new MemoryStream(before, false))
                saved = (WorkshopProject)new DataContractJsonSerializer(typeof(WorkshopProject)).ReadObject(input);
            RequireProjectGame(saved, original.GameNumber);
            ValidateProject(saved);
            if (!Equal(SerializeProject(original), SerializeProject(saved)))
                throw new IOException("專案和磁碟上已儲存的內容不同。請先儲存或重新開啟專案，再移除。");

            writes.Add(new WritePlan(target, "專案", Path.GetFileName(target), before, SerializeProject(remaining)));
        }

        private static GameCatalog ReloadForRemoval(GameCatalog catalog, WorkshopProject project)
        {
            if (catalog == null)
                throw new ArgumentNullException("catalog");
            RequireProjectGame(project, catalog.GameNumber);
            ValidateProject(project);

            GameCatalog current = GameCatalog.Load(catalog.GameRoot);
            RequireProjectGame(project, current.GameNumber);
            if (!String.Equals(current.DataRoot, catalog.DataRoot, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(current.MessageRelativePath, catalog.MessageRelativePath, StringComparison.OrdinalIgnoreCase) ||
                current.MessageEncoding.CodePage != catalog.MessageEncoding.CodePage)
                throw new IOException("遊戲資料路徑已變更。請重新選擇遊戲資料夾。");
            return current;
        }

        private static WorkshopItem FindRemovalItem(WorkshopProject project, int pid)
        {
            WorkshopItem item = project.Items.FirstOrDefault(entry => entry.Pid == pid);
            if (item == null)
                throw new InvalidOperationException("目前專案沒有這個物品。");
            return item;
        }

        private static void EnsureNoProjectAmmoReference(WorkshopProject project, int pid)
        {
            foreach (WorkshopItem weapon in project.Items)
                if (weapon.Pid != pid && weapon.Kind == 3 && ReadInt32(weapon.Data, 113) == pid)
                    throw new InvalidOperationException("專案中的「" + weapon.Name + "」仍使用這件彈藥，請先修改武器。");
        }

        private static void EnsurePrototypeNameUnused(GameCatalog catalog, string fileName, ISet<string> knownNames)
        {
            string relative = @"proto\items\" + fileName;
            string loose = ChildPath(catalog.DataRoot, "PROTO", "ITEMS", fileName);
            if (knownNames.Contains(fileName) || catalog.HasArchivedPrototype(relative) ||
                File.Exists(loose) || Directory.Exists(loose))
                throw new IOException("物品檔名已被登錄或被其他檔案使用：" + fileName);
        }

        private static string ProtoFileNameForPid(int pid)
        {
            return pid.ToString("D8", CultureInfo.InvariantCulture) + ".pro";
        }

        private static byte[] ReplacePrototypeRegistryLine(byte[] source, int pid, string previousName, string retiredName)
        {
            int start = 0;
            for (int index = 1; index < pid; index++)
            {
                int newline = Array.IndexOf(source, (byte)'\n', start);
                if (newline < 0)
                    throw new InvalidDataException("物品清單沒有可確認的原型行。");
                start = newline + 1;
            }
            int end = start;
            while (end < source.Length && source[end] != ' ' && source[end] != '\r' && source[end] != '\n')
                end++;
            if (end <= start || !String.Equals(Encoding.ASCII.GetString(source, start, end - start), previousName,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("物品 ID 對應的原型行與專案不同。");

            using (var output = new MemoryStream(source.Length + 20))
            {
                output.Write(source, 0, start);
                byte[] replacement = Encoding.ASCII.GetBytes(retiredName);
                output.Write(replacement, 0, replacement.Length);
                output.Write(source, end, source.Length - end);
                return output.ToArray();
            }
        }

        private static byte[] RemovePrototypeMessages(byte[] source, int pid, Encoding encoding)
        {
            int nameId = pid * 100;
            int descriptionId = nameId + 1;
            var removed = new HashSet<int>();
            using (var output = new MemoryStream(source.Length))
            {
                int start = Utf8PreambleLength(source, encoding);
                output.Write(source, 0, start);
                while (start < source.Length)
                {
                    int newline = Array.IndexOf(source, (byte)'\n', start);
                    int end = newline < 0 ? source.Length : newline + 1;
                    int bodyEnd = newline < 0 ? end : newline;
                    if (bodyEnd > start && source[bodyEnd - 1] == (byte)'\r')
                        bodyEnd--;
                    int id = MessageId(source, start, bodyEnd);
                    if (id == nameId || id == descriptionId)
                    {
                        string row = encoding.GetString(source, start, bodyEnd - start);
                        if (!removed.Add(id) ||
                            !Regex.IsMatch(row, @"\A[ \t]*\{\d+\}[ \t]*\{[^{}]*\}[ \t]*\{[^{}]*\}[ \t]*\z"))
                            throw new InvalidDataException("自訂物品文字重複或不是單行格式。無法安全移除。");
                    }
                    else
                        output.Write(source, start, end - start);
                    start = end;
                }
                if (removed.Count != 2)
                    throw new InvalidDataException("找不到完整的自訂物品名稱和說明，無法安全移除。");
                return output.ToArray();
            }
        }

        private static void VerifyRetiredPrototype(GameCatalog before, int pid)
        {
            GameCatalog after = GameCatalog.Load(before.GameRoot);
            if (after.ItemFiles.Count != before.ItemFiles.Count ||
                !after.IsRetiredPrototype(pid) || after.FindItemPrototype(pid) != null)
                throw new IOException("重讀遊戲資料後無法驗證物品的保留 ID。");
            for (int index = 0; index < before.ItemFiles.Count; index++)
                if (index != pid - 1 && !String.Equals(after.ItemFiles[index], before.ItemFiles[index], StringComparison.Ordinal))
                    throw new IOException("移除後其他物品的 ID 或檔名已改變。");

            var names = GameCatalog.ReadMessageEntries(after.MessageBytes, after.MessageEncoding);
            if (names.ContainsKey(pid * 100) || names.ContainsKey(pid * 100 + 1))
                throw new IOException("重讀遊戲資料後仍發現已移除物品的文字。");
        }
    }
}