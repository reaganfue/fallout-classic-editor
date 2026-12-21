using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FalloutItemEditor
{
    public sealed class SaveOption
    {
        public int Id { get; private set; }
        public string Name { get; private set; }

        internal SaveOption(int id, string name)
        {
            Id = id;
            Name = name;
        }
    }

    public sealed class SaveSelection
    {
        public int Index { get; internal set; }
        public int Value { get; internal set; }
        public string Name { get; internal set; }
        public IList<SaveOption> Options { get; internal set; }
        internal int Offset { get; set; }
    }

    public sealed partial class SaveDocument
    {
        private const int TaggedSkillCount = 4;
        private const int CharacterTraitCount = 16;
        private const int CharacterSelectedTraitCount = 2;
        private const int CharacterPcStatsSize = 0x14;
        private const int CharacterAiPacketSize = 0xB4;
        private const int MaximumPartyPerkBanks = 256;

        // Max ranks from perk_data / gPerkDescriptions in the corresponding engine.
        // -1 identifies an internal perk whose state can also be granted by game scripts.
        private static readonly int[] Fo1PerkRanks = {
            1, 1, 3, 3, 2, 1, 3, 3, 3, 3, 3, 3, 3, 3, 2, 1,
            3, 1, 3, 3, 1, 1, 1, 1, 1, 1, 3, 1, 3, 2, 1, 1,
            1, 1, 1, 3, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 3,
            3, 3, 3, 1, 1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1
        };
        private static readonly int[] Fo2PerkRanks = {
            1, 1, 3, 2, 2, 1, 3, 3, 3, 1, 3, 2, 3, 3, 1, 1,
            1, 1, 3, 2, 1, 1, 1, 1, 1, 1, 2, 1, 2, 1, 2, 1,
            1, 1, 1, 3, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1,
            1, 3, 3, 1, 1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
            -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1,
            -1, -1, -1, -1, -1, -1, -1
        };
        private static readonly string[] FallbackTraitNames = {
            "新陳代謝快", "粗壯", "嬌小", "慣用單手", "精準", "神風",
            "重手", "快速射擊", "血肉橫飛", "厄運", "善良", "藥物依賴",
            "抗藥性", "夜行者", "熟練", "天賦"
        };

        // Fallout 1 queue event serializers item_d_save, item_wd_save, script_q_save
        // and critter_save_rads add payloads after the common time/type/object header.
        private static readonly int[] Fo1QueuePayloadSizes = { 24, 0, 12, 8, 0, 0, 8, 0, 0, 0, 0, 0, 0 };
        private static readonly int[] PreferenceMaxima = { 2, 2, 3, 2, 1, 1, 1, 1, 1, 1, 1, 50, 1 };

        private sealed class CharacterAiPacket
        {
            public int Number;
            public int MaxDistance;
            public int MinimumHitChance;
        }

        public IList<SaveNumber> Perks { get; private set; }
        public IList<SaveSelection> TaggedSkills { get; private set; }
        public IList<SaveSelection> Traits { get; private set; }
        public bool HasPerks { get { return Perks.Count != 0; } }
        public bool HasTraits { get { return Traits.Count != 0; } }

        private int PlayerPcStatsOffset { get; set; }

        public void SetPerk(int index, int rank)
        {
            SetNumber(Perks[index], rank);
        }

        public void SetTaggedSkill(int index, int skillId)
        {
            SetCharacterSelection(TaggedSkills, index, skillId, SkillCount, "標記技能");
        }

        public void SetTrait(int index, int traitId)
        {
            SetCharacterSelection(Traits, index, traitId, CharacterTraitCount, "特性");
        }

        private void SetCharacterSelection(IList<SaveSelection> rows, int index, int id, int maximum, string label)
        {
            SaveSelection current = rows[index];
            if (current.Value == id)
                return;
            if (id < -1 || id >= maximum)
                throw new ArgumentOutOfRangeException("id", "沒有這個" + label + "。");
            foreach (SaveSelection row in rows)
                if (row.Index != index && id != -1 && row.Value == id)
                    throw new InvalidOperationException(label + "已經選在其他欄位。");
            SetChange(current.Offset, id);
            current.Value = id;
        }

        private void ReadCharacterPerks(int statsStart, int statsSize)
        {
            var noPerks = new List<SaveNumber>();
            var noSelections = new List<SaveSelection>();
            Perks = noPerks.AsReadOnly();
            TaggedSkills = noSelections.AsReadOnly();
            Traits = noSelections.AsReadOnly();
            PlayerPcStatsOffset = -1;

            bool fallout2 = GameNumber == 2;
            int tagsStart = statsStart + statsSize + (fallout2 ? 0x4C : 0x3C);
            if (CanReadSelectionGroup(tagsStart, TaggedSkillCount, SkillCount))
            {
                IList<SaveOption> skillOptions = ReadCharacterOptions(ReadCharacterNames("skill.msg"), 100, SkillNames);
                TaggedSkills = BuildSelectionRows(tagsStart, TaggedSkillCount, "標記技能", skillOptions);
            }

            int firstPerk = tagsStart + TaggedSkillCount * 4;
            int[] ranks = fallout2 ? Fo2PerkRanks : Fo1PerkRanks;
            int partyBanks = fallout2 ? ReadPartyPerkBankCount() : 1;
            if (partyBanks < 1 || !CanReadCharacterRange(firstPerk, ranks.Length * partyBanks * 4))
                return;

            int combatStart = firstPerk + ranks.Length * partyBanks * 4;
            int combatEnd = ReadCharacterCombatEnd(combatStart);
            if (combatEnd < 0)
                return;

            // Perk banks contain 32-bit ranks; plausibility guards against
            // treating unrelated bytes as editable data on a nonstandard save.
            for (int index = 0; index < ranks.Length * partyBanks; index++)
            {
                int value = ReadAt(firstPerk + index * 4);
                if (value < 0 || value > 1000)
                    return;
            }
            Perks = BuildPerkRows(firstPerk, ranks);

            PlayerPcStatsOffset = fallout2
                ? LocateFo2PcStats(combatEnd, partyBanks)
                : (LooksLikeCharacterPcStats(combatEnd) ? combatEnd : -1);
            if (PlayerPcStatsOffset < 0)
                return;

            int afterPcStats = PlayerPcStatsOffset + CharacterPcStatsSize;
            int traitStart = fallout2 ? afterPcStats : ReadFo1CharacterQueueEnd(afterPcStats);
            if (traitStart < 0 || !LooksLikeTraitSection(traitStart))
                return;

            string[] traitNames = (string[])FallbackTraitNames.Clone();
            if (fallout2)
                traitNames[13] = "性感";
            traitMessages = ReadCharacterNames("trait.msg");
            IList<SaveOption> traits = ReadCharacterOptions(traitMessages, 100, traitNames);
            Traits = BuildSelectionRows(traitStart, CharacterSelectedTraitCount, "特性", traits);
        }

        private IList<SaveNumber> BuildPerkRows(int start, int[] ranks)
        {
            perkMessages = ReadCharacterNames("perk.msg");
            var rows = new List<SaveNumber>(ranks.Length);
            for (int index = 0; index < ranks.Length; index++)
            {
                int offset = start + index * 4;
                int value = ReadAt(offset);
                string name;
                if (!perkMessages.TryGetValue(101 + index, out name) || String.IsNullOrWhiteSpace(name))
                    name = "特長 " + index.ToString(CultureInfo.InvariantCulture);
                rows.Add(new SaveNumber {
                    Index = index, Offset = offset, Name = name, Value = value,
                    Minimum = 0, Maximum = Math.Max(value, Math.Max(1, ranks[index]))
                });
            }
            return rows.AsReadOnly();
        }

        private IList<SaveOption> ReadCharacterOptions(Dictionary<int, string> localized, int messageId, string[] fallback)
        {
            var choices = new List<SaveOption> { new SaveOption(-1, "無") };
            for (int index = 0; index < fallback.Length; index++)
            {
                string name;
                if (!localized.TryGetValue(messageId + index, out name) || String.IsNullOrWhiteSpace(name))
                    name = fallback[index];
                choices.Add(new SaveOption(index, name));
            }
            return choices.AsReadOnly();
        }

        private Dictionary<int, string> ReadCharacterNames(string fileName)
        {
            string relativePath = Path.Combine(Path.GetDirectoryName(catalog.MessageRelativePath), fileName);
            try
            {
                byte[] data = catalog.ReadEffectiveResource(relativePath);
                return GameCatalog.ReadMessageEntries(data, catalog.MessageEncoding);
            }
            catch (InvalidDataException)
            {
                // Optional translations may be empty on disk or contain no usable messages.
                return new Dictionary<int, string>();
            }
            catch (IOException)
            {
                return new Dictionary<int, string>();
            }
            catch (DecoderFallbackException)
            {
                return new Dictionary<int, string>();
            }
        }

        private IList<SaveSelection> BuildSelectionRows(int start, int count, string label, IList<SaveOption> choices)
        {
            var rows = new List<SaveSelection>(count);
            for (int index = 0; index < count; index++)
            {
                int offset = start + index * 4;
                rows.Add(new SaveSelection {
                    Index = index, Name = label + " " + (index + 1).ToString(CultureInfo.InvariantCulture),
                    Offset = offset, Value = ReadAt(offset), Options = choices
                });
            }
            return rows.AsReadOnly();
        }

        private bool CanReadSelectionGroup(int start, int count, int optionCount)
        {
            if (!CanReadCharacterRange(start, count * 4))
                return false;
            for (int index = 0; index < count; index++)
            {
                int value = ReadAt(start + index * 4);
                if (value < -1 || value >= optionCount)
                    return false;
            }
            return true;
        }

        private int ReadPartyPerkBankCount()
        {
            Dictionary<string, Dictionary<string, string>> sections = ReadCharacterIni(@"data\party.txt");
            int count = 0;
            while (count <= MaximumPartyPerkBanks)
            {
                Dictionary<string, string> section;
                int pid;
                if (!sections.TryGetValue("Party Member " + count.ToString(CultureInfo.InvariantCulture), out section) ||
                    !ReadCharacterIniNumber(section, "party_member_pid", out pid))
                    break;
                count++;
            }
            return count <= MaximumPartyPerkBanks ? count : 0;
        }

        private int ReadCharacterCombatEnd(int offset)
        {
            if (!CanReadCharacterRange(offset, 4))
                return -1;
            int state = ReadAt(offset);
            if ((state & ~0x0B) != 0)
                return -1;
            if ((state & 1) == 0)
                return offset + 4;

            if (!CanReadCharacterRange(offset, 0x20))
                return -1;
            int total = ReadAt(offset + 0x18);
            if (total < 1 || total > 10000)
                return -1;
            int length = 0x20 + total * (GameNumber == 1 ? 4 : 20);
            return CanReadCharacterRange(offset, length) ? offset + length : -1;
        }

        private int ReadFo1CharacterQueueEnd(int offset)
        {
            if (!CanReadCharacterRange(offset, 4))
                return -1;
            int count = ReadAt(offset);
            if (count < 0 || count > 10000)
                return -1;
            offset += 4;
            for (int index = 0; index < count; index++)
            {
                if (!CanReadCharacterRange(offset, 12))
                    return -1;
                int type = ReadAt(offset + 4);
                if (type < 0 || type >= Fo1QueuePayloadSizes.Length)
                    return -1;
                int length = 12 + Fo1QueuePayloadSizes[type];
                if (!CanReadCharacterRange(offset, length))
                    return -1;
                offset += length;
            }
            return offset;
        }

        private int LocateFo2PcStats(int afterCombat, int maxPackets)
        {
            List<CharacterAiPacket> packets = ReadCharacterAiPackets();
            int found = -1;
            int offset = afterCombat;
            for (int index = 0; index <= maxPackets; index++, offset += CharacterAiPacketSize)
            {
                if (LooksLikeCharacterPcStats(offset) && LooksLikeTraitSection(offset + CharacterPcStatsSize))
                {
                    if (found >= 0)
                        return -1;
                    found = offset;
                }
                if (!MatchesCharacterAiPacket(offset, packets))
                    break;
            }
            return found;
        }

        private List<CharacterAiPacket> ReadCharacterAiPackets()
        {
            var result = new List<CharacterAiPacket>();
            foreach (Dictionary<string, string> section in ReadCharacterIni(@"data\ai.txt").Values)
            {
                string disposition;
                int packet, distance, chance;
                if (section.TryGetValue("disposition", out disposition) &&
                    String.Equals(disposition, "custom", StringComparison.OrdinalIgnoreCase) &&
                    ReadCharacterIniNumber(section, "packet_num", out packet) &&
                    ReadCharacterIniNumber(section, "max_dist", out distance) &&
                    ReadCharacterIniNumber(section, "min_to_hit", out chance))
                    result.Add(new CharacterAiPacket { Number = packet, MaxDistance = distance, MinimumHitChance = chance });
            }
            return result;
        }

        private bool MatchesCharacterAiPacket(int offset, IList<CharacterAiPacket> packets)
        {
            if (!CanReadCharacterRange(offset, CharacterAiPacketSize))
                return false;
            int packet = ReadAt(offset);
            int distance = ReadAt(offset + 4);
            int chance = ReadAt(offset + 8);
            foreach (CharacterAiPacket header in packets)
                if (header.Number == packet && header.MaxDistance == distance && header.MinimumHitChance == chance)
                    return true;
            return false;
        }

        private Dictionary<string, Dictionary<string, string>> ReadCharacterIni(string relativePath)
        {
            var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            byte[] source;
            try { source = catalog.ReadEffectiveResource(relativePath); }
            catch (IOException) { return sections; }

            using (var reader = new StringReader(Encoding.ASCII.GetString(source)))
            {
                Dictionary<string, string> current = null;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int semicolon = line.IndexOf(';');
                    if (semicolon >= 0)
                        line = line.Substring(0, semicolon);
                    line = line.Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        int end = line.IndexOf(']');
                        if (end < 1)
                            continue;
                        string section = line.Substring(1, end - 1).Trim();
                        if (!sections.TryGetValue(section, out current))
                        {
                            current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            sections.Add(section, current);
                        }
                    }
                    else if (current != null)
                    {
                        int equal = line.IndexOf('=');
                        if (equal > 0)
                            current[line.Substring(0, equal).Trim()] = line.Substring(equal + 1).Trim();
                    }
                }
            }
            return sections;
        }

        private static bool ReadCharacterIniNumber(Dictionary<string, string> section, string name, out int number)
        {
            number = 0;
            string value;
            return section.TryGetValue(name, out value) &&
                Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        private bool LooksLikeCharacterPcStats(int offset)
        {
            if (!CanReadCharacterRange(offset, CharacterPcStatsSize))
                return false;
            int unspent = ReadAt(offset);
            int level = ReadAt(offset + 4);
            int experience = ReadAt(offset + 8);
            return unspent >= 0 && level >= 1 && level <= 999 && experience >= 0;
        }

        private bool LooksLikeTraitSection(int start)
        {
            if (!CanReadSelectionGroup(start, CharacterSelectedTraitCount, CharacterTraitCount))
                return false;
            // The two traits are followed by a four-byte automap field, then
            // the native twenty-field preferences record. Corroborate the boundary.
            int preferences = start + CharacterSelectedTraitCount * 4 + 4;
            if (!CanReadCharacterRange(preferences, 0x50))
                return false;
            for (int index = 0; index < PreferenceMaxima.Length; index++)
            {
                int value = ReadAt(preferences + index * 4);
                if (value < 0 || value > PreferenceMaxima[index])
                    return false;
            }
            for (int index = 14; index <= 17; index++)
            {
                int volume = ReadAt(preferences + index * 4);
                if (volume < 0 || volume > 32767)
                    return false;
            }
            return IsCharacterFloatInRange(preferences + 13 * 4, 0, 100) &&
                IsCharacterFloatInRange(preferences + 18 * 4, 0.05f, 10) &&
                IsCharacterFloatInRange(preferences + 19 * 4, 0.05f, 50);
        }

        private bool IsCharacterFloatInRange(int offset, float minimum, float maximum)
        {
            float value = BitConverter.ToSingle(BitConverter.GetBytes(ReadAt(offset)), 0);
            return value >= minimum && value <= maximum;
        }

        private bool CanReadCharacterRange(int offset, int length)
        {
            return offset >= 0 && length >= 0 && offset <= original.Length - length;
        }
    }
}
