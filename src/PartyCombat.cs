using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FalloutItemEditor
{
    internal sealed class PartyCombat
    {
        private const int PacketSize = 0xB4;
        private const int MinimumHitPointsOffset = 0x0C;
        private const int RunAwayIndex = 2;
        private static readonly int[] RunAwayPercent = { 0, 25, 40, 60, 75, 100 };
        private static readonly string[] DispositionKeys = { "custom", "coward", "defensive", "aggressive", "berserk" };
        private static readonly string[] DispositionNames = { "自訂", "膽怯", "防禦", "進攻", "狂暴" };

        // The order and selectable values follow the game's custom tactics dialog.
        private static readonly Rule[] Rules = {
            new Rule("area_attack_mode", "連發", 0x90,
                new[] { "always", "sometimes", "be_sure", "be_careful", "be_absolutely_sure" },
                new[] { "總是連發", "偶爾連發", "確認安全才連發", "連發時避開隊友", "確認絕對安全才連發" },
                "決定適合連發的武器在何種條件下會連發，以及是否避開隊友。"),
            new Rule("run_away_mode", "逃跑", 0xA4,
                new[] { "coward", "finger_hurts", "bleeding", "not_feeling_good", "tourniquet", "never" },
                new[] { "立刻逃跑", "稍有疼痛就跑", "開始流血就跑", "傷勢不輕才跑", "需要止血才跑", "不因生命值逃跑" },
                "用隊友的生命上限設定逃跑門檻。重傷等其他遊戲規則仍可能使隊友逃跑。"),
            new Rule("best_weapon", "武器偏好", 0x94,
                new[] { "no_pref", "melee", "melee_over_ranged", "ranged_over_melee", "ranged", "unarmed" },
                new[] { "無偏好", "近戰", "優先近戰", "優先遠程", "遠程", "徒手" },
                "決定隊友如何在可用武器和徒手攻擊之間取捨。"),
            new Rule("distance", "戰鬥距離", 0x98,
                new[] { "stay_close", "charge", "snipe", "on_your_own", "stay" },
                new[] { "跟隨主角", "往前衝鋒", "保持距離狙擊", "自由移動", "留在原地" },
                "調整隊友在戰鬥中跟隨、接近或遠離敵人的方式。"),
            new Rule("attack_who", "攻擊目標", 0x9C,
                new[] { "whomever_attacking_me", "strongest", "weakest", "whomever", "closest" },
                new[] { "攻擊主角的敵人", "最強敵人", "最弱敵人", "自由選擇", "最近敵人" },
                "決定隊友優先選擇哪一類敵人。"),
            new Rule("chem_use", "用藥方式", 0xA0,
                new[] { "clean", "stims_when_hurt_little", "stims_when_hurt_lots", "sometimes", "anytime" },
                new[] { "不用藥", "輕傷時使用治療針", "重傷時使用治療針", "偶爾使用藥物", "隨時可以使用藥物" },
                "決定何時使用背包裡的治療針或其他藥物。")
        };

        private sealed class Rule
        {
            internal readonly string Key;
            internal readonly string Name;
            internal readonly int Offset;
            internal readonly string[] Keys;
            internal readonly string[] Names;
            internal readonly string Help;

            internal Rule(string key, string name, int offset, string[] keys, string[] names, string help)
            {
                Key = key;
                Name = name;
                Offset = offset;
                Keys = keys;
                Names = names;
                Help = help;
            }
        }

        private readonly int originalPacket;
        private readonly int customPacket;
        private readonly int customOffset = -1;
        private readonly int customCopies;
        private readonly int originalMinimumHitPoints;
        private readonly int[] originalValues = new int[Rules.Length];
        private readonly Dictionary<int, int> pending = new Dictionary<int, int>();
        private readonly Dictionary<int, Dictionary<string, string>> profiles;
        private readonly Dictionary<string, string> partySection;
        private readonly Dictionary<int, string> labels;
        private readonly bool recognized;
        private int packet;

        internal PartyCombat(GameCatalog catalog, int pid, int currentPacket, byte[] original,
            int packetsStart, int packetsEnd, Dictionary<string, string> partySection, int prototypePacket)
        {
            packet = originalPacket = currentPacket;
            MaximumHitPoints = -1;
            if (catalog == null || catalog.GameNumber != 2 || partySection == null || original == null ||
                packetsStart < 0 || packetsEnd < packetsStart || packetsEnd > original.Length ||
                (packetsEnd - packetsStart) % PacketSize != 0)
                return;

            this.partySection = new Dictionary<string, string>(partySection, StringComparer.OrdinalIgnoreCase);
            if ((pid >> 24) != 1 || !HasNumber(this.partySection, "party_member_pid", pid))
                return;

            profiles = ReadProfiles(catalog);
            Dictionary<string, string> profile;
            int prototypeDisposition;
            int currentDisposition;
            if (!profiles.TryGetValue(prototypePacket, out profile) ||
                !TryDisposition(profile, out prototypeDisposition) ||
                !profiles.TryGetValue(packet, out profile) || !TryDisposition(profile, out currentDisposition) ||
                prototypePacket < 0 || prototypePacket > Int32.MaxValue - prototypeDisposition ||
                (long)packet + currentDisposition != prototypePacket + prototypeDisposition)
                return;

            customPacket = prototypePacket + prototypeDisposition;
            for (int offset = packetsStart; offset < packetsEnd; offset += PacketSize)
            {
                if (ReadInt32(original, offset) != customPacket)
                    continue;
                customOffset = offset;
                customCopies++;
            }

            // aiLoad reads every copy in roster order. The last copy supplies the active values.
            if (customOffset >= 0)
            {
                for (int index = 0; index < Rules.Length; index++)
                    originalValues[index] = ReadInt32(original, customOffset + Rules[index].Offset);
                originalMinimumHitPoints = ReadInt32(original, customOffset + MinimumHitPointsOffset);
            }

            labels = ReadLabels(catalog);
            recognized = true;
        }

        internal int MaximumHitPoints { get; set; }
        internal int Packet { get { return packet; } }

        internal bool IsDirty
        {
            get
            {
                if (packet != originalPacket)
                    return true;
                foreach (KeyValuePair<int, int> change in pending)
                    if (change.Value != originalValues[change.Key - 1])
                        return true;
                return false;
            }
        }

        internal string Note
        {
            get
            {
                if (!recognized)
                    return "無法核對這位隊友的戰鬥設定。";
                if (customCopies > 1)
                    return "這個自訂戰術由多位角色共用。可切換此隊友的態度，共用戰術供查閱。";
                if (customOffset < 0)
                    return "這個存檔缺少可核對的自訂戰術。";
                if (packet != customPacket)
                    return "目前使用固定態度。選擇自訂後可調整下列戰術。切回固定態度會保留你調過的自訂值。";
                return "戰術會在遊戲載入此存檔後使用。";
            }
        }

        // Preview the private values that will be saved even if a preset is active again.
        internal IEnumerable<KeyValuePair<string, string>> StoredTactics()
        {
            if (!recognized || customCopies != 1) yield break;
            for (int i = 0; i < Rules.Length; i++)
            {
                int value;
                if (!pending.TryGetValue(i + 1, out value)) value = originalValues[i];
                Rule rule = Rules[i];
                string label = value < 0 || value >= rule.Names.Length ? "沿用遊戲設定" :
                    GetLabel((i + 1) * 100 + value, rule.Names[value]);
                yield return new KeyValuePair<string, string>(GetLabel(i, rule.Name), label);
            }
        }

        internal IList<SaveSelection> Options
        {
            get
            {
                var result = new List<SaveSelection>();
                if (!recognized)
                    return result.AsReadOnly();

                int disposition = customPacket - packet;
                result.Add(new SaveSelection { Index = 0, Value = disposition, Name = "態度", Options = GetDispositionOptions() });
                for (int index = 1; index <= Rules.Length; index++)
                {
                    Rule rule = Rules[index - 1];
                    int value = GetCurrentValue(index);
                    result.Add(new SaveSelection {
                        Index = index, Value = value, Name = GetLabel(index - 1, rule.Name),
                        Options = GetRuleOptions(index, value)
                    });
                }
                return result.AsReadOnly();
            }
        }

        internal string Help(int index)
        {
            if (index == 0)
                return "固定態度帶入一組預設戰術。選擇自訂即可使用這位隊友允許調整的戰術。";
            if (index == RunAwayIndex && !HasMaximumHitPoints)
                return "需要能核對隊友的生命上限，才能依遊戲規則設定逃跑門檻。";
            if (index > 0 && index <= Rules.Length)
                return Rules[index - 1].Help;
            return String.Empty;
        }

        internal void Set(int index, int value)
        {
            if (!recognized || index < 0 || index > Rules.Length ||
                (index == 0 && !CanChooseDisposition(value)) ||
                (index != 0 && !CanChooseRule(index, value)))
                throw new InvalidOperationException("這位隊友無法使用所選的戰鬥設定。");

            if (index == 0)
            {
                packet = customPacket - value;
                return;
            }

            int baseline = originalValues[index - 1];
            if (value == GetDisplayedValue(index, baseline, originalMinimumHitPoints))
                value = baseline;
            if (value != baseline || pending.ContainsKey(index))
                pending[index] = value;
        }

        internal void Apply(Action<int, int> setChange)
        {
            if (setChange == null)
                throw new ArgumentNullException("setChange");

            int runAway;
            bool changedRunAway = pending.TryGetValue(RunAwayIndex, out runAway) && runAway != originalValues[RunAwayIndex - 1];
            if (changedRunAway && !HasMaximumHitPoints)
                throw new InvalidOperationException("目前無法核對隊友的生命上限，請先確認後再儲存逃跑設定。");

            foreach (KeyValuePair<int, int> change in pending)
                setChange(customOffset + Rules[change.Key - 1].Offset, change.Value);

            if (pending.ContainsKey(RunAwayIndex))
            {
                int minHp = changedRunAway
                    ? MaximumHitPoints - MaximumHitPoints * RunAwayPercent[runAway] / 100
                    : originalMinimumHitPoints;
                setChange(customOffset + MinimumHitPointsOffset, minHp);
            }
        }

        private bool HasMaximumHitPoints { get { return MaximumHitPoints > 0 && MaximumHitPoints <= 999; } }

        private IList<SaveOption> GetDispositionOptions()
        {
            var choices = new List<SaveOption>();
            for (int value = 0; value < DispositionKeys.Length; value++)
                if (CanChooseDisposition(value))
                    choices.Add(new SaveOption(value, DispositionNames[value]));
            return choices.AsReadOnly();
        }

        private bool CanChooseDisposition(int value)
        {
            Dictionary<string, string> profile;
            int disposition;
            return value >= 0 && value < DispositionKeys.Length && (value != 0 || customOffset >= 0) &&
                Allows("disposition", DispositionKeys[value]) && profiles.TryGetValue(customPacket - value, out profile) &&
                TryDisposition(profile, out disposition) && disposition == value;
        }

        private IList<SaveOption> GetRuleOptions(int index, int currentValue)
        {
            var choices = new List<SaveOption>();
            Rule rule = Rules[index - 1];
            for (int value = 0; value < rule.Keys.Length; value++)
                if (CanChooseRule(index, value))
                    choices.Add(new SaveOption(value, GetLabel(index * 100 + value, rule.Names[value])));

            if (choices.Count == 0 && currentValue >= 0 && currentValue < rule.Keys.Length)
                choices.Add(new SaveOption(currentValue, GetLabel(index * 100 + currentValue, rule.Names[currentValue])));
            return choices.AsReadOnly();
        }

        private bool CanChooseRule(int index, int value)
        {
            Rule rule = Rules[index - 1];
            return packet == customPacket && customCopies == 1 && Allows("disposition", "custom") &&
                value >= 0 && value < rule.Keys.Length && (index != RunAwayIndex || HasMaximumHitPoints) &&
                Allows(rule.Key, rule.Keys[value]);
        }

        private int GetCurrentValue(int index)
        {
            int value;
            if (packet == customPacket && customOffset >= 0)
            {
                if (!pending.TryGetValue(index, out value))
                    value = originalValues[index - 1];
                return GetDisplayedValue(index, value, originalMinimumHitPoints);
            }

            Dictionary<string, string> profile = profiles[packet];
            Rule rule = Rules[index - 1];
            string key;
            value = profile.TryGetValue(rule.Key, out key) ? FindKey(rule.Keys, key) : -1;
            int minimumHitPoints;
            if (index == RunAwayIndex && TryGetNumber(profile, "min_hp", out minimumHitPoints))
                return GetDisplayedValue(index, value, minimumHitPoints);
            return value;
        }

        private int GetDisplayedValue(int index, int value, int minimumHitPoints)
        {
            if (index != RunAwayIndex || value != -1 || !HasMaximumHitPoints)
                return value;

            long ratio = 100L * minimumHitPoints / MaximumHitPoints;
            for (value = RunAwayPercent.Length - 1; value >= 0; value--)
                if (ratio >= RunAwayPercent[value])
                    break;
            return value;
        }

        private bool Allows(string field, string key)
        {
            string values;
            if (!partySection.TryGetValue(field, out values) || String.IsNullOrEmpty(values))
                return false;
            foreach (string value in values.Split(','))
                if (String.Equals(value.Trim(), key, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private string GetLabel(int id, string fallback)
        {
            string name;
            return labels.TryGetValue(id, out name) && !String.IsNullOrWhiteSpace(name) ? name : fallback;
        }

        private static bool TryDisposition(Dictionary<string, string> profile, out int disposition)
        {
            string value;
            disposition = profile.TryGetValue("disposition", out value) ? FindKey(DispositionKeys, value) : -1;
            return disposition >= 0;
        }

        private static int FindKey(string[] keys, string value)
        {
            for (int index = 0; index < keys.Length; index++)
                if (String.Equals(keys[index], value, StringComparison.OrdinalIgnoreCase))
                    return index;
            return -1;
        }

        private static bool HasNumber(Dictionary<string, string> fields, string key, int expected)
        {
            int number;
            return TryGetNumber(fields, key, out number) && number == expected;
        }

        private static bool TryGetNumber(Dictionary<string, string> fields, string key, out int number)
        {
            string value;
            number = 0;
            return fields.TryGetValue(key, out value) && Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];
        }

        private static Dictionary<int, string> ReadLabels(GameCatalog catalog)
        {
            try
            {
                return GameCatalog.ReadMessageEntries(catalog.ReadEffectiveResource(@"text\cht\game\custom.msg"), catalog.MessageEncoding);
            }
            catch (IOException) { return new Dictionary<int, string>(); }
            catch (InvalidDataException) { return new Dictionary<int, string>(); }
            catch (UnauthorizedAccessException) { return new Dictionary<int, string>(); }
            catch (DecoderFallbackException) { return new Dictionary<int, string>(); }
        }

        private static Dictionary<int, Dictionary<string, string>> ReadProfiles(GameCatalog catalog)
        {
            var profiles = new Dictionary<int, Dictionary<string, string>>();
            var ambiguous = new HashSet<int>();
            var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            byte[] bytes;
            try { bytes = catalog.ReadEffectiveResource(@"data\ai.txt"); }
            catch (IOException) { return profiles; }
            catch (InvalidDataException) { return profiles; }
            catch (UnauthorizedAccessException) { return profiles; }

            using (var reader = new StringReader(Encoding.ASCII.GetString(bytes)))
            {
                Dictionary<string, string> section = null;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int comment = line.IndexOf(';');
                    if (comment >= 0)
                        line = line.Substring(0, comment);
                    line = line.Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                    {
                        string name = line.Substring(1, line.Length - 2).Trim();
                        if (!sections.TryGetValue(name, out section))
                        {
                            section = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            sections.Add(name, section);
                        }
                        continue;
                    }

                    int equals = line.IndexOf('=');
                    if (section != null && equals > 0)
                        section[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                }
            }

            foreach (Dictionary<string, string> section in sections.Values)
            {
                int packetNumber;
                if (!TryGetNumber(section, "packet_num", out packetNumber) || packetNumber < 0 || ambiguous.Contains(packetNumber))
                    continue;
                if (profiles.ContainsKey(packetNumber))
                {
                    profiles.Remove(packetNumber);
                    ambiguous.Add(packetNumber);
                }
                else
                    profiles.Add(packetNumber, section);
            }
            return profiles;
        }
    }
}
