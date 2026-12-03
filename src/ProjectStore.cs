using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    [DataContract]
    public sealed class WorkshopProject
    {
        [DataMember]
        public int GameNumber { get; set; }

        [DataMember]
        public List<WorkshopItem> Items { get; set; }

        public WorkshopProject()
        {
            GameNumber = 1;
            Items = new List<WorkshopItem>();
        }

        [OnDeserializing]
        private void UseLegacyGameNumber(StreamingContext context)
        {
            GameNumber = 1;
        }
    }

    [DataContract]
    public sealed class WorkshopItem
    {
        [DataMember] public int Pid { get; set; }
        [DataMember] public int Kind { get; set; }
        [DataMember] public string FileName { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string Description { get; set; }
        [DataMember] public byte[] Data { get; set; }
        [DataMember(EmitDefaultValue = false)] public string ExpectedHash { get; set; }
    }

    public static partial class ProjectStore
    {
        private static readonly Regex ProtoName = new Regex(
            @"\A(?!(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\.)[A-Za-z0-9_-]{1,8}\.pro\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex HashPattern = new Regex(
            @"\A[0-9A-Fa-f]{64}\z", RegexOptions.CultureInvariant);

        public static WorkshopProject Load(string path)
        {
            return Load(path, 1);
        }

        public static WorkshopProject Load(string path, int gameNumber)
        {
            if (gameNumber != 1 && gameNumber != 2)
                throw new ArgumentOutOfRangeException("gameNumber");
            if (!File.Exists(path)) return new WorkshopProject { GameNumber = gameNumber };
            WorkshopProject project = ReadProject(path);
            RequireProjectGame(project, gameNumber);
            ValidateProject(project);
            return project;
        }

        private static WorkshopProject ReadProject(string path)
        {
            using (var stream = File.OpenRead(path))
                return (WorkshopProject)new DataContractJsonSerializer(typeof(WorkshopProject)).ReadObject(stream);
        }

        public static void Save(string path, WorkshopProject project)
        {
            ValidateProject(project);
            string target = Path.GetFullPath(path);
            bool replace = File.Exists(target);
            if (replace) RequireProjectGame(ReadProject(target), project.GameNumber);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            WriteAtomic(target, SerializeProject(project), replace);
        }

        public static string Apply(GameCatalog catalog, WorkshopProject project, string editorRoot, string backupRoot)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            using (GameWriteLock.Acquire(catalog.GameRoot))
                return ApplyWithGameLock(catalog, project, editorRoot, backupRoot);
        }

        private static string ApplyWithGameLock(GameCatalog catalog, WorkshopProject project, string editorRoot, string backupRoot)
        {
            RequireProjectGame(project, catalog.GameNumber);
            ValidateProject(project);
            if (project.Items.Count == 0) return "";
            if (catalog.GameNumber == 2 && !String.IsNullOrWhiteSpace(editorRoot))
                throw new InvalidDataException("此 F12se 文字設定供初代使用。二代專案須使用自己的遊戲文字檔。");

            string game = Path.GetFullPath(catalog.GameRoot);
            string gameExe = ChildPath(game, catalog.ExeName);
            if (!File.Exists(gameExe)) throw new IOException("找不到所選版本的 Fallout CE 執行檔。");
            RequireGameClosed(gameExe);
            GameCatalog current = GameCatalog.Load(game);
            RequireProjectGame(project, current.GameNumber);
            if (!String.Equals(catalog.ExeName, current.ExeName, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(catalog.DataRoot, current.DataRoot, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(catalog.MessageRelativePath, current.MessageRelativePath, StringComparison.OrdinalIgnoreCase) ||
                catalog.MessageEncoding.CodePage != current.MessageEncoding.CodePage)
                throw new IOException("遊戲資料路徑或語言已變更，請重新選取遊戲資料夾後再套用。");

            string listPath = ChildPath(current.DataRoot, "PROTO", "ITEMS", "ITEMS.LST");
            string[] messageParts = current.MessageRelativePath.Split('/', '\\');
            string msgPath = ChildPath(current.DataRoot, messageParts);
            byte[] listOriginal = ReadExisting(listPath);
            byte[] msgOriginal = ReadExisting(msgPath);
            if (listOriginal != null && !Equal(listOriginal, current.ItemsListBytes) ||
                msgOriginal != null && !Equal(msgOriginal, current.MessageBytes))
                throw new IOException("遊戲物品資料在載入後已變更，請重新載入再套用。");

            var filenames = new HashSet<string>(current.ItemFiles, StringComparer.OrdinalIgnoreCase);
            var deployed = current.Items.ToDictionary(x => x.Pid);
            var deployedMessages = GameCatalog.ReadMessageEntries(current.MessageBytes, current.MessageEncoding);
            var originalItems = project.Items.OrderBy(x => x.Pid).ToArray();
            var projectItems = originalItems.ToDictionary(x => x.Pid);
            var appended = new List<string>();
            var edits = new Dictionary<int, MessageEdit>();
            var writes = new List<WritePlan>();
            bool fallout2 = current.GameNumber == 2;
            string patchPath = null;
            byte[] patchOriginal = null;
            Dictionary<string, byte[]> patchEntries = null;
            bool rebuildPatch = false;
            if (fallout2)
            {
                patchPath = ChooseWorkshopPatch(current);
                patchOriginal = ReadWorkshopPatchBytes(patchPath);
                if ((current.WorkshopPatchPath == null) != (patchOriginal == null))
                    throw new IOException("物品補丁在選取後已變更，請重新載入再套用。");
                if (patchOriginal == null)
                    patchEntries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                else
                {
                    using (var patch = new Fallout2Archive(patchPath, current.MessageRelativePath))
                        patchEntries = patch.ReadWorkshopPrototypes();
                    if (!Equal(patchOriginal, ReadWorkshopPatchBytes(patchPath)))
                        throw new IOException("物品補丁在載入後已變更，請重新載入再套用。");
                }
            }

            foreach (WorkshopItem item in originalItems)
            {
                if (item.Pid <= current.StockCount)
                    throw new InvalidDataException("不可套用到原版物品 ID：" + item.Pid);

                ValidateAmmo(item, projectItems, deployed);
                string target = ChildPath(current.DataRoot, "PROTO", "ITEMS", item.FileName);
                string relative = @"proto\items\" + item.FileName;
                byte[] loose = ReadExisting(target);
                byte[] inPatch = null;
                if (fallout2)
                {
                    if (current.IsArchiveOverride(relative))
                        throw new IOException("另一份補丁 DAT 已使用此物品原型：" + item.FileName);
                    patchEntries.TryGetValue(relative, out inPatch);
                }
                byte[] original = inPatch ?? loose;
                bool existsInList = item.Pid <= current.ItemFiles.Count;
                if (existsInList)
                {
                    if (!String.Equals(current.ItemFiles[item.Pid - 1], item.FileName, StringComparison.OrdinalIgnoreCase))
                        throw PrototypeConflict(item);
                    if (fallout2 && original == null && current.IsMissingCustomPrototype(item.Pid))
                    {
                        if (!CanRestoreMissingPrototype(item, deployedMessages))
                            throw new IOException("找不到物品 " + item.Pid + " 的原型，或專案與先前版本不符。請先還原先前套用的專案再重試。");
                    }
                    else
                    {
                        ItemTemplate previous;
                        if (original == null || !deployed.TryGetValue(item.Pid, out previous) ||
                            previous.Kind != item.Kind || !Equal(previous.Data, original) ||
                            !MatchesOwnership(previous, item, deployedMessages))
                            throw PrototypeConflict(item);
                    }
                }
                else
                {
                    if (item.Pid != current.ItemFiles.Count + appended.Count + 1)
                        throw new InvalidDataException("物品 ID " + item.Pid + " 前方有缺號。請先還原原本佔用前面 ID 的模組。");
                    // A previous interrupted apply might have deposited the same object in our archive.
                    if (loose != null || (inPatch != null && !Equal(inPatch, item.Data)) || !filenames.Add(item.FileName))
                        throw new IOException("物品原型檔名已被使用：" + item.FileName);
                    appended.Add(item.FileName);
                }

                int messageId = item.Pid * 100;
                edits.Add(messageId, new MessageEdit(item.Name, existsInList));
                edits.Add(messageId + 1, new MessageEdit(item.Description, existsInList));
                if (fallout2)
                {
                    if (!Equal(inPatch, item.Data))
                    {
                        patchEntries[relative] = item.Data;
                        rebuildPatch = true;
                    }
                }
                else if (!Equal(original, item.Data))
                    AddGameWrite(current, writes, target, "PROTO/ITEMS/" + item.FileName, original, item.Data);
            }

            if (rebuildPatch)
                writes.Add(new WritePlan(patchPath, "遊戲封存檔", Path.GetFileName(patchPath), patchOriginal,
                    Fallout2Archive.CreateWorkshopPatch(patchEntries)));

            byte[] mergedMessages = MergeMessages(current.MessageBytes, edits, current.MessageEncoding);
            if (!String.IsNullOrWhiteSpace(editorRoot))
            {
                string alias = ChildPath(Path.GetFullPath(editorRoot), "Fallout-CE", "Text", "chs", "game", "pro_item.msg");
                byte[] aliasOriginal = ReadExisting(alias);
                if (aliasOriginal == null)
                    throw new IOException("找不到指定 F12se 目錄內的繁中物品文字檔：" + alias);
                if (!Equal(aliasOriginal, current.MessageBytes) && !Equal(aliasOriginal, mergedMessages))
                    throw new IOException("F12se 的物品文字與遊戲版本不同。請先同步或清空 F12se 路徑後套用遊戲。");
                if (!Equal(aliasOriginal, mergedMessages))
                    writes.Add(new WritePlan(alias, "F12se", "Fallout-CE/Text/chs/game/pro_item.msg", aliasOriginal, mergedMessages));
            }
            if (!Equal(mergedMessages, current.MessageBytes))
                AddGameWrite(current, writes, msgPath, String.Join("/", messageParts), msgOriginal, mergedMessages);
            if (appended.Count > 0)
            {
                byte[] mergedList = AppendLines(current.ItemsListBytes, appended, Encoding.ASCII);
                AddGameWrite(current, writes, listPath, "PROTO/ITEMS/ITEMS.LST", listOriginal, mergedList);
            }

            if (writes.Count == 0)
            {
                UpdateHashes(originalItems);
                return "";
            }

            Action verify = fallout2 ? (Action)(() => VerifyWorkshopPatch(game, patchPath, originalItems)) : null;
            string backup = CommitGameWrites(writes, gameExe, backupRoot, null, verify);
            UpdateHashes(originalItems);
            return backup;
        }

        private static byte[] SerializeProject(WorkshopProject project)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(WorkshopProject)).WriteObject(stream, project);
                return stream.ToArray();
            }
        }

        private static string CommitGameWrites(IList<WritePlan> writes, string gameExe, string backupRoot,
            Action beforeCommit, Action verify)
        {
            if (beforeCommit != null)
                beforeCommit();

            string backupParent = Path.GetFullPath(backupRoot);
            Directory.CreateDirectory(backupParent);
            EnsureNoReparse(backupParent);
            string backup = ChildPath(backupParent, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(backup);
            foreach (WritePlan write in writes)
            {
                ConfirmUnchanged(write);
                if (write.Before == null) continue;
                string backupFile = ChildPath(backup, new[] { write.Scope }.Concat(write.Relative.Split('/')).ToArray());
                Directory.CreateDirectory(Path.GetDirectoryName(backupFile));
                File.WriteAllBytes(backupFile, write.Before);
                if (!Equal(File.ReadAllBytes(backupFile), write.Before))
                    throw new IOException("備份檔驗證失敗：" + backupFile);
            }

            var applied = new List<WritePlan>();
            try
            {
                foreach (WritePlan write in writes)
                {
                    RequireGameClosed(gameExe);
                    ConfirmUnchanged(write);
                    Directory.CreateDirectory(Path.GetDirectoryName(write.Target));
                    if (write.After == null)
                        File.Delete(write.Target);
                    else
                        WriteAtomic(write.Target, write.After, write.Before != null);
                    applied.Add(write);
                    if (!Equal(ReadExisting(write.Target), write.After))
                        throw new IOException("無法驗證套用結果：" + write.Target);
                }
                if (verify != null)
                    verify();
            }
            catch (Exception error)
            {
                var recoveryFailures = new List<string>();
                for (int i = applied.Count - 1; i >= 0; i--)
                {
                    WritePlan write = applied[i];
                    try
                    {
                        if (!Equal(ReadExisting(write.Target), write.After))
                            throw new IOException("檔案在套用後另有變更，已保留該檔。");
                        if (write.Before == null) File.Delete(write.Target);
                        else WriteAtomic(write.Target, write.Before, write.After != null);
                    }
                    catch (Exception restoreError)
                    {
                        recoveryFailures.Add(write.Target + "：" + restoreError.Message);
                    }
                }
                string detail = recoveryFailures.Count == 0 ? "已回復本次寫入的檔案。" :
                    "部分檔案需要從備份手動復原：" + Environment.NewLine + String.Join(Environment.NewLine, recoveryFailures);
                throw new IOException("寫入失敗。" + detail + Environment.NewLine + "備份：" + backup +
                    Environment.NewLine + error.Message, error);
            }

            return backup;
        }

        private static string ChooseWorkshopPatch(GameCatalog catalog)
        {
            if (catalog.WorkshopPatchPath != null)
                return ChildPath(catalog.GameRoot, Path.GetFileName(catalog.WorkshopPatchPath));

            // CE checks every numbered patch and merges them in numeric order.
            // A well-known high free slot works even when lower numbers are unused.
            for (int index = 999; index >= 0; index--)
            {
                string file = ChildPath(catalog.GameRoot, "patch" + index.ToString("D3", CultureInfo.InvariantCulture) + ".dat");
                if (!File.Exists(file) && !Directory.Exists(file))
                    return file;
            }
            throw new IOException("二代的 1000 個補丁 DAT 編號都已使用，無法建立物品補丁。");
        }

        private static byte[] ReadWorkshopPatchBytes(string path)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 128 * 1024 * 1024)
                throw new InvalidDataException("物品編輯器的補丁檔過大，請核對檔案後再重試。");
            return ReadExisting(path);
        }

        private static bool CanRestoreMissingPrototype(WorkshopItem item, IDictionary<int, string> deployedMessages)
        {
            string name;
            string description;
            return !String.IsNullOrEmpty(item.ExpectedHash) &&
                deployedMessages.TryGetValue(item.Pid * 100, out name) &&
                deployedMessages.TryGetValue(item.Pid * 100 + 1, out description) &&
                String.Equals(BaselineHash(item.Data, name, description), item.ExpectedHash, StringComparison.OrdinalIgnoreCase);
        }

        private static IOException PrototypeConflict(WorkshopItem item)
        {
            return new IOException("物品 " + item.Pid + " 與其他版本或模組衝突，請重新載入或用空白 ID 新建。");
        }

        private static void VerifyWorkshopPatch(string game, string patchPath, IEnumerable<WorkshopItem> items)
        {
            GameCatalog verification = GameCatalog.Load(game);
            if (!String.Equals(verification.WorkshopPatchPath, patchPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("二代無法辨識物品編輯器的補丁 DAT。");
            foreach (WorkshopItem item in items)
            {
                ItemTemplate installed = verification.FindItemPrototype(item.Pid);
                if (installed == null || verification.IsArchiveOverride(@"proto\items\" + item.FileName) ||
                    !Equal(installed.Data, item.Data) ||
                    !String.Equals(installed.Name, item.Name, StringComparison.Ordinal) ||
                    !String.Equals(installed.Description, item.Description ?? "", StringComparison.Ordinal))
                    throw new IOException("重讀二代遊戲資料後無法驗證物品 " + item.Pid + "。");
            }
        }

        public static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        public static string BaselineHash(ItemTemplate item)
        {
            if (item == null) throw new ArgumentNullException("item");
            return BaselineHash(item.Data, item.Name, item.Description);
        }

        private static string BaselineHash(byte[] data, string name, string description)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(data.Length);
                writer.Write(data);
                writer.Write(name ?? "");
                writer.Write(description ?? "");
                writer.Flush();
                return Hash(stream.ToArray());
            }
        }

        private static bool MatchesOwnership(ItemTemplate existing, WorkshopItem item,
            IDictionary<int, string> deployedMessages)
        {
            if (!String.IsNullOrEmpty(item.ExpectedHash) &&
                String.Equals(BaselineHash(existing), item.ExpectedHash, StringComparison.OrdinalIgnoreCase))
                return true;

            string name;
            string description;
            return Equal(existing.Data, item.Data) &&
                deployedMessages.TryGetValue(item.Pid * 100, out name) &&
                deployedMessages.TryGetValue(item.Pid * 100 + 1, out description) &&
                String.Equals(name, item.Name, StringComparison.Ordinal) &&
                String.Equals(description, item.Description ?? "", StringComparison.Ordinal);
        }

        private static void UpdateHashes(IEnumerable<WorkshopItem> items)
        {
            foreach (WorkshopItem item in items)
                item.ExpectedHash = BaselineHash(item.Data, item.Name, item.Description);
        }

        private static void AddGameWrite(GameCatalog catalog, ICollection<WritePlan> writes, string target,
            string relative, byte[] before, byte[] after)
        {
            if (catalog.IsArchiveOverride(relative))
                throw new IOException("遊戲會優先讀取補丁 DAT 內的檔案，無法透過資料夾套用：" + relative);
            writes.Add(new WritePlan(target, "遊戲", relative, before, after));
        }

        private static void RequireProjectGame(WorkshopProject project, int gameNumber)
        {
            if (project == null || project.Items == null)
                throw new InvalidDataException("專案沒有物品清單。");
            if (project.GameNumber != gameNumber)
                throw new InvalidDataException("物品專案的遊戲版本與所選版本不符。請開啟對應的一代或二代專案。");
        }

        private static void ValidateProject(WorkshopProject project)
        {
            if (project == null || project.Items == null)
                throw new InvalidDataException("專案沒有物品清單。");
            if (project.GameNumber != 1 && project.GameNumber != 2)
                throw new InvalidDataException("物品專案的遊戲版本無效。");
            var ids = new HashSet<int>();
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (WorkshopItem item in project.Items)
            {
                if (item == null || item.Pid < 1 || item.Pid > 0xFFFFFF || !ids.Add(item.Pid))
                    throw new InvalidDataException("專案含有無效或重複的物品 ID。");
                if (String.IsNullOrEmpty(item.FileName) || !ProtoName.IsMatch(item.FileName) || !files.Add(item.FileName))
                    throw new InvalidDataException("專案含有無效或重複的原型檔名。");
                if (!String.IsNullOrEmpty(item.ExpectedHash) && !HashPattern.IsMatch(item.ExpectedHash))
                    throw new InvalidDataException("物品 " + item.Pid + " 的基準雜湊無效。");
                PrototypeFields.Validate(item, project.GameNumber);
            }
        }

        private static void ValidateAmmo(WorkshopItem weapon, IDictionary<int, WorkshopItem> projectItems,
            IDictionary<int, ItemTemplate> installed)
        {
            if (weapon.Kind != 3 || ReadInt32(weapon.Data, 117) <= 0) return;
            int ammoPid = ReadInt32(weapon.Data, 113);
            if (ammoPid == -1) return;
            WorkshopItem pendingAmmo;
            ItemTemplate existingAmmo;
            byte[] data = null;
            if (projectItems.TryGetValue(ammoPid, out pendingAmmo))
            {
                if (pendingAmmo.Kind == 4) data = pendingAmmo.Data;
            }
            else if (installed.TryGetValue(ammoPid, out existingAmmo) && existingAmmo.Kind == 4)
            {
                data = existingAmmo.Data;
            }
            if (data == null || ReadInt32(data, 57) != ReadInt32(weapon.Data, 109))
                throw new InvalidDataException("武器 " + weapon.Pid + " 指定的預設彈藥不存在，或彈藥口徑與武器不同。");
        }

        private static int ReadInt32(byte[] bytes, int offset)
        {
            return bytes[offset] << 24 | bytes[offset + 1] << 16 |
                bytes[offset + 2] << 8 | bytes[offset + 3];
        }

        private static byte[] MergeMessages(byte[] source, IDictionary<int, MessageEdit> edits, Encoding encoding)
        {
            var seen = new HashSet<int>();
            using (var stream = new MemoryStream(source.Length + edits.Count * 50))
            {
                int start = Utf8PreambleLength(source, encoding);
                stream.Write(source, 0, start);
                while (start < source.Length)
                {
                    int newline = Array.IndexOf(source, (byte)'\n', start);
                    int end = newline < 0 ? source.Length : newline + 1;
                    int bodyEnd = newline < 0 ? end : newline;
                    if (bodyEnd > start && source[bodyEnd - 1] == (byte)'\r') bodyEnd--;
                    int id = MessageId(source, start, bodyEnd);
                    MessageEdit edit;
                    if (edits.TryGetValue(id, out edit))
                    {
                        if (!edit.CanReplace || !seen.Add(id))
                            throw new InvalidDataException("遊戲文字編號 " + id + " 已被使用或有重複，無法安全套用。");

                        string existing = encoding.GetString(source, start, bodyEnd - start);
                        Match entry = Regex.Match(existing, @"\A([ \t]*\{\d+\}[ \t]*\{[^{}]*\}[ \t]*\{)([^{}]*)(\}[ \t]*)\z");
                        if (!entry.Success)
                            throw new InvalidDataException("物品文字 " + id + " 不是單行格式，請先解決文字衝突。");
                        if (String.Equals(entry.Groups[2].Value, edit.Text, StringComparison.Ordinal))
                            stream.Write(source, start, end - start);
                        else
                        {
                            byte[] line = encoding.GetBytes(entry.Groups[1].Value + edit.Text + entry.Groups[3].Value);
                            stream.Write(line, 0, line.Length);
                            stream.Write(source, bodyEnd, end - bodyEnd);
                        }
                    }
                    else stream.Write(source, start, end - start);
                    start = end;
                }

                var missing = edits.Where(x => !seen.Contains(x.Key)).OrderBy(x => x.Key)
                    .Select(x => "{" + x.Key.ToString(CultureInfo.InvariantCulture) + "}{}{" + x.Value.Text + "}");
                return AppendLines(stream.ToArray(), missing, encoding);
            }
        }

        private static int MessageId(byte[] bytes, int start, int end)
        {
            while (start < end && (bytes[start] == (byte)' ' || bytes[start] == (byte)'\t')) start++;
            if (start >= end || bytes[start++] != (byte)'{') return -1;
            int digits = start;
            while (start < end && bytes[start] >= (byte)'0' && bytes[start] <= (byte)'9') start++;
            if (start == digits || start >= end || bytes[start] != (byte)'}') return -1;
            int id;
            return Int32.TryParse(Encoding.ASCII.GetString(bytes, digits, start - digits), NumberStyles.None,
                CultureInfo.InvariantCulture, out id) ? id : -1;
        }

        private static int Utf8PreambleLength(byte[] source, Encoding encoding)
        {
            if (encoding.CodePage == 65001 && source.Length >= 3 &&
                source[0] == 0xEF && source[1] == 0xBB && source[2] == 0xBF)
                return 3;
            return 0;
        }

        private static byte[] AppendLines(byte[] source, IEnumerable<string> lines, Encoding encoding)
        {
            using (var stream = new MemoryStream())
            {
                stream.Write(source, 0, source.Length);
                bool first = true;
                int preambleLength = Utf8PreambleLength(source, encoding);
                int firstBreak = Array.IndexOf(source, (byte)'\n');
                string newline = firstBreak <= 0 || source[firstBreak - 1] == (byte)'\r' ? "\r\n" : "\n";
                foreach (string line in lines)
                {
                    if (first && source.Length > preambleLength &&
                        source[source.Length - 1] != (byte)'\n')
                    {
                        byte[] end = Encoding.ASCII.GetBytes(newline);
                        stream.Write(end, 0, end.Length);
                    }
                    byte[] entry = encoding.GetBytes(line + newline);
                    stream.Write(entry, 0, entry.Length);
                    first = false;
                }
                return stream.ToArray();
            }
        }

        internal static void RequireGameClosed(string targetExe)
        {
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(targetExe)))
            {
                using (process)
                {
                    string exe;
                    try { exe = Path.GetFullPath(process.MainModule.FileName); }
                    catch (InvalidOperationException)
                    {
                        if (process.HasExited) continue;
                        throw;
                    }
                    catch (Win32Exception ex)
                    {
                        throw new IOException("無法確認 CE 執行位置，請關閉遊戲再套用。", ex);
                    }
                    if (String.Equals(exe, targetExe, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("目標遊戲正在執行，請關閉後再套用。");
                }
            }
        }

        private static void ConfirmUnchanged(WritePlan write)
        {
            if (!Equal(ReadExisting(write.Target), write.Before))
                throw new IOException("檔案在準備套用後已變更：" + write.Target);
        }

        internal static string ChildPath(string root, params string[] segments)
        {
            string result = Path.GetFullPath(root);
            EnsureNoReparse(result);
            foreach (string segment in segments)
            {
                if (String.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".." ||
                    segment.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
                    throw new InvalidDataException("無法使用不安全的檔名。");
                result = Path.Combine(result, segment);
                EnsureNoReparse(result);
            }
            return result;
        }

        internal static void EnsureNoReparse(string path)
        {
            if ((File.Exists(path) || Directory.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("拒絕經由重新解析點寫入：" + path);
        }

        private static byte[] ReadExisting(string path)
        {
            EnsureNoReparse(path);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        internal static void WriteAtomic(string path, byte[] bytes, bool overwrite)
        {
            EnsureNoReparse(path);
            string temp = Path.Combine(Path.GetDirectoryName(path), ".fallout-items-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (overwrite) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static bool Equal(byte[] left, byte[] right)
        {
            return left == right || (left != null && right != null && left.SequenceEqual(right));
        }

        private sealed class MessageEdit
        {
            public readonly string Text;
            public readonly bool CanReplace;

            public MessageEdit(string text, bool canReplace)
            {
                Text = text ?? "";
                CanReplace = canReplace;
            }
        }

        private sealed class WritePlan
        {
            public readonly string Target;
            public readonly string Scope;
            public readonly string Relative;
            public readonly byte[] Before;
            public readonly byte[] After;

            public WritePlan(string target, string scope, string relative, byte[] before, byte[] after)
            {
                Target = target;
                Scope = scope;
                Relative = relative;
                Before = before;
                After = after;
            }
        }
    }
}
