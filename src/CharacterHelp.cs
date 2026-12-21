using System;
using System.Collections.Generic;

namespace FalloutItemEditor
{
    public sealed partial class SaveDocument
    {
        private Dictionary<int, string> perkMessages;
        private Dictionary<int, string> traitMessages;

        // In the same order as StatNames. The paired defenses use the same seven damage types.
        private static readonly string[] StatHelp = {
            "影響負重和近戰威力。力量低於槍枝需求時，射擊較難命中。",
            "看得越清楚，遠距離射擊越有利。也影響戰鬥中誰先行動。",
            "影響生命值、自然恢復和抵抗中毒、輻射的能力。",
            "影響別人對你的印象，也會影響口才和交易技能。",
            "影響對話選項、科學和維修。升級時能拿幾點技能點數也看基礎智力。",
            "影響每回合能做多少事，也影響槍法、潛行和開鎖等技能。",
            "影響打出暴擊的機會、賭博技能和部分隨機事件。",
            "決定血條上限。要補血，請到「雜項」調整「目前生命值」。",
            "每回合可用的行動點數。假設有 10 點，開一槍花 4 點，就還剩 6 點。",
            "越高，敵人越難命中你。想減少中彈後的傷害，請看傷害閾值和抗性。",
            "這是存檔保留的欄位。想讓拳腳打得更痛，請調整「近戰傷害」。",
            "提高拳腳和近戰武器能打出的最高傷害。想更常打中，還要看相應技能。",
            "能帶多少東西，單位是磅。撿東西時常常超重，可以提高這項。",
            "戰鬥排定行動順序時，數值越高越容易先動。每回合能做幾次動作則看行動點數。",
            "休息時自然恢復生命值的速度。提高後需要的休養時間通常更短。",
            "提高攻擊打出暴擊的機會。想讓暴擊造成更嚴重的傷勢，請看「更佳暴擊」。",
            "已經打出暴擊時，數值越高越容易造成重創。想更常暴擊，請調「暴擊機率」。"
        };

        private static readonly string[] DamageExamples = {
            "普通傷害（如一般子彈）", "雷射傷害（如雷射手槍）", "火焰傷害（如火焰噴射器）",
            "電漿傷害（如電漿步槍）", "電擊傷害（如電擊棒）", "電磁脈衝（EMP）傷害", "爆炸傷害（如手榴彈）"
        };

        internal string StatDescription(SaveNumber stat, bool bonus)
        {
            int i = stat.Index;
            string effect;
            if (i < StatHelp.Length)
            {
                effect = StatHelp[i];
                if (i == 0 && !bonus)
                    effect += "\n遊戲重算最大生命值時也會看基礎力量。";
                if (i < 7)
                    effect += "\n遊戲通常按 1～10 計算。修改後可到「技能」查看變化。";
                else if (i != 10 && !bonus)
                    effect += "\n遊戲內基本屬性改變時，這項基礎值可能會重算。";
            }
            else if (i <= 30)
            {
                string type = DamageExamples[(i - 17) % 7];
                effect = i <= 23
                    ? "受到" + type + "時，通常先扣固定點數。\n例如傷害 30 點、閾值 10 點，剩下 20 點再算抗性。"
                    : "受到" + type + "時，扣完閾值再按比例減傷。\n例如還剩 20 點傷害，抗性 50% 就只受 10 點。";
            }
            else if (i == 31 || i == 32)
            {
                string dose = i == 31 ? "輻射劑量" : "中毒劑量";
                effect = "減少之後累積的" + dose + "。\n想清掉已有的劑量，請到「雜項」把「" + dose + "」調成 0。";
            }
            else if (i == 33)
                effect = "遊戲還會算入已經過的年數。" + (GameNumber == 1 ? "一代顯示 16～35 歲。" : "二代顯示 16～101 歲。");
            else
                effect = "0 代表男性，1 代表女性。性別會影響角色外觀和部分對話。";

            if (i == 10) return stat.Name + (bonus ? "（加成）" : "（基礎值）") + "\n" + effect;
            string edit = bonus
                ? (i == 34 ? "加成也會改變性別。若想直接指定性別，這格填 0，再到「屬性」設定。"
                    : "填 2 表示在基礎值上加 2，填 -2 則減 2。填 0 可取消這筆加成。")
                : "遊戲還會計入「屬性加成」，實際數值可能不同。";
            return stat.Name + (bonus ? "（加成）" : "（基礎值）") + "\n" + effect + "\n" + edit;
        }

        private static readonly string[] EquipmentHelp = {
            "長距離射擊時，感知對命中率的幫助更大。",
            "使用帶有精準效果的武器時，攻擊較容易命中。",
            "武器能穿透護甲，減少對方靠傷害閾值擋下的傷害。",
            "擊中目標時，有機會把對方推得更遠。",
            "動力裝甲能提升力量和輻射抗性。",
            "戰鬥裝甲能提高輻射抗性。",
            "瞄準鏡適合遠距離射擊，貼近敵人時反而較難命中。",
            "帶有快速裝填效果的武器，換彈只需 1 點行動點數。",
            "夜視瞄具能讓射手在光線不足時看清目標。",
            "這是火焰武器的特殊效果。想調整火焰傷害，可查看「縱火狂」。",
            "進階護甲能提升力量和輻射抗性。",
            "進階護甲的強化型能提升力量和輻射抗性。"
        };

        internal string PerkDescription(SaveNumber row)
        {
            int id = row.Index;
            bool second = GameNumber == 2;
            bool special = (second ? Fo2PerkRanks : Fo1PerkRanks)[id] < 0;
            string text;
            // The second game's translation reuses 1209–1212 for two different sets of effects.
            if (second && id >= 108 && id <= 115)
            {
                int change = new[] { 2, 4, -2, -4 }[id % 4];
                text = (id < 112 ? "飲酒" : "自動醫療機") + "留下的效果。最大生命值" +
                    (change > 0 ? "增加" : "減少") + Math.Abs(change) + " 點。";
            }
            else if (second && id == 107)
                text = "受過醫療訓練後，急救和醫療各提高 5 個百分點。";
            else if (second && id == 116)
                text = "口才提高 5 個百分點，對話時更容易說服對方。";
            else if (second && id == 92)
                text = "在遊戲裡選取時可立刻升一級。只改這格不會升級，請到「雜項」查看等級。";
            else if (second && id == 36)
                text = "二代將這個位置保留，沒有可靠的效果說明。建議保留原值。";
            else if (id >= 58 && id <= (second ? 69 : 63))
                text = EquipmentHelp[id - 58];
            else if (second && id == 72)
                text = "特定護甲能讓穿戴者的魅力提高。";
            else if (second && id == 117)
                text = "這類武器在特定攻擊下能讓目標昏倒。";
            else if (id == 51)
                text = "要挑選額外的專精技能，請到「技能」頁設定第 4 格標記。";
            else if (id == 52)
                text = "遊戲取得這項特長時可以更換特性。要直接選特性，請到「雜項」。";
            else if ((id >= 53 && id <= 57) || (second && (id == 70 || id == 71)))
                text = "記錄角色的成癮狀態。只改這格不會一起清除已排定的戒斷反應。";
            else if (!perkMessages.TryGetValue((second ? 1101 : 201) + id, out text) ||
                String.IsNullOrWhiteSpace(text) || text == row.Name)
                text = special ? "這是裝備或特殊狀態的記錄。改數字不會讓背包多出武器或護甲。"
                    : "這一版找不到效果說明。若不確定用途，請保留原值。";
            bool equipment = (id >= 58 && id <= (second ? 69 : 63)) || (second && (id == 72 || id == 117));
            string notice = equipment ? "這是裝備效果。只改這格不會取得裝備，也不會改變裝備本身的能力。"
                : special ? "這項通常由遊戲處理，直接改等級可能無法重現完整效果。"
                : "只改等級，不會補發取得時的一次性獎勵。";
            return row.Name + "　可填 0～" + row.Maximum + " 級，0 代表未持有。\n" + text + "\n" + notice;
        }

        internal string TraitDescription(int id, string name)
        {
            if (id == -1) return "無　取消這格特性，優點和代價會一起移除。\n另一格的特性會保留。";
            string text;
            if (traitMessages == null || !traitMessages.TryGetValue(200 + id, out text) || String.IsNullOrWhiteSpace(text))
                return name + "\n找不到這項特性的說明。若不確定用途，請保留原值。";
            return name + "\n" + text;
        }

        internal static string PlayerDescription(SaveNumber row)
        {
            switch (row.Name)
            {
                case "經驗值": return "至今累積的經驗。修改器會保留原本的等級和可用技能點數。";
                case "等級": return "角色目前的等級，可填 1～" + row.Maximum + "。\n改等級不會自動補發升級獎勵，也不會調整經驗值。";
                case "可用技能點數": return "在遊戲裡還能分配的點數。想直接指定開鎖等技能的百分比，請到「技能」。";
                case "目前生命值": return "血條現在還剩多少。想補滿，請對照「屬性」的最大生命值與加成。\n填 0 可能導致角色死亡。";
                case "輻射劑量": return "身上已經累積的輻射，越高越危險。填 0 可清掉劑量。\n要減少以後吸收的輻射，請調「輻射抗性」。";
                case "中毒劑量": return "體內還剩多少毒素。填 0 可清掉劑量，已損失的生命值要另外補。";
                default: return "此欄記錄角色目前的數值。";
            }
        }

        internal static string ConditionDescription(SaveCondition condition)
        {
            string effect = condition.Index == 0 ? "眼部受傷會降低感知，讓遠距離射擊更困難。"
                : condition.Index <= 2 ? "手臂受傷會妨礙使用雙手武器。兩臂都受傷時，單手武器也會受影響。"
                : "腿部受傷會妨礙走動，戰鬥中移動可能要花更多行動點數。";
            return condition.Name + "\n" + effect + "\n勾選代表受傷。取消勾選可解除這處傷勢，生命值另計。";
        }
    }
}
