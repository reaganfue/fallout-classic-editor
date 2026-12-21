using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FalloutItemEditor
{
    internal static class PartyWeaponArt
    {
        private const string ArtDirectory = @"art\critters\";
        private const string ArtListPath = ArtDirectory + "critters.lst";
        private const int MaximumListBytes = 8 * 1024 * 1024;
        private const int AnimationCodeOffset = 0x39;
        private const int PrimaryAttackFlagsOffset = 0x1B;
        private static readonly char[] ArtNameEnd = { ' ', ',', ';', '\r', '\t', '\n' };

        internal static void Require(GameCatalog catalog, int fid, ItemTemplate weapon)
        {
            if (catalog == null || catalog.GameNumber != 2 || ((fid >> 24) & 0xF) != 1)
                throw new InvalidOperationException("無法辨識這位隊友的二代角色外觀。");
            if (weapon == null || weapon.Kind != 3 || weapon.Data == null || weapon.Data.Length < AnimationCodeOffset + 4)
                throw new InvalidOperationException("找不到完整的武器原型，無法確認裝備動作。");

            int weaponCode = PrototypeFields.Read(weapon.Data, AnimationCodeOffset);
            int attackMode = weapon.Data[PrimaryAttackFlagsOffset] & 0xF;
            if (weaponCode < 0 || weaponCode > 10 || attackMode < 1 || attackMode > 8 ||
                (weaponCode == 0 && (attackMode == 3 || attackMode == 4 || attackMode >= 6)))
                throw new InvalidOperationException("「" + weapon.Name + "」的主要攻擊或武器動作類型無法辨識。");

            try
            {
                using (var critterArchive = new Fallout2Archive(catalog.CritterPath, catalog.MessageRelativePath))
                {
                    string appearance = ReadAppearance(catalog, critterArchive, fid & 0xFFF);
                    var critterFiles = new HashSet<string>(critterArchive.EntryPaths, StringComparer.OrdinalIgnoreCase);
                    char grip = weaponCode == 0 ? 'a' : (char)('c' + weaponCode);
                    var required = new List<string> { AttackSuffix(attackMode, weaponCode, grip), grip + "a" };
                    if (weaponCode != 0)
                        required.Add(grip + "c"); // Draw weapon.
                    if (attackMode >= 6)
                    {
                        required.Add(grip + "h"); // Point.
                        required.Add(grip + "i"); // Unpoint.
                    }

                    RequireFrames(catalog, appearance, weapon.Name, critterFiles, required);
                }
            }
            catch (InvalidDataException error)
            {
                throw new InvalidOperationException("無法讀取隊友的武器動作資料。", error);
            }
            catch (IOException error)
            {
                throw new InvalidOperationException("無法讀取隊友的武器動作資料。", error);
            }
        }

        private static string ReadAppearance(GameCatalog catalog, Fallout2Archive critterArchive, int index)
        {
            byte[] list = catalog.ReadFallout2Resources(
                read => read(ArtListPath, MaximumListBytes),
                (relative, limit) =>
                {
                    byte[] bytes;
                    return critterArchive.TryRead(relative, limit, out bytes) ? bytes : null;
                });
            using (var reader = new StringReader(Encoding.ASCII.GetString(list)))
            {
                for (int line = 0; line < index; line++)
                {
                    if (reader.ReadLine() == null)
                        throw new InvalidOperationException("隊友的外觀編號不在二代角色動畫清單中。");
                }
                string name = reader.ReadLine();
                if (String.IsNullOrEmpty(name))
                    throw new InvalidOperationException("隊友的外觀編號不在二代角色動畫清單中。");
                int separator = name.IndexOfAny(ArtNameEnd);
                if (separator >= 0)
                    name = name.Substring(0, separator);
                if (name.Length > 12)
                    name = name.Substring(0, 12);
                if (name.Length == 0 || !IsArtName(name))
                    throw new InvalidOperationException("隊友的外觀檔名無法辨識。");
                return name;
            }
        }

        private static bool IsArtName(string name)
        {
            foreach (char value in name)
            {
                if (!Char.IsLetterOrDigit(value) && value != '_' && value != '-')
                    return false;
            }
            return true;
        }

        private static string AttackSuffix(int attackMode, int weaponCode, char grip)
        {
            // weaponGetAnimationForHitMode maps the primary attack nibble to one of these animations.
            switch (attackMode)
            {
                case 1: return "aq"; // Punch
                case 2: return "ar"; // Kick
                case 3: return grip + "g"; // Swing
                case 4: return grip + "f"; // Thrust
                case 5:
                    if (weaponCode == 1)
                        return "dm"; // Throw knife.
                    if (weaponCode == 4)
                        return "gm"; // Throw spear.
                    return "as"; // Throw other.
                case 6: return grip + "j"; // Single shot
                case 7: return grip + "k"; // Burst
                default: return grip + "l"; // Continuous
            }
        }

        private static void RequireFrames(GameCatalog catalog, string appearance, string weaponName,
            HashSet<string> critterFiles, IEnumerable<string> suffixes)
        {
            HashSet<string> masterFiles = null;
            foreach (string suffix in suffixes)
            {
                // The equip and attack animations use the rotation-zero .frm naming path.
                string name = appearance + suffix + ".frm";
                string relative = ArtDirectory + name;
                if (catalog.IsArchiveOverride(relative) || File.Exists(Path.Combine(catalog.DataRoot, relative)) ||
                    critterFiles.Contains(relative))
                    continue;

                if (masterFiles == null)
                {
                    using (var archive = new Fallout2Archive(catalog.MasterPath, catalog.MessageRelativePath))
                        masterFiles = new HashSet<string>(archive.EntryPaths, StringComparer.OrdinalIgnoreCase);
                }
                if (!masterFiles.Contains(relative) && !File.Exists(Path.Combine(catalog.GameRoot, relative)))
                    throw new InvalidOperationException("目前外觀「" + appearance + "」缺少「" + weaponName +
                        "」所需的動作（" + name + "）。");
            }
        }
    }
}
