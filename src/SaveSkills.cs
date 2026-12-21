using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FalloutItemEditor
{
    public sealed partial class SaveDocument
    {
        private static readonly string[] SkillHelp = {
            "提高一般槍械的命中率。距離和光線也會影響你能否打中。",
            "用轉輪機槍或火箭發射器時更容易命中。武器本身的傷害不變。",
            "想讓雷射手槍或電漿步槍打得更準，就提高這一項。",
            "出拳、踢腿或戴上指虎攻擊時，更容易打中對手。",
            "拿刀、長矛或大錘貼身攻擊時更準。把矛丟出去則看「投擲」。",
            "提高飛刀、擲矛和手榴彈的命中率。能丟多遠還要看力量。",
            "戰鬥後只想補血，可用急救。眼睛或手腳受傷時請用「醫療」。",
            "手臂受傷拿不了槍、腿傷走不快時，用醫療有機會治好。",
            "想繞過守衛時，開啟潛行再靠近。數值高也可能被發現。",
            "遇到鎖住的門或箱子時比較容易打開。電子鎖可搭配電子開鎖器。",
            "從別人身上拿走或放入物品時，較不容易被當場抓到。",
            "有些箱子上了鎖還藏著機關。先用陷阱技能拆掉機關，再開鎖。",
            "要讀電腦資料、分析儀器時用科學。機器壞了則試試「維修」。",
            "遇到故障的機器或發電設備時，較有機會修好它。",
            "有些衝突能靠對話化解。提高口才，說服或唬住對方更容易成功。",
            "和商人換東西時較容易談到好價錢。同一件貨可能少付些錢。",
            "在賭桌上下注時比較有利。仍有可能輸掉賭金。",
            "在世界地圖旅行時，有助於應付隨機遭遇。"
        };

        private int skillDifficulty;
        private readonly string[] skillDescriptions = new string[SkillCount];
        internal string MemberSkillHelp(int index) { return skillDescriptions[index]; }

        // Skills remains the raw save contract. The editor uses the derived percentages below.
        internal bool CanCalculateSkills
        {
            get { return HasTraits && HasPerks && TaggedSkills.Count == TaggedSkillCount; }
        }

        private void ReadSkillMessages()
        {
            var messages = ReadCharacterNames("skill.msg");
            foreach (SaveNumber row in Skills)
            {
                string text;
                if (messages.TryGetValue(100 + row.Index, out text) && !String.IsNullOrWhiteSpace(text))
                    row.Name = text;
                string example = GameNumber == 2 && row.Index == 0
                    ? "想提高 P90c 或高斯手槍的命中率就調這項。槍的傷害不變。"
                    : SkillHelp[row.Index];
                skillDescriptions[row.Index] = example;
                if (messages.TryGetValue(200 + row.Index, out text) && !String.IsNullOrWhiteSpace(text))
                    skillDescriptions[row.Index] += "\n" + text;
            }
            if (CanCalculateSkills)
                skillDifficulty = ReadAt(Traits[0].Offset + 12);
        }

        private bool HasTrait(int id) { return Traits.Any(t => t.Value == id); }
        private bool HasPerk(int id) { return id < Perks.Count && Perks[id].Value > 0; }
        private bool Tagged(int skill) { return TaggedSkills.Any(t => t.Value == skill); }

        private int EffectiveStat(int index)
        {
            long value = (long)Stats[index].Value + Bonuses[index].Value;
            if (HasTrait(15)) value++; // Gifted
            if (index == 0 && HasTrait(1)) value += 2;
            if (index == 5 && HasTrait(2)) value++;
            if (index == 1 && BodyConditions[0].Value) value -= 5;
            if (GameNumber == 1 && (index == 1 || index == 4) && HasTrait(13))
            {
                // Night Person compares signed HHMM - 600 against 1200 in this CE build.
                uint hour = unchecked((uint)ReadAt(0x6B)) / 36000 % 24;
                value += hour < 18 ? -1 : 1;
            }
            if (GameNumber == 2)
            {
                if (HasPerk(84 + index)) value++; // Gain SPECIAL
                if (index == 3 && Inventory.Any(item => item.Pid == 433 && item.IsEquipped &&
                    (ReadAt(item.Offset + ItemFlagsOffset) & 0x03000000) != 0))
                    value++; // Mirrored shades held in either hand
                if (index == 0 && HasPerk(79))
                {
                    long maxHp = (long)Stats[7].Value + Bonuses[7].Value;
                    int[] adjustments = { 2, 4, -2, -4, 2, 4, -2, -4 };
                    for (int i = 0; i < adjustments.Length; i++)
                        if (HasPerk(108 + i)) maxHp += adjustments[i];
                    if (PlayerDetails.First(p => p.Offset == playerStart + CurrentHitPoints).Value
                        < Math.Max(0, Math.Min(999, maxHp)) / 2) value++;
                }
            }
            return (int)Math.Max(1, Math.Min(10, value));
        }

        private int[] SkillBases()
        {
            int st = EffectiveStat(0), pe = EffectiveStat(1), en = EffectiveStat(2), ch = EffectiveStat(3);
            int intel = EffectiveStat(4), ag = EffectiveStat(5), lk = EffectiveStat(6);
            // The first game averages paired stats. The second uses their sum.
            if (GameNumber == 1)
                return new[] {
                    35 + ag, 10 + ag, 10 + ag, 65 + (ag + st) / 2, 55 + (ag + st) / 2, 40 + ag,
                    30 + (pe + intel) / 2, 15 + (pe + intel) / 2, 25 + ag, 20 + (pe + ag) / 2,
                    20 + ag, 20 + (pe + ag) / 2, 25 + 2 * intel, 20 + intel, 25 + 2 * ch,
                    20 + 2 * ch, 20 + 3 * lk, 5 + (en + intel) / 2
                };
            return Fallout2SkillBases(st, pe, en, ch, intel, ag, lk);
        }

        private static int[] Fallout2SkillBases(int st, int pe, int en, int ch, int intel, int ag, int lk)
        {
            return new[] {
                5 + 4 * ag, 2 * ag, 2 * ag, 30 + 2 * (ag + st), 20 + 2 * (ag + st), 4 * ag,
                2 * (pe + intel), 5 + pe + intel, 5 + 3 * ag, 10 + pe + ag, 3 * ag,
                10 + pe + ag, 4 * intel, 3 * intel, 5 * ch, 4 * ch, 5 * lk, 2 * (en + intel)
            };
        }

        private int PerkBonus(int perk, int amount) { return HasPerk(perk) ? amount : 0; }

        private int SkillModifier(int i)
        {
            bool second = GameNumber == 2;
            int value = Tagged(i) && !(second && HasPerk(51) && TaggedSkills[3].Value == i) ? 20 : 0;
            if (HasTrait(15)) value -= 10;
            if (!second && HasTrait(14)) value += 10;
            if (HasTrait(10))
            {
                if (i < 6) value -= 10;
                if (i == 6 || i == 7 || i == 14 || i == 15) value += 15;
            }
            if (i >= 6) value += skillDifficulty == 0 ? 20 : skillDifficulty == 2 ? -10 : 0;

            switch (i)
            {
                case 6: case 7:
                    value += PerkBonus(32, second ? 10 : 20); // Medic
                    if (second) value += PerkBonus(107, 5) + (i == 7 ? PerkBonus(97, 10) : 0);
                    break;
                case 8: case 9: case 10: case 11:
                    value += second ? PerkBonus(105, 10) : PerkBonus(33, 10);
                    if (second && (i == 9 || i == 10)) value += PerkBonus(33, 15);
                    if (second && i == 10) value += PerkBonus(91, 20);
                    break;
                case 12: case 13: value += PerkBonus(31, second ? 10 : 20); break;
                case 14: case 15:
                    if (i == 14 || !second) value += PerkBonus(34, 20);
                    if (second) value += PerkBonus(99, 10) + (i == 14 ? PerkBonus(116, 5) : PerkBonus(103, 20));
                    break;
                case 16: if (second) value += PerkBonus(83, 20); break;
                case 17: if (second) value += PerkBonus(47, 15) + PerkBonus(16, 25); break;
            }
            return value;
        }

        internal IList<SaveNumber> SkillPercentages()
        {
            var result = new List<SaveNumber>(SkillCount);
            int[] bases = CanCalculateSkills ? SkillBases() : null;
            foreach (var raw in Skills)
            {
                int i = raw.Index;
                int start = bases == null ? 0 : bases[i] + SkillModifier(i);
                long total = start + (long)raw.Value * (Tagged(i) ? 2 : 1);
                result.Add(new SaveNumber {
                    Index = i, Name = raw.Name + (i == 8 && HasPerk(38) ? "（未計幽靈加成）" : ""),
                    Minimum = Math.Max(0, start), Maximum = 200,
                    Value = raw.Value < 0 ? raw.Value : (int)Math.Min(GameNumber == 1 ? 200 : 300, total)
                });
            }
            return result;
        }

        internal string SkillDescription(int index, int tagSlot = -1)
        {
            if (index == -1) return "無　取消這一格的標記，保留已投入的點數。\n失去標記加成後，技能百分比可能降低。";
            if (index < 0 || index >= SkillCount) return "無法辨認原本的技能。保留此欄可避免更動原有標記。";
            bool ghost = index == 8 && HasPerk(38);
            string help = Skills[index].Name + (ghost && tagSlot < 0 ? "（未計幽靈加成）" : "") + "　" + skillDescriptions[index];
            if (!CanCalculateSkills)
                return help + "\n這份存檔的標記、特性或特長資料不完整，暫時無法換算百分比。";
            if (tagSlot >= 0)
            {
                if (Tagged(index) && TaggedSkills[tagSlot].Value != index)
                    help += "\n其他格已標記這項技能。要換到這格，請先取消原來的標記。";
                else
                {
                    help += GameNumber == 2 && tagSlot == 3 && HasPerk(51)
                        ? "\n有「專精技能」特長，第 4 格不另加 20 個百分點。"
                        : "\n標記會額外增加 20 個百分點。";
                    help += "\n用技能點數練出的部分也會加倍。例如原本練高 5%，標記後算 10%。";
                    if (GameNumber == 2)
                        help += "\n在遊戲裡，技能越高，每次提升可能要花費更多點數。";
                }
            }
            else
            {
                int start = SkillBases()[index] + SkillModifier(index);
                int low = Math.Max(start, 0);
                if (Tagged(index))
                {
                    if ((low - start) % 2 != 0) low++;
                    int high = GameNumber == 2 && low % 2 != 0 ? 199 : 200;
                    help += String.Format("\n已標記。從 {0}%、{1}% 起，每次差 2 個百分點，新值最高 {2}%。\n只輸入數字，省略 % 符號。",
                        low, low + 2, high);
                    if (GameNumber == 1 && low % 2 != 0)
                        help += "\n一代達到上限時，也能從 199% 調到 200%。";
                }
                else
                    help += String.Format("\n輸入 {0}～200 的整數。填 150 就是 150%，不會花掉技能點數。", low);
                if (GameNumber == 2 && start + (long)Skills[index].Value * (Tagged(index) ? 2 : 1) > 200)
                    help += "\n目前超過 200%，保留原值就能繼續使用。";
            }
            if (ghost) help += "\n光線昏暗時「幽靈」另加 20 個百分點，技能表顯示加成前的值。";
            return help;
        }

        internal void SetSkillPercentage(int index, int target)
        {
            if (!CanCalculateSkills)
                throw new InvalidOperationException("無法確認標記、特性或特長，無法設定技能百分比。");
            var row = SkillPercentages()[index];
            if (target == row.Value) return;
            if (target < row.Minimum || target > row.Maximum)
                throw new InvalidDataException(String.Format("{0}可指定 {1} 到 200%。", row.Name, row.Minimum));
            int start = SkillBases()[index] + SkillModifier(index);
            int delta = target - start;
            if (Tagged(index) && delta % 2 != 0)
            {
                if (GameNumber == 1 && target == 200) delta++; // CE clamps 201 to 200
                else
                {
                    string options = target == 200 ? "199%" : target == 0 ? "1%" :
                        String.Format("{0}% 或 {1}%", target - 1, target + 1);
                    throw new InvalidDataException("標記技能每次變動 2%，無法精確設定為 " + target +
                        "%。可改為 " + options + "，或按 Esc 保留原值。");
                }
            }
            SetSkill(index, Tagged(index) ? delta / 2 : delta);
        }
    }
}
