using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FalloutItemEditor;
using PartyMember = FalloutItemEditor.SaveDocument.PartyMember;

// Compile with src/*.cs and /main:PartyChecks. Arguments: isolated Fallout2_ZH_Hant root and slot ID.
internal static class PartyChecks
{
    private const int SulikId = 18097;
    private const int VicId = 18062;
    private const string MapName = "DENBUS1.SAV";
    private const string SulikProto = @"proto\critters\00000097.pro";
    private const string VicProto = @"proto\critters\00000062.pro";
    private const int P90c = 296;

    private static void Check(string name, bool passed)
    {
        if (!passed)
            throw new InvalidDataException("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }

    private static void Reject<T>(string name, Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            Check(name, true);
            return;
        }
        Check(name, false);
    }

    private static byte[] Decode(byte[] bytes)
    {
        if (bytes[0] != 0x1F || bytes[1] != 0x8B)
            return bytes;
        using (var input = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            input.CopyTo(output);
            return output.ToArray();
        }
    }

    private static byte[] WithWords(byte[] baseline, params int[] offsetsAndValues)
    {
        var expected = (byte[])baseline.Clone();
        for (int index = 0; index < offsetsAndValues.Length; index += 2)
            PrototypeFields.Write(expected, offsetsAndValues[index], offsetsAndValues[index + 1]);
        return expected;
    }

    private static byte[] MapDraft(SaveDocument doc, GameCatalog catalog, params string[] otherFiles)
    {
        var files = doc.PartyFiles(catalog);
        Check("party.save draft contains only requested files",
            files.Count == otherFiles.Length + 1 && files.ContainsKey(MapName) && otherFiles.All(files.ContainsKey));
        return Decode(files[MapName]);
    }

    private static bool SameBytesAt(byte[] expected, byte[] data, int offset)
    {
        return offset >= 0 && offset <= data.Length - expected.Length &&
            expected.SequenceEqual(data.Skip(offset).Take(expected.Length));
    }

    private static Dictionary<int, int> MapActors(byte[] map, GameCatalog catalog)
    {
        return PartyMap.Locate(map, MapName, catalog, new[] { SulikId, VicId }, new HashSet<int>());
    }

    private static void CheckStatsAndSkills(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party.Single(member => member.Id == SulikId);
        var vic = doc.Party.Single(member => member.Id == VicId);
        byte[] before = doc.ToBytes();
        byte[] originalProto = (byte[])sulik.Prototype.Clone();
        Check("party.stats baseline primary stats and HP",
            sulik.Stats.Take(7).Select(row => row.Value).SequenceEqual(new[] { 7, 7, 8, 8, 7, 7, 5 }) &&
            sulik.Stats[7].Value == 38 && sulik.Bonuses[7].Value == 47 && sulik.MaxHp == 85 &&
            vic.Stats[7].Value == 28 && vic.Bonuses[7].Value == 42 && vic.MaxHp == 70);
        Check("party.skills two different starting percentages", sulik.Skills[0].Value == 70 && vic.Skills[0].Value == 50);
        Reject<InvalidDataException>("party.stats primary range rejects 11", () => sulik.SetStat(0, 11));
        sulik.SetStat(0, 8);
        sulik.SetBonus(0, 1);
        sulik.SetStat(5, 8);
        Check("party.skills percentage follows the selected member's agility",
            sulik.Skills[0].Value == 74 && vic.Skills[0].Value == 50);
        Reject<InvalidDataException>("party.skills below the current base rejects 36", () => sulik.SetSkill(0, 36));
        Reject<InvalidDataException>("party.skills new percentage over 200 rejects", () => sulik.SetSkill(0, 201));
        sulik.SetSkill(0, 101);
        var files = doc.PartyFiles(catalog);
        byte[] expected = WithWords(originalProto, 0x30, 8, 0xBC, 1, 0x44, 8, 0x148, 64);
        Check("party.stats and skills only write selected prototype words",
            files.Count == 1 && files.ContainsKey(SulikProto) && Decode(files[SulikProto]).SequenceEqual(expected) &&
            before.SequenceEqual(doc.ToBytes()) && !vic.IsDirty);
        sulik.SetSkill(0, 74);
        sulik.SetStat(5, 7);
        sulik.SetStat(0, 7);
        sulik.SetBonus(0, 0);
        Check("party.stats and skills revert to the original draft",
            !doc.IsDirty && doc.PartyFiles(catalog).Count == 0 && before.SequenceEqual(doc.ToBytes()));
    }

    private static void CheckPerksAndGrowth(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party.Single(member => member.Id == SulikId);
        var vic = doc.Party.Single(member => member.Id == VicId);
        byte[] before = doc.ToBytes();
        byte[] originalProto = (byte[])vic.Prototype.Clone();
        int initialRank = vic.Perks[2].Value;
        int melee = vic.Bonuses[11].Value;
        // Vic is Party Member 13, with 119 rank words per participant including the player.
        int vicRank = doc.Perks[0].Offset + (13 * 119 + 2) * 4;
        Reject<InvalidDataException>("party.perks invalid negative rank", () => vic.SetPerk(2, -1));
        vic.SetPerk(2, initialRank + 1);
        var files = doc.PartyFiles(catalog);
        Check("party.perks rank and passive melee bonus affect only Vic",
            vic.Perks[2].Value == initialRank + 1 && vic.Bonuses[11].Value == melee + 2 &&
            !sulik.IsDirty && files.Count == 1 && files.ContainsKey(VicProto) &&
            Decode(files[VicProto]).SequenceEqual(WithWords(originalProto, 0xE8, melee + 2)) &&
            WithWords(before, vicRank, initialRank + 1).SequenceEqual(doc.ToBytes()));
        vic.SetPerk(2, initialRank);
        Check("party.perks undo restores both the prototype and the bank",
            !doc.IsDirty && doc.PartyFiles(catalog).Count == 0 && before.SequenceEqual(doc.ToBytes()));

        Check("party.growth both configured members start at zero",
            sulik.CanGrow && vic.CanGrow && sulik.Growth.Concat(vic.Growth).All(row => row.Value == 0));
        Reject<ArgumentOutOfRangeException>("party.growth stage beyond Sulik's six templates", () => sulik.SetGrowth(0, 7));
        Reject<ArgumentOutOfRangeException>("party.growth early flag accepts only 0 or 1", () => vic.SetGrowth(2, 2));
        sulik.SetGrowth(0, 1);
        sulik.SetGrowth(1, 2);
        sulik.SetGrowth(2, 1);
        Check("party.growth edit retains both prototypes and Vic's counters",
            doc.PartyFiles(catalog).Count == 0 && !vic.IsDirty &&
            WithWords(before, 0xFD25, 1, 0xFD29, 2, 0xFD2D, 1).SequenceEqual(doc.ToBytes()));
    }

    private static void CheckState(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party.Single(member => member.Id == SulikId);
        var vic = doc.Party.Single(member => member.Id == VicId);
        byte[] before = doc.ToBytes();
        byte[] selected = sulik.Body.ToBytes();
        byte[] other = vic.Body.ToBytes();
        Reject<InvalidDataException>("party.state current HP cannot exceed maximum", () => sulik.SetState(0, 86));
        Reject<ArgumentOutOfRangeException>("party.state poison cannot be negative", () => sulik.SetState(2, -1));
        sulik.SetState(0, 64);
        sulik.SetState(1, 20);
        sulik.SetState(2, 3);
        sulik.SetState(3, 1);
        sulik.SetState(4, 1);
        sulik.SetState(3, 0);
        byte[] edited = MapDraft(doc, catalog);
        var actors = MapActors(edited, catalog);
        int flags = PrototypeFields.Read(selected, 0x64);
        byte[] expected = WithWords(selected, 0x64, flags | 0x20, 0x74, 64, 0x78, 20, 0x7C, 3);
        Check("party.state clears only the selected injury and preserves Vic's full record",
            SameBytesAt(expected, edited, actors[SulikId]) && SameBytesAt(other, edited, actors[VicId]) &&
            before.SequenceEqual(doc.ToBytes()));
        sulik.SetStat(7, 1);
        Reject<InvalidDataException>("party.state rejects export when edited maximum HP is smaller than current",
            () => doc.PartyFiles(catalog));
    }

    private static void CheckCombat(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party.Single(member => member.Id == SulikId);
        var vic = doc.Party.Single(member => member.Id == VicId);
        byte[] before = doc.ToBytes();
        byte[] selected = sulik.Body.ToBytes();
        byte[] other = vic.Body.ToBytes();
        Check("party.ai original dispositions",
            sulik.Tactics[0].Value == 2 && vic.Tactics[0].Value == 3);
        Reject<InvalidOperationException>("party.ai prohibits Sulik's unsupported coward disposition",
            () => sulik.SetCombat(0, 1));
        sulik.SetCombat(0, 0);
        sulik.SetCombat(1, 0);
        sulik.SetCombat(2, 5);
        byte[] edited = MapDraft(doc, catalog);
        var actors = MapActors(edited, catalog);
        const int sulikPacket = 52007;
        Check("party.ai changes only Sulik's map packet and private tactic words",
            SameBytesAt(WithWords(selected, 0x68, 77), edited, actors[SulikId]) &&
            SameBytesAt(other, edited, actors[VicId]) &&
            WithWords(before, sulikPacket + 0x90, 0, sulikPacket + 0xA4, 5, sulikPacket + 0x0C, 0)
                .SequenceEqual(doc.ToBytes()));
        vic.SetCombat(0, 0);
        Check("party.ai Vic's shared settings have no editable choices",
            vic.Tactics.Skip(1).All(row => row.Options.Count <= 1));
        Reject<InvalidOperationException>("party.ai rejects writing Vic's shared packet", () => vic.SetCombat(4, 2));
        edited = MapDraft(doc, catalog);
        actors = MapActors(edited, catalog);
        Check("party.ai changing Vic's disposition leaves the shared packet untouched",
            SameBytesAt(WithWords(other, 0x68, 57), edited, actors[VicId]) &&
            WithWords(before, sulikPacket + 0x90, 0, sulikPacket + 0xA4, 5, sulikPacket + 0x0C, 0)
                .SequenceEqual(doc.ToBytes()));
    }

    private static void CheckBagAndGear(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party.Single(member => member.Id == SulikId);
        var vic = doc.Party.Single(member => member.Id == VicId);
        byte[] before = doc.ToBytes();
        byte[] selected = sulik.Body.ToBytes();
        byte[] other = vic.Body.ToBytes();
        var hammer = sulik.Equipment.Single(item => item.Pid == 6);
        Reject<InvalidOperationException>("party.bag equipped item cannot be removed", () => sulik.RemoveItem(hammer.Index));
        sulik.AddItem(40, 3);
        var stimpaks = sulik.Inventory.Single(item => item.Pid == 40);
        sulik.SetQuantity(stimpaks.Index, 5);
        byte[] edited = MapDraft(doc, catalog);
        var actors = MapActors(edited, catalog);
        int itemAt = actors[SulikId] + selected.Length;
        Check("party.bag added stack and new quantity are encoded only on Sulik",
            PrototypeFields.Read(edited, actors[SulikId] + 0x48) == 3 &&
            PrototypeFields.Read(edited, itemAt) == 5 &&
            PrototypeFields.Read(edited, itemAt + 0x30) == 40 &&
            SameBytesAt(other, edited, actors[VicId]) && before.SequenceEqual(doc.ToBytes()));
        sulik.RemoveItem(stimpaks.Index);
        Check("party.bag removing newly added stack restores the draft",
            !doc.IsDirty && doc.PartyFiles(catalog).Count == 0 && before.SequenceEqual(doc.ToBytes()));

        sulik.AddItem(P90c, 1);
        var gun = sulik.Inventory.Single(item => item.Pid == P90c);
        Reject<InvalidOperationException>("party.gear rejects over-capacity ammunition",
            () => sulik.SetAmmo(gun.Index, 25, 29));
        Reject<InvalidOperationException>("party.gear rejects ammunition of the wrong caliber",
            () => sulik.SetAmmo(gun.Index, 17, 31));
        sulik.SetAmmo(gun.Index, 17, 30);
        sulik.Equip(gun.Index, 1);
        edited = MapDraft(doc, catalog);
        actors = MapActors(edited, catalog);
        itemAt = actors[SulikId] + selected.Length;
        Check("party.gear replaces the hammer despite its ID matching a map script number",
            !hammer.IsEquipped && gun.IsEquipped &&
            (PrototypeFields.Read(edited, actors[SulikId] + hammer.Offset + 0x28) & 0x07000000) == 0 &&
            (PrototypeFields.Read(edited, itemAt + 0x28) & 0x07000000) == 0x02000000 &&
            (PrototypeFields.Read(edited, actors[SulikId] + 0x20) & 0xF000) == 0x6000 &&
            PrototypeFields.Read(edited, itemAt + 0x5C) == 17 &&
            PrototypeFields.Read(edited, itemAt + 0x60) == 30 &&
            SameBytesAt(other, edited, actors[VicId]) && before.SequenceEqual(doc.ToBytes()));

        vic.AddItem(P90c, 1);
        var vicGun = vic.Inventory.Single(item => item.Pid == P90c);
        Reject<InvalidOperationException>("party.gear Vic cannot equip the P90c with his current appearance",
            () => vic.Equip(vicGun.Index, 1));
        var armor = vic.Equipment.Single(item => item.Pid == 1);
        int armorClass = vic.Bonuses[9].Value;
        byte[] originalProto = (byte[])vic.Prototype.Clone();
        vic.Equip(armor.Index, 0);
        var files = doc.PartyFiles(catalog);
        var unchangedSulik = sulik.Body.ToBytes();
        edited = Decode(files[MapName]);
        actors = MapActors(edited, catalog);
        Check("party.gear removing Vic's leather armor adjusts armor class and preserves Sulik's weapon",
            files.Count == 2 && !armor.IsEquipped && !vicGun.IsEquipped && vic.Bonuses[9].Value == armorClass - 15 &&
            PrototypeFields.Read(Decode(files[VicProto]), 0xE0) == PrototypeFields.Read(originalProto, 0xE0) - 15 &&
            SameBytesAt(unchangedSulik, edited, actors[SulikId]) && before.SequenceEqual(doc.ToBytes()));
    }

    private static void CheckArmorBonuses(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        var sulik = doc.Party[0];
        sulik.AddItem(3, 1);
        sulik.Equip(2, 3);
        Check("party.gear power armor also updates melee damage and carry weight",
            sulik.Bonuses[0].Value == 3 && sulik.Bonuses[31].Value == 30 &&
            sulik.Stats[11].Value == 5 && sulik.Stats[12].Value == 275);
        sulik.Equip(0, 3);
        sulik.RemoveItem(2);
        Check("party.gear returning to the jacket restores the original stats and map", !doc.IsDirty);
        var vic = doc.Party[1];
        vic.SetPerk(62, 1);
        Check("party.perks power armor effect is personal and does not create armor",
            vic.Bonuses[0].Value == 3 && vic.Bonuses[31].Value == 30 &&
            vic.Stats[11].Value == 3 && vic.Stats[12].Value == 225 &&
            !vic.Inventory.Any(item => item.Pid == 3) && !sulik.IsDirty);
        vic.SetPerk(62, 0);
        Check("party.perks removing the effect restores the original draft", !doc.IsDirty);
        vic.SetBonus(31, 95);
        Reject<InvalidDataException>("party.perks prevents a partial update on invalid radiation bonus", () => vic.SetPerk(62, 1));
        Check("party.perks rejected update retained every previous value",
            vic.Perks[62].Value == 0 && vic.Bonuses[0].Value == 0 && vic.Bonuses[31].Value == 95 && vic.Stats[12].Value == 150);
    }

    private const BindingFlags ViewFlags = BindingFlags.NonPublic | BindingFlags.Instance;

    private static T Field<T>(SaveEditorView view, string name)
    {
        return (T)typeof(SaveEditorView).GetField(name, ViewFlags).GetValue(view);
    }

    private static void CheckPartyView(GameCatalog catalog, string slot)
    {
        var doc = SaveRepository.Open(catalog, slot);
        using (var view = new SaveEditorView())
        {
            Type type = typeof(SaveEditorView);
            type.GetField("catalog", ViewFlags).SetValue(view, catalog);
            type.GetMethod("DisplayDocument", ViewFlags).Invoke(view, new object[] { doc, slot });
            var grid = Field<DataGridView>(view, "partyGrid");
            var tabs = Field<TabControl>(view, "partyTabs");
            var picker = Field<ComboBox>(view, "partyPicker");
            Check("party.ui first open displays HP without a second tab switch",
                tabs.SelectedIndex == 0 && grid.RowCount == 8 && (int)grid[1, 0].Value == 85 &&
                Field<Label>(view, "partySummary").Text.Contains("85 / 85"));
            Check("party.ui HP input shows this member's limit", (string)grid[3, 0].Value == "1～85");
            var refresh = type.GetMethod("ShowPartySection", ViewFlags);
            int[] rows = { 8, 35, 35, 18, 119, 2, 3, 0 };
            for (int page = 0; page < rows.Length; page++)
            {
                tabs.SelectedIndex = page;
                // A TabControl without a native handle doesn't raise SelectedIndexChanged.
                refresh.Invoke(view, new object[] { 0 });
                Check("party.ui " + tabs.TabPages[page].Text + " rows and descriptions",
                    page == 7 ? Field<TableLayoutPanel>(view, "tacticPanel").Controls.OfType<ComboBox>().Count() == 7 :
                    grid.RowCount == rows[page] && grid.Rows.Cast<DataGridViewRow>().All(r =>
                        !String.IsNullOrWhiteSpace(r.Cells[1].ToolTipText)));
            }
            Check("party.ui inspecting all sections leaves the slot clean", !doc.IsDirty);
            tabs.SelectedIndex = 3;
            refresh.Invoke(view, new object[] { 0 });
            var update = type.GetMethod("UpdatePartyValue", ViewFlags);
            Check("party.ui rejects out of range input without dirtying the draft",
                !(bool)update.Invoke(view, new object[] { 0, "201" }) && !doc.IsDirty);
            Check("party.ui accepts a direct skill percentage",
                (bool)update.Invoke(view, new object[] { 0, "165" }) && doc.Party[0].Skills[0].Value == 165);
            picker.SelectedIndex = 1;
            Check("party.ui picker isolates the second member", (int)grid[1, 0].Value == 50);
            picker.SelectedIndex = 0;
            Check("party.ui picker retains the first member's draft and original",
                (int)grid[1, 0].Value == 165 && (string)grid[2, 0].Value == "70");
            var member = doc.Party[0];
            member.SetCombat(0, 0);
            member.SetCombat(1, 1);
            member.SetCombat(0, 2);
            var describe = type.GetMethod("DescribeParty", ViewFlags);
            var details = (Dictionary<string, string>)describe.Invoke(view, new object[] { member });
            Check("party.ai fixed attitude still discloses stored custom burst change",
                details.Any(p => p.Key.Contains("自訂") && p.Key.Contains("連發") && p.Value.Contains("偶爾")));
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: PartyChecks <isolated Fallout2_ZH_Hant directory> <slot ID>");
            return 2;
        }

        try
        {
            var catalog = GameCatalog.Load(args[0]);
            Check("party.roster fixture is Fallout 2", catalog.GameNumber == 2);
            var doc = SaveRepository.Open(catalog, args[1]);
            Check("party.roster fixture opens with both companions (" + doc.PartyNote + ")",
                doc.Party.Select(member => member.Id).SequenceEqual(new[] { SulikId, VicId }));
            Check("party.roster only lists recruited companions",
                doc.Party[0].Name == "史力克" && doc.Party[1].Name == "伊克" &&
                doc.PartySnapshot.Keys.Count(key => key.EndsWith(".pro", StringComparison.OrdinalIgnoreCase)) > 2);
            Check("party.roster opening a slot creates no draft",
                !doc.IsDirty && doc.PartyFiles(catalog).Count == 0);
            var original = doc.PartySnapshot;
            byte[] before = doc.ToBytes();
            CheckStatsAndSkills(catalog, args[1]);
            CheckPerksAndGrowth(catalog, args[1]);
            CheckState(catalog, args[1]);
            CheckCombat(catalog, args[1]);
            CheckBagAndGear(catalog, args[1]);
            CheckPartyView(catalog, args[1]);
            CheckArmorBonuses(catalog, args[1]);
            var growth = doc.Party[0];
            Reject<InvalidDataException>("party.growth disallows next index outside the six templates",
                () => growth.SetGrowth(0, 5));
            growth.SetGrowth(0, 6);
            Check("party.growth allows completed progression without changing stats",
                growth.Growth[0].Value == 6 && !growth.ProtoChanged);
            growth.SetGrowth(0, 0);
            var reloaded = SaveRepository.Open(catalog, args[1]);
            var after = reloaded.PartySnapshot;
            Check("party.save fixture files match before and after all drafts",
                after.Count == original.Count &&
                original.All(entry => after.ContainsKey(entry.Key) && after[entry.Key] == entry.Value) &&
                before.SequenceEqual(reloaded.ToBytes()));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
