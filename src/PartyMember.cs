using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FalloutItemEditor
{
    public sealed partial class SaveDocument
    {
        public sealed partial class PartyMember
        {
            private readonly SaveDocument owner;
            private readonly byte[] originalProto;
            internal readonly byte[] Prototype;
            internal readonly SaveDocument Body;
            internal readonly int MapOffset;
            internal readonly string FileName;
            internal readonly bool Compressed;
            internal readonly PartyCombat Combat;

            public string Name { get; private set; }
            public int Id { get; private set; }
            public IList<SaveNumber> Stats { get; private set; }
            public IList<SaveNumber> Bonuses { get; private set; }
            public IList<SaveNumber> Perks { get; private set; }
            public IList<SaveNumber> State { get; private set; }
            public IList<SaveNumber> Growth { get; private set; }
            public string GrowthNote { get; private set; }
            public bool CanGrow { get; private set; }
            public int MaxHp { get { return Math.Min(999, Math.Max(0, Stats[7].Value + Bonuses[7].Value)); } }
            internal bool ProtoChanged { get { return !Prototype.SequenceEqual(originalProto); } }
            public bool IsDirty
            {
                get { return Body.IsDirty || ProtoChanged || Combat.IsDirty ||
                    Perks.Any(r => owner.changes.ContainsKey(r.Offset)) || Growth.Any(r => owner.changes.ContainsKey(r.Offset)); }
            }

            public override string ToString() { return Name; }

            internal PartyMember(SaveDocument doc, int id, string name, int offset, string fileName,
                byte[] proto, bool compressed, int bank, Dictionary<string,string> section, int growth, int aiStart)
            {
                owner = doc;
                Name = name;
                Id = id;
                MapOffset = offset;
                FileName = fileName;
                Compressed = compressed;
                originalProto = proto;
                Prototype = (byte[])proto.Clone();
                Body = new SaveDocument(doc, offset);
                Stats = ReadStats(0x30, false);
                Bonuses = ReadStats(0xBC, true);
                var state = new List<SaveNumber>();
                int[] fields = { CurrentHitPoints, Radiation, Poison };
                string[] labels = { "目前生命值", "輻射劑量", "中毒劑量" };
                for (int i = 0; i < fields.Length; i++)
                    state.Add(new SaveNumber { Name = labels[i], Index = i, Offset = fields[i],
                        Value = Body.ReadAt(fields[i]), Minimum = i == 0 ? 1 : 0, Maximum = i == 0 ? MaxHp : 2000 });
                foreach (SaveCondition injury in doc.BodyConditions)
                    state.Add(new SaveNumber { Name = injury.Name, Index = injury.Index + 3, Offset = CombatResults,
                        Value = (Body.ReadAt(CombatResults) & injury.Mask) != 0 ? 1 : 0, Maximum = 1 });
                State = state.AsReadOnly();
                Perks = doc.BuildPerkRows(doc.Perks[0].Offset + bank * Fo2PerkRanks.Length * 4, Fo2PerkRanks);
                int every, minimum;
                string levels;
                int stages = 0;
                if (ReadCharacterIniNumber(section, "level_up_every", out every) && every > 0 &&
                    ReadCharacterIniNumber(section, "level_minimum", out minimum) && minimum >= 0 &&
                    section.TryGetValue("level_pids", out levels))
                {
                    foreach (string value in levels.Split(','))
                    {
                        int pid;
                        if (!Int32.TryParse(value.Trim(), out pid) || (pid >> 24) != 1) { stages = 0; break; }
                        if (++stages == 6) break;
                    }
                    if (stages > 0)
                        GrowthNote = "主角達 " + minimum + " 級後才檢查成長。自然升階會重設能力。填 " + stages +
                            " 停止升階，" + (stages - 1) + " 可能讓遊戲下次升階時找不到資料。";
                }
                CanGrow = stages > 0;
                if (!CanGrow) GrowthNote = "這名隊友沒有自然升階設定。仍可直接修改屬性和技能。";
                Growth = new[] {
                    new SaveNumber { Index = 0, Offset = growth, Name = "已完成的成長階段", Maximum = stages, Value = doc.ReadAt(growth) },
                    new SaveNumber { Index = 1, Offset = growth+4, Name = "累計升級檢查次數", Maximum = Int32.MaxValue - 100, Value = doc.ReadAt(growth+4) },
                    new SaveNumber { Index = 2, Offset = growth+8, Name = "本輪已提前成長", Maximum = 1, Value = doc.ReadAt(growth+8) }
                };
                Combat = new PartyCombat(doc.catalog, PrototypeFields.Read(proto, 0), Body.ReadAt(0x68), doc.original,
                    aiStart, doc.PlayerPcStatsOffset, section, PrototypeFields.Read(proto, 0x24));
                Combat.MaximumHitPoints = MaxHp;
                RefreshGear();
            }

            private IList<SaveNumber> ReadStats(int at, bool bonus)
            {
                var result = new List<SaveNumber>();
                for (int i = 0; i < StatCount; i++)
                {
                    int pos = at + 4 * i;
                    int value = PrototypeFields.Read(Prototype, pos);
                    if (value < -1000000 || value > 1000000) throw new InvalidDataException("隊友屬性資料異常。");
                    int max = i < 7 ? 10 : i == 34 ? 1 : i == 33 ? 101 : i == 8 ? 99 :
                        i == 13 ? 60 : i == 14 ? 30 : i == 11 ? 500 : i == 29 ? 1000 :
                        i >= 15 ? 100 : 999;
                    int min = bonus ? -max : i == 33 ? 16 : i < 9 ? 1 : i == 16 ? -60 : 0;
                    result.Add(new SaveNumber { Name = StatNames[i], Offset = pos, Index = i,
                        Value = value, Minimum = min, Maximum = max });
                }
                return result.AsReadOnly();
            }

            private int Effective(int i)
            {
                int value = Stats[i].Value + Bonuses[i].Value;
                if (i == 1 && State[3].Value != 0) value -= 5;
                return Math.Max(1, Math.Min(10, value));
            }

            public IList<SaveNumber> Skills
            {
                get
                {
                    // CE applies tags, traits, difficulty and perk skill bonuses only to the player.
                    int[] minimum = Fallout2SkillBases(Effective(0), Effective(1), Effective(2), Effective(3),
                        Effective(4), Effective(5), Effective(6));
                    return owner.Skills.Select((skill, i) => {
                        int offset = 0x148 + i * 4;
                        int raw = PrototypeFields.Read(Prototype, offset);
                        return new SaveNumber { Index = i, Name = skill.Name, Offset = offset,
                            Value = raw < 0 ? raw : (int)Math.Min(300L, minimum[i] + (long)raw),
                            Minimum = minimum[i], Maximum = 200 };
                    }).ToList().AsReadOnly();
                }
            }

            private static void CheckValue(SaveNumber row, int value)
            {
                if (value < row.Minimum || value > row.Maximum)
                    throw new InvalidDataException(row.Name + "請填 " + row.Minimum + "～" + row.Maximum + " 的整數。");
            }

            private void WriteStat(SaveNumber row, int value)
            {
                if (row.Value == value) return;
                if (value != PrototypeFields.Read(originalProto, row.Offset)) CheckValue(row, value);
                PrototypeFields.Write(Prototype, row.Offset, value);
                row.Value = value;
                if (row.Index == 7) State[0].Maximum = Combat.MaximumHitPoints = MaxHp;
            }

            public void SetStat(int index, int value) { WriteStat(Stats[index], value); }
            public void SetBonus(int index, int value) { WriteStat(Bonuses[index], value); }

            public void SetSkill(int index, int value)
            {
                SaveNumber row = Skills[index];
                if (row.Value == value) return;
                CheckValue(row, value);
                PrototypeFields.Write(Prototype, row.Offset, value - row.Minimum);
            }

            public void SetState(int index, int value)
            {
                SaveNumber row = State[index];
                if (value == row.Value) return;
                if (index == 0 && value > MaxHp && value != Body.ReadAt(CurrentHitPoints))
                    throw new InvalidDataException("目前生命不能超過 " + MaxHp + "。請先提高最大生命值或加成。");
                if (index < 3) Body.SetNumber(row, value);
                else
                {
                    CheckValue(row, value);
                    int bits;
                    if (!Body.changes.TryGetValue(CombatResults, out bits)) bits = Body.ReadAt(CombatResults);
                    int mask = owner.BodyConditions[index - 3].Mask;
                    Body.SetChange(CombatResults, value == 1 ? bits | mask : bits & ~mask);
                    row.Value = value;
                }
            }

            public void SetPerk(int index, int value)
            {
                SaveNumber row = Perks[index];
                if (value == row.Value) return;
                CheckValue(row, value);
                var delta = new int[StatCount];
                PerkBonuses(index, checked(value - row.Value), delta);
                ApplyBonuses(delta);
                owner.SetNumber(row, value);
            }

            // Stored modifiers from CE gPerkDescriptions, also used when armor changes.
            private static void PerkBonuses(int index, int count, int[] delta)
            {
                checked
                {
                    switch (index)
                    {
                        case 2: delta[11] += 2 * count; break;
                        case 6: delta[13] += 2 * count; break;
                        case 7: delta[14] += 2 * count; break;
                        case 8: delta[15] += 5 * count; break;
                        case 11: delta[31] += 15 * count; break;
                        case 12: delta[24] += 10 * count; break;
                        case 13: case 100: delta[12] += 50 * count; break;
                        case 21: delta[16] += 20 * count; break;
                        case 26: delta[8] += count; break;
                        case 29: delta[9] += 5 * count; break;
                        case 30: delta[32] += 25 * count; break;
                        case 54: delta[0] -= 2 * count; delta[2] -= 2 * count; delta[5] -= 3 * count; break;
                        case 55: delta[4] -= 3 * count; delta[5] -= 2 * count; break;
                        case 56: delta[4] -= 2 * count; break;
                        case 57: delta[31] -= 20 * count; break;
                        case 62: delta[0] += 3 * count; delta[31] += 30 * count; break;
                        case 63: delta[31] += 20 * count; break;
                        case 68: delta[0] += 4 * count; delta[31] += 60 * count; break;
                        case 69: delta[0] += 4 * count; delta[31] += 75 * count; break;
                        case 70: delta[0] -= count; delta[1] -= count; delta[8] -= count; break;
                        case 71: delta[1] -= 2 * count; delta[4] -= count; delta[6] -= count; break;
                        case 72: delta[3] += 2 * count; break;
                        case 75: case 77: delta[3] -= count; break;
                    }
                }
            }

            private void ApplyBonuses(int[] delta)
            {
                // Validate the entire effect before touching any field.
                foreach (var row in Bonuses.Where(x => delta[x.Index] != 0))
                {
                    int value = checked(row.Value + delta[row.Index]);
                    if (value != PrototypeFields.Read(originalProto, row.Offset)) CheckValue(row, value);
                }
                foreach (var row in Bonuses.Where(x => delta[x.Index] != 0)) SetBonus(row.Index, row.Value + delta[row.Index]);
                // Only recompute the dependent base values. HP depends on base STR/END, not bonuses.
                if (delta[0] != 0)
                {
                    SetStat(11, Math.Max(1, Effective(0) - 5));
                    SetStat(12, 25 * Effective(0) + 25);
                }
                if (delta[1] != 0) SetStat(13, 2 * Effective(1));
                if (delta[2] != 0)
                {
                    SetStat(14, Math.Max(1, Effective(2) / 3));
                    SetStat(31, 2 * Effective(2));
                    SetStat(32, 5 * Effective(2));
                }
                if (delta[5] != 0)
                {
                    SetStat(8, Effective(5) / 2 + 5);
                    SetStat(9, Effective(5));
                }
                if (delta[6] != 0) SetStat(15, Effective(6));
            }

            public void SetGrowth(int index, int value)
            {
                if (!CanGrow) throw new InvalidOperationException(GrowthNote);
                // partyMemberIncLevels increments the stage before indexing level_pids.
                // Keep existing saves intact but never create a new out-of-list lookup.
                int end = Growth[0].Maximum;
                if (index == 0 && value == end - 1 && value != owner.ReadAt(Growth[0].Offset))
                    throw new InvalidDataException("這個階段在下次升階時會超出遊戲的成長表。請依可填範圍調整，或填 " +
                        end + " 停止自然升階。按 Esc 可保留原值。");
                owner.SetNumber(Growth[index], value);
            }

            public IList<SaveSelection> Tactics { get { return Combat.Options; } }
            public void SetCombat(int index, int value)
            {
                Combat.Set(index, value);
                Body.SetChange(0x68, Combat.Packet);
                Combat.Apply(owner.SetChange);
            }

            internal void Validate(GameCatalog current)
            {
                if ((Body.changes.ContainsKey(CurrentHitPoints) || Stats[7].Value != PrototypeFields.Read(originalProto, 0x4C)
                    || Bonuses[7].Value != PrototypeFields.Read(originalProto, 0xD8)) &&
                    (MaxHp < 1 || State[0].Value > MaxHp))
                    throw new InvalidDataException(Name + "的最大生命值須至少為 1，且不能小於目前生命值。");
                if (current.IsArchiveOverride(FileName)) throw new IOException("有新補丁會覆蓋隊友資料。請重新整理。");
                Combat.MaximumHitPoints = MaxHp;
                Combat.Apply(owner.SetChange);
                Body.VerifyAddedPrototypes(current);
                ValidateGear(current);
            }
        }
    }
}
