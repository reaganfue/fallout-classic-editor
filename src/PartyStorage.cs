using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutItemEditor
{
    internal sealed class PartyStorage
    {
        private static string FileHash(string path)
        {
            ProjectStore.EnsureNoReparse(path);
            using (var stream = File.OpenRead(path))
            using (SHA256 digest = SHA256.Create())
                return BitConverter.ToString(digest.ComputeHash(stream)).Replace("-", "");
        }

        internal static Dictionary<string, string> Snapshot(string slotDirectory)
        {
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Collect(slotDirectory, String.Empty, files);
            return files;
        }

        private static void Collect(string path, string prefix, Dictionary<string, string> files)
        {
            ProjectStore.EnsureNoReparse(path);
            foreach (string file in Directory.GetFiles(path))
            {
                string name = Path.GetFileName(file);
                if (!SaveRepository.SaveWriteTemporary.IsMatch(name))
                    files.Add(prefix + name, FileHash(file));
            }
            foreach (string child in Directory.GetDirectories(path))
                Collect(child, prefix + Path.GetFileName(child) + "\\", files);
        }

        private static string Fingerprint(Dictionary<string, string> snapshot)
        {
            var data = new StringBuilder();
            foreach (string key in snapshot.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                data.Append(key.ToUpperInvariant()).Append('\n').Append(snapshot[key]).Append('\n');
            return PrototypeFields.Hash(Encoding.UTF8.GetBytes(data.ToString()));
        }

        private static string PendingPath(string slot)
        {
            return ProjectStore.ChildPath(Path.GetDirectoryName(slot), ".fallout-party-" + Path.GetFileName(slot) + ".pending");
        }

        // Only the backup revision is stored. A marker never supplies a path to open or restore.
        internal static string CheckPending(string slot, bool writing)
        {
            string marker = PendingPath(slot);
            if (!File.Exists(marker))
                return null;
            string[] lines = new FileInfo(marker).Length <= 256 ? File.ReadAllLines(marker) : new string[0];
            if (lines.Length != 3 || !Regex.IsMatch(lines[0], @"\A[0-9]{8}-[0-9]{6}-[0-9a-f]{8}\z")
                || !Regex.IsMatch(lines[1], @"\A[0-9A-F]{64}\z") || !Regex.IsMatch(lines[2], @"\A[0-9A-F]{64}\z"))
                throw new IOException("上次儲存的紀錄不完整。請先核對整槽備份與紀錄檔 " + marker);
            string current = Fingerprint(Snapshot(slot));
            if (current != lines[1] && current != lines[2])
                throw new IOException("上次儲存中斷，此槽內容不完整或已變更。請先保留現況，關閉遊戲後從備份 "
                    + lines[0] + "\\" + Path.GetFileName(slot) + " 還原整個槽位，再重新載入。");
            if (writing)
                File.Delete(marker);
            return (current == lines[2] ? "上次儲存已寫入並核對，請勿重複操作。" :
                "這一槽與上次寫入前的內容相同。") + " 備份編號 " + lines[0];
        }

        internal sealed class CleanupException : IOException
        {
            internal readonly string Backup;
            internal CleanupException(string backup, Exception cause)
                : base("已寫入並核對，清理暫存檔失敗。勿重複修改。備份位置 " + backup, cause)
            {
                Backup = backup;
            }
        }

        internal static string Commit(string slot, string backup, string gameExe,
            Dictionary<string, string> before, Dictionary<string, byte[]> files)
        {
            if (before == null || !before.ContainsKey("SAVE.DAT"))
                throw new InvalidDataException("缺少隊友存檔的原始紀錄，請重新載入此槽位。");
            string original = Fingerprint(before);
            if (Fingerprint(Snapshot(slot)) != original)
                throw new IOException("存檔或配套檔案已在別處更新。請重新載入此槽位後再修改。");

            var after = new Dictionary<string, string>(before, StringComparer.OrdinalIgnoreCase);
            var changes = new List<Change>();
            foreach (var file in files.OrderBy(f => f.Key.Equals("SAVE.DAT", StringComparison.OrdinalIgnoreCase)))
            {
                if (!before.ContainsKey(file.Key) || file.Value == null || file.Value.Length == 0)
                    throw new InvalidDataException("隊友存檔缺少必要資料，請重新載入此槽位。");
                after[file.Key] = PrototypeFields.Hash(file.Value);
                if (after[file.Key] != before[file.Key])
                    changes.Add(new Change(slot, file.Key, file.Value, before[file.Key], after[file.Key]));
            }
            if (changes.Count == 0)
                return String.Empty;

            SaveRepository.CopySlot(slot, backup);
            if (Fingerprint(Snapshot(backup)) != original || Fingerprint(Snapshot(slot)) != original)
                throw new IOException("備份與原始槽位內容不符，尚未寫入。請重新載入。");
            string expected = Fingerprint(after);
            string marker = PendingPath(slot);
            string revision = Path.GetFileName(Path.GetDirectoryName(backup));
            ProjectStore.WriteAtomic(marker, Encoding.UTF8.GetBytes(revision + "\n" + original + "\n" + expected), false);
            try
            {
                foreach (var change in changes)
                {
                    ProjectStore.RequireGameClosed(gameExe);
                    change.Replace();
                }
                if (Fingerprint(Snapshot(slot)) != expected)
                    throw new IOException("寫入後整槽內容不符。");
            }
            catch (Exception error)
            {
                try
                {
                    ProjectStore.RequireGameClosed(gameExe);
                    for (int i = changes.Count - 1; i >= 0; i--)
                        changes[i].Undo();
                    File.Delete(marker);
                }
                catch (Exception undoError)
                {
                    throw new IOException("儲存中斷，無法確認已復原。請保留現況並核對整槽備份 " + backup
                        + Environment.NewLine + undoError.Message, new AggregateException(error, undoError));
                }
                throw new IOException("儲存未完成，已撤回本次寫入。請重新載入。備份位置 " + backup
                    + Environment.NewLine + error.Message, error);
            }

            // Once the new slot has been verified, cleanup failure must never roll it back.
            try
            {
                foreach (var change in changes)
                    change.Cleanup();
                File.Delete(marker);
            }
            catch (Exception error)
            {
                throw new CleanupException(backup, error);
            }
            return backup;
        }

        private sealed class Change
        {
            private readonly string target, before, after;
            private readonly byte[] bytes;
            private readonly string Previous;
            private bool installed;
            private string outgoing;

            internal Change(string slot, string file, byte[] data, string oldHash, string newHash)
            {
                target = ProjectStore.ChildPath(slot, file.Split('\\'));
                Previous = Path.Combine(Path.GetDirectoryName(target), ".fallout-items-" + Guid.NewGuid().ToString("N") + ".tmp");
                bytes = data;
                before = oldHash;
                after = newHash;
            }

            internal void Replace()
            {
                string temp = Path.Combine(Path.GetDirectoryName(target), ".fallout-items-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    if (FileHash(temp) != after || FileHash(target) != before)
                        throw new IOException("檔案在準備寫入時已變更：" + target);
                    File.Replace(temp, target, Previous);
                    installed = true;
                    outgoing = FileHash(Previous);
                    if (outgoing != before || FileHash(target) != after)
                        throw new IOException("替換前後的檔案不符：" + target);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }

            internal void Undo()
            {
                if (!installed && !File.Exists(Previous))
                    return;
                if (FileHash(target) != after || FileHash(Previous) != outgoing)
                    throw new IOException("檔案另有變更，已停止復原：" + target);
                // Move back the actual outgoing file, including any update racing the replacement.
                File.Replace(Previous, target, null);
                if (FileHash(target) != outgoing)
                    throw new IOException("復原後內容不符：" + target);
            }

            internal void Cleanup()
            {
                if (FileHash(Previous) != before)
                    throw new IOException("原檔的暫存副本已變更，請核對 " + Previous);
                File.Delete(Previous);
            }
        }
    }
}
