using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FalloutItemEditor
{
    public sealed class PrototypeField
    {
        public string Label { get; private set; }
        public int Offset { get; private set; }
        public int Minimum { get; private set; }
        public int Maximum { get; private set; }
        public Dictionary<int, string> Choices { get; private set; }

        public PrototypeField(string label, int offset, int minimum, int maximum, Dictionary<int, string> choices = null)
        {
            Label = label;
            Offset = offset;
            Minimum = minimum;
            Maximum = maximum;
            Choices = choices;
        }
    }

    public static class PrototypeFields
    {
        private static readonly Encoding StrictGbk = Encoding.GetEncoding(936,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private static readonly string[] DamageTypes = {
            "普通", "雷射", "火焰", "電漿", "電擊", "EMP", "爆炸"
        };
        private static readonly string[] Calibers = {
            "無", "火箭彈", "火焰燃料", "小型能量電池", "微型聚變電池",
            ".223", "5 毫米", ".40", "10 毫米", ".44", "14 毫米", "12 號霰彈", "9 毫米", "BB 彈"
        };

        private static readonly string[] Fallout2Calibers = {
            "無", "火箭彈", "火焰燃料", "小型能量電池", "微型聚變電池",
            ".223", "5 毫米", ".40", "10 毫米", ".44", "14 毫米", "12 號霰彈", "9 毫米", "BB 彈",
            ".45", "2 毫米 EC", "4.7 毫米無殼彈", "HN 針彈", "7.62 毫米"
        };

        public static IList<PrototypeField> GetFields(int kind)
        {
            return GetFields(kind, 1);
        }

        public static IList<PrototypeField> GetFields(int kind, int gameNumber)
        {
            if (gameNumber != 1 && gameNumber != 2)
                throw new ArgumentOutOfRangeException("gameNumber");

            bool fallout2 = gameNumber == 2;
            string[] calibers = fallout2 ? Fallout2Calibers : Calibers;
            var fields = new List<PrototypeField>();

            switch (kind)
            {
                case 3:
                    fields.Add(new PrototypeField("最低傷害", 0x3D, 0, 1000000));
                    fields.Add(new PrototypeField("最高傷害", 0x41, 0, 1000000));
                    fields.Add(new PrototypeField("傷害類型", 0x45, 0, 6, ChoiceList(DamageTypes)));
                    fields.Add(new PrototypeField("主要射程", 0x49, 0, 399));
                    fields.Add(new PrototypeField("次要射程", 0x4D, 0, 399));
                    fields.Add(new PrototypeField("最低力量", 0x55, 0, 10));
                    fields.Add(new PrototypeField("普通射擊 AP", 0x59, 0, 99));
                    fields.Add(new PrototypeField("次攻擊 AP", 0x5D, 0, 99));
                    fields.Add(new PrototypeField("武器特性", 0x65, -1, fallout2 ? 117 : 64, WeaponPerks(fallout2)));
                    fields.Add(new PrototypeField("每次連發彈數", 0x69, 0, 1000));
                    fields.Add(new PrototypeField("口徑", 0x6D, 0, calibers.Length - 1, ChoiceList(calibers)));
                    fields.Add(new PrototypeField("預設彈藥 PID（-1 為無）", 0x71, -1, 0xFFFFFF));
                    fields.Add(new PrototypeField("彈匣容量", 0x75, 0, 10000));
                    break;

                case 0:
                    fields.Add(new PrototypeField("護甲等級 AC", 57, 0, 100));
                    for (int index = 0; index < DamageTypes.Length; index++)
                    {
                        fields.Add(new PrototypeField(DamageTypes[index] + " 抗性 DR（％）", 61 + index * 4, 0, index == 5 ? 1000 : 100));
                        fields.Add(new PrototypeField(DamageTypes[index] + " 減傷門檻 DT", 89 + index * 4, 0, 1000));
                    }
                    fields.Add(new PrototypeField("護甲特性", 117, -1, fallout2 ? 72 : 63, ArmorPerks(fallout2)));
                    break;

                case 4:
                    fields.Add(new PrototypeField("口徑", 57, 0, calibers.Length - 1, ChoiceList(calibers)));
                    fields.Add(new PrototypeField("每包發數", 61, 1, 10000));
                    fields.Add(new PrototypeField("AC 修正（資料值）", 65, -100, 100));
                    fields.Add(new PrototypeField("DR 修正（資料值）", 69, -100, 100));
                    fields.Add(new PrototypeField("傷害倍率分子（資料值）", 73, 0, 100));
                    fields.Add(new PrototypeField("傷害倍率分母（資料值）", 77, 1, 100));
                    break;

                default:
                    throw new ArgumentOutOfRangeException("kind", "目前支援武器、防具和彈藥。");
            }

            fields.Add(new PrototypeField("重量", 0x2C, 0, 100000));
            fields.Add(new PrototypeField("基礎價值", 0x30, 0, 10000000));
            return fields;
        }

        private static Dictionary<int, string> WeaponPerks(bool fallout2)
        {
            var perks = new Dictionary<int, string> {
                { -1, "無" }, { 58, "長射程" }, { 59, "精準" },
                { 60, "穿甲（略過 DT）" }, { 61, "擊退（近戰／爆炸）" },
                { 64, fallout2 ? "瞄準鏡射程" : "原版預設" }
            };
            if (fallout2)
            {
                perks.Add(65, "快速換彈");
                perks.Add(66, "夜視瞄具");
                perks.Add(67, "火焰武器");
                perks.Add(117, "強化擊倒");
            }
            return perks;
        }

        private static Dictionary<int, string> ArmorPerks(bool fallout2)
        {
            var perks = new Dictionary<int, string> {
                { -1, "無" }, { 62, "動力護甲" }, { 63, "戰鬥護甲" }
            };
            if (fallout2)
            {
                perks.Add(68, "進階動力裝甲");
                perks.Add(69, "進階動力裝甲二代");
                perks.Add(72, "魅力加成");
            }
            return perks;
        }

        private static Dictionary<int, string> ChoiceList(string[] labels)
        {
            var result = new Dictionary<int, string>();
            for (int index = 0; index < labels.Length; index++)
                result.Add(index, labels[index]);
            return result;
        }

        public static int Read(byte[] data, int offset)
        {
            if (data == null || offset < 0 || offset > data.Length - 4)
                throw new InvalidDataException("物品欄位超出資料範圍。");
            return unchecked((data[offset] << 24) | (data[offset + 1] << 16)
                | (data[offset + 2] << 8) | data[offset + 3]);
        }

        public static void Write(byte[] data, int offset, int value)
        {
            if (data == null || offset < 0 || offset > data.Length - 4)
                throw new InvalidDataException("物品欄位超出資料範圍。");
            data[offset] = unchecked((byte)(value >> 24));
            data[offset + 1] = unchecked((byte)(value >> 16));
            data[offset + 2] = unchecked((byte)(value >> 8));
            data[offset + 3] = unchecked((byte)value);
        }

        private static int MinimumSize(int kind)
        {
            switch (kind)
            {
                case 0: return 129;
                case 3: return 122;
                case 4: return 81;
                default: throw new InvalidDataException("目前支援武器、防具和彈藥。");
            }
        }

        public static byte[] Clone(ItemTemplate template, int newPid)
        {
            if (template == null || template.Data == null || template.Data.Length < MinimumSize(template.Kind))
                throw new InvalidDataException("選取的物品模板不完整。");
            if (newPid < 1 || newPid > 0xFFFFFF)
                throw new InvalidDataException("物品編號超出 Fallout 的範圍。");

            byte[] data = (byte[])template.Data.Clone();
            Write(data, 0, newPid);
            Write(data, 4, newPid * 100);
            // A new item has its own identity. Its template's attached script can expect the original PID.
            Write(data, 0x1C, -1);
            return data;
        }

        public static void Validate(WorkshopItem item)
        {
            Validate(item, 1);
        }

        public static void Validate(WorkshopItem item, int gameNumber)
        {
            if (item == null || item.Data == null || item.Data.Length < MinimumSize(item.Kind)
                || item.Pid < 1 || item.Pid > 0xFFFFFF || Read(item.Data, 0) != item.Pid
                || Read(item.Data, 4) != item.Pid * 100 || Read(item.Data, 0x20) != item.Kind)
                throw new InvalidDataException("物品編號、名稱編號或格式與資料不一致。");

            Encoding encoding = gameNumber == 2 ? StrictUtf8 : StrictGbk;
            ValidateMessage(item.Name, "名稱", false, encoding);
            ValidateMessage(item.Description, "說明", true, encoding);
            foreach (var field in GetFields(item.Kind, gameNumber))
            {
                int value = Read(item.Data, field.Offset);
                if (value < field.Minimum || value > field.Maximum)
                    throw new InvalidDataException(field.Label + "的數值超出範圍。");
            }
            if (item.Kind == 3 && Read(item.Data, 0x3D) > Read(item.Data, 0x41))
                throw new InvalidDataException("最低傷害不能高於最高傷害。");
        }

        private static void ValidateMessage(string text, string label, bool allowEmpty, Encoding encoding)
        {
            text = text ?? String.Empty;
            if (!allowEmpty && String.IsNullOrWhiteSpace(text))
                throw new InvalidDataException("請輸入物品" + label + "。");
            foreach (char character in text)
                if (Char.IsControl(character))
                    throw new InvalidDataException("物品" + label + "須為單行文字。");
            try
            {
                byte[] bytes = encoding.GetBytes(text);
                if (bytes.Length > 1023)
                    throw new InvalidDataException("物品" + label + "超過遊戲的文字長度限制。");
                foreach (byte value in bytes)
                    if (value == 0x7B || value == 0x7D)
                        throw new InvalidDataException("物品" + label + "含遊戲保留的括號字元，請換一個字。");
            }
            catch (EncoderFallbackException)
            {
                throw new InvalidDataException("物品" + label + "含有遊戲文字編碼無法儲存的字。");
            }
        }

        public static string Hash(byte[] data)
        {
            using (SHA256 digest = SHA256.Create())
                return BitConverter.ToString(digest.ComputeHash(data)).Replace("-", "");
        }
    }
}