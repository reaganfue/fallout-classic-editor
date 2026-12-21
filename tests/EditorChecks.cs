using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FalloutItemEditor;

// Compile together with src/*.cs, /main:EditorChecks. Arguments: CE folder and a save sample.
// Only a temporary copy is edited. Keep the original save and game installation read-only.
internal static class EditorChecks
{
    private static int failures;
    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) failures++;
    }

    private static T Field<T>(object owner, string name)
    {
        return (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    }

    private static object Invoke(object owner, string method, params object[] args)
    {
        return owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, args);
    }

    private static bool Set(SaveEditorView view, DataGridView grid, int index, int value)
    {
        return (bool)Invoke(view, "TryUpdateNumber", grid, index, 1, value.ToString());
    }

    private static bool HasRowHelp(DataGridView grid, int count)
    {
        return grid.Rows.Count == count && grid.Rows.Cast<DataGridViewRow>().All(row => {
            string help = row.Cells[0].ToolTipText;
            return help.Contains(row.Cells[0].Value.ToString()) && help.Contains("\n") &&
                row.Cells.Cast<DataGridViewCell>().All(cell => cell.ToolTipText == help);
        });
    }

    private static void CheckCharacterHelp(SaveEditorView view, SaveDocument doc, bool second)
    {
        var stats = Field<DataGridView>(view, "numbers");
        var bonuses = Field<DataGridView>(view, "bonuses");
        var skills = Field<DataGridView>(view, "skills");
        var perks = Field<DataGridView>(view, "perks");
        var misc = Field<DataGridView>(view, "misc");
        var before = doc.ToBytes();
        Check("skill.tip 18 practical explanations on both columns", HasRowHelp(skills, 18) &&
            skills.Rows[0].Cells[1].ToolTipText.Contains("命中") &&
            skills.Rows[6].Cells[1].ToolTipText.Contains("醫療") &&
            skills.Rows.Cast<DataGridViewRow>().All(r => r.Cells[1].ToolTipText.Contains("輸入")));
        string tagged = skills.Rows[0].Cells[0].ToolTipText;
        Check("skill.tip valid targets match game rounding", tagged.Contains("65%") &&
            tagged.Contains("67%") && tagged.Contains(second ? "199%" : "200%"));
        var tags = Field<TableLayoutPanel>(view, "taggedSkills");
        Check("skill.tip tag and clear explained", tags.Controls.OfType<ComboBox>().Count() == 4 &&
            tags.Controls.OfType<ComboBox>().All(c => c.AccessibleDescription.Contains("標記")) &&
            tags.Controls.OfType<ComboBox>().Last().AccessibleDescription.Contains("取消") &&
            tags.Controls.OfType<Label>().All(l => !String.IsNullOrEmpty(l.AccessibleDescription)));
        var first = tags.Controls.OfType<ComboBox>().First();
        Check("skill.tip tag bonus and cost", first.AccessibleDescription.Contains("20 個百分點") &&
            (!second || first.AccessibleDescription.Contains("花費")));
        Check("character.tip all base stats and bonuses", HasRowHelp(stats, 35) && HasRowHelp(bonuses, 35) &&
            Enumerable.Range(0, 35).All(i => stats.Rows[i].Cells[0].ToolTipText != bonuses.Rows[i].Cells[0].ToolTipText &&
                bonuses.Rows[i].Cells[1].ToolTipText.Contains("加成")));
        Check("character.tip distinguish defense and HP", stats.Rows[9].Cells[0].ToolTipText.Contains("命中") &&
            stats.Rows[17].Cells[1].ToolTipText.Contains("先扣") && stats.Rows[24].Cells[1].ToolTipText.Contains("50%") &&
            stats.Rows[7].Cells[0].ToolTipText.Contains("目前生命值") && stats.Rows[34].Cells[1].ToolTipText.Contains("0"));
        Check("character.tip strength and bonus HP distinction",
            stats.Rows[0].Cells[0].ToolTipText.Contains("生命值") &&
            !bonuses.Rows[0].Cells[1].ToolTipText.Contains("最大生命值"));
        Check("character.tip equipment and training details",
            perks.Rows[59].Cells[1].ToolTipText.Contains("命中") &&
            (!second || (perks.Rows[107].Cells[0].ToolTipText.Contains("急救") &&
                perks.Rows[107].Cells[0].ToolTipText.Contains("5 個百分點") &&
                perks.Rows[116].Cells[0].ToolTipText.Contains("口才"))));
        Check("character.tip perks and special effects", HasRowHelp(perks, second ? 119 : 64) &&
            perks.Rows[0].Cells[0].ToolTipText.Contains("生命值") &&
            perks.Rows[51].Cells[1].ToolTipText.Contains("標記") &&
            (!second || (perks.Rows[108].Cells[0].ToolTipText.Contains("飲酒") &&
                !perks.Rows[108].Cells[0].ToolTipText.Contains("自動醫療機") &&
                perks.Rows[112].Cells[0].ToolTipText.Contains("自動醫療機"))));
        Check("character.tip misc rows including locked floor", HasRowHelp(misc,
            doc.PlayerDetails.Count + doc.Location.Count + doc.KillCounts.Count) &&
            misc.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[0].Value.ToString() == "目前生命值" &&
                r.Cells[0].ToolTipText.Contains("最大生命值")) &&
            misc.Rows.Cast<DataGridViewRow>().All(r => !r.Cells[1].ReadOnly || r.Cells[1].ToolTipText.Contains("階層")));
        var traits = Field<TableLayoutPanel>(view, "traits");
        var body = Field<TableLayoutPanel>(view, "bodyConditions");
        var trait = traits.Controls.OfType<ComboBox>().First();
        Check("character.tip traits and injuries", traits.Controls.Count == 4 &&
            traits.Controls.Cast<Control>().All(c => !String.IsNullOrEmpty(c.AccessibleDescription)) &&
            body.Controls.Count == 5 && body.Controls.Cast<Control>().All(c =>
                !String.IsNullOrEmpty(c.AccessibleDescription) && c.AccessibleDescription.Contains("勾選")));
        int previous = trait.SelectedIndex;
        trait.SelectedIndex = 14; // first choice is none
        Check("character.tip trait 13 differs by game", trait.AccessibleDescription != null &&
            trait.AccessibleDescription.Contains(second ? "異性" : "智力"));
        trait.SelectedIndex = previous;
        var pages = Field<TabControl>(view, "details");
        view.CreateControl();
        foreach (DataGridView grid in new[] { stats, skills, bonuses, perks, misc })
        {
            pages.SelectedTab = pages.TabPages.Cast<TabPage>().First(page => page.Contains(grid));
            grid.CurrentCell = grid.Rows[1].Cells[1];
            grid.BeginEdit(false);
            Check("character.tip editing " + grid.AccessibleName, grid.EditingControl != null &&
                !String.IsNullOrEmpty(grid.EditingControl.AccessibleDescription) &&
                grid.EditingControl.AccessibleDescription == grid.CurrentCell.ToolTipText);
            grid.CancelEdit();
            grid.CurrentCell = grid.Rows[2].Cells[1];
            grid.BeginEdit(false);
            Check("character.tip reused editor " + grid.AccessibleName, grid.EditingControl != null &&
                grid.EditingControl.AccessibleDescription == grid.CurrentCell.ToolTipText);
            grid.CancelEdit();
            grid.CurrentCell = grid.Rows[0].Cells[0];
        }
        Check("character.tip no draft changes", !doc.IsDirty && doc.ToBytes().SequenceEqual(before));
    }

    private static void CheckFirearm(SaveEditorView view, GameCatalog catalog, SaveDocument doc, string path)
    {
        // Both old and new versions must preserve the gun and leave the fix to the player.
        var gun = doc.Inventory.FirstOrDefault(x => x.Pid == 533);
        if (gun == null || doc.Inventory.Any(x => x.Kind == 0))
            throw new InvalidDataException("Use the unarmored P90c sample, PID 533.");
        var helper = view.GetType().GetField("addGunArmor", BindingFlags.NonPublic | BindingFlags.Instance);
        var button = helper == null ? null : (Button)helper.GetValue(view);
        Check("gun.use tribal character offered armor without changing inventory", button != null &&
            button.Enabled && button.Text.Contains("皮甲") && !doc.IsDirty);
        if (button == null) return;
        view.Width = 980;
        view.Height = 460;
        Field<TabControl>(view, "details").SelectedIndex = 1;
        view.CreateControl();
        view.PerformLayout();
        Control pane = button.Parent;
        Check("gun.use no horizontal overflow", Field<Button>(view, "add").Parent.Right <= pane.ClientSize.Width &&
            button.Right <= pane.ClientSize.Width && Field<Label>(view, "gunNote").Right <= pane.ClientSize.Width);
        var before = doc.ToBytes();
        Invoke(view, "AddGunArmor");
        Invoke(view, "AddGunArmor");
        var edited = doc.ToBytes();
        Check("gun.use one armor, unchanged weapons and tail", doc.Inventory.Count(x => x.Pid == 1) == 1 &&
            doc.Inventory.Last().Quantity == 1 && !button.Enabled && edited.Length == before.Length + 0x5C &&
            before.Skip(gun.Offset).Take(100).SequenceEqual(edited.Skip(gun.Offset).Take(100)) &&
            before.Skip(doc.Skills[0].Offset).SequenceEqual(edited.Skip(doc.Skills[0].Offset + 0x5C)));
        File.WriteAllBytes(path, edited);
        var read = SaveDocument.Load(path, catalog);
        Invoke(view, "DisplayDocument", read, "SLOT01");
        Check("gun.use reloaded without duplicate", !button.Enabled && !read.IsDirty && read.Inventory.Last().Pid == 1);
        doc.RemoveInventory(doc.Inventory.Count - 1);
        Check("gun.use undo", !doc.IsDirty && before.SequenceEqual(doc.ToBytes()));

        var protectedLook = (byte[])before.Clone();
        int player = Field<int>(doc, "playerStart");
        PrototypeFields.Write(protectedLook, player + 0x20, 0x0100000C);
        File.WriteAllBytes(path, protectedLook);
        Invoke(view, "DisplayDocument", SaveDocument.Load(path, catalog), "SLOT01");
        Check("gun.use no fix for leather appearance", !button.Enabled);
        doc.RemoveInventory(gun.Index);
        Invoke(view, "DisplayDocument", doc, "SLOT01");
        Field<ComboBox>(view, "availableItems").SelectedItem = catalog.FindItemPrototype(7);
        Check("gun.use spear alone", !button.Enabled);
        Field<ComboBox>(view, "availableItems").SelectedItem = catalog.FindItemPrototype(351);
        Check("gun.use FN FAL selected", button.Enabled);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var catalog = GameCatalog.Load(args[0]);
        bool second = catalog.GameNumber == 2;
        var source = SaveDocument.Load(args[1], catalog);
        string path = Path.GetTempFileName();
        try
        {
            // Normalize the sample to an uninjured character on normal difficulty.
            for (int i = 0; i < 7; i++) { source.SetStat(i, 10); source.SetBonus(i, 0); }
            for (int i = 0; i < 18; i++) source.SetSkill(i, 0);
            foreach (var p in source.Perks) source.SetPerk(p.Index, 0);
            foreach (var t in source.Traits) source.SetTrait(t.Index, -1);
            foreach (var t in source.TaggedSkills) source.SetTaggedSkill(t.Index, -1);
            source.SetTaggedSkill(0, 0);
            source.SetBodyCondition(0, false);
            byte[] baseline = source.ToBytes();
            File.WriteAllBytes(path, baseline);
            var doc = SaveDocument.Load(path, catalog);
            using (var view = new SaveEditorView())
            {
                FieldInfo field = typeof(SaveEditorView).GetField("catalog", BindingFlags.NonPublic | BindingFlags.Instance);
                field.SetValue(view, catalog);
                Invoke(view, "DisplayDocument", doc, "SLOT01");
                var grid = Field<DataGridView>(view, "skills");
                var bag = Field<DataGridView>(view, "inventory");
                int[] expected = second
                    ? new[] {65,20,20,70,60,40,40,25,35,30,30,30,40,30,50,40,50,40}
                    : new[] {65,20,20,75,65,50,40,25,35,30,30,30,45,30,45,40,50,15};
                Check("skill.set initial 18 percentages", grid.Rows.Count == 18 &&
                    grid.Rows.Cast<DataGridViewRow>().Select(r => Convert.ToInt32(r.Cells[1].Value)).SequenceEqual(expected));
                var messages = GameCatalog.ReadMessageEntries(catalog.ReadEffectiveResource(
                    Path.Combine(Path.GetDirectoryName(catalog.MessageRelativePath), "skill.msg")), catalog.MessageEncoding);
                Check("skill.tip names and descriptions", Enumerable.Range(0, 18).All(i =>
                    (string)grid.Rows[i].Cells[0].Value == messages[100 + i] &&
                    grid.Rows[i].Cells[0].ToolTipText.Contains(messages[200 + i])));
                CheckCharacterHelp(view, doc, second);
                int weapon = catalog.Items.First(x => x.Kind == 3 && doc.CanAddInventory(x.Pid)
                    && !String.IsNullOrWhiteSpace(x.Description)).Pid;
                doc.AddInventory(weapon, 1);
                Invoke(view, "RefreshInventory");
                Check("item.tip weapon", bag.Rows[bag.Rows.Count - 1].Cells[1].ToolTipText.Contains(
                    catalog.FindItemPrototype(weapon).Description));
                var picker = Field<ComboBox>(view, "availableItems");
                picker.SelectedItem = catalog.FindItemPrototype(weapon);
                Check("item.tip selected candidate", !String.IsNullOrWhiteSpace(picker.AccessibleDescription)
                    && picker.AccessibleDescription.Contains(catalog.FindItemPrototype(weapon).Description));
                var filter = Field<TextBox>(view, "itemFilter");
                filter.Text = "no-such-item-99999999";
                Invoke(picker, "OnMouseEnter", EventArgs.Empty);
                Check("item.tip empty filter clears old item", picker.Items.Count == 0 &&
                    String.IsNullOrEmpty(picker.AccessibleDescription));
                filter.Clear();
                var tag = Field<TableLayoutPanel>(view, "taggedSkills").Controls.OfType<ComboBox>().First();
                Check("skill.tip tagged candidate", !String.IsNullOrWhiteSpace(tag.AccessibleDescription)
                    && tag.AccessibleDescription.Contains(messages[200]));
                using (var form = new MainForm(catalog.GameRoot, null, path + ".one", catalog.GameRoot,
                    path + ".two", catalog.GameNumber))
                {
                    var templates = Field<ComboBox>(form, "templates");
                    templates.SelectedIndex = templates.Items.Cast<ItemTemplate>().ToList().FindIndex(t => t.Pid == weapon);
                    Check("item.tip design template", !String.IsNullOrWhiteSpace(templates.AccessibleDescription)
                        && templates.AccessibleDescription.Contains(catalog.FindItemPrototype(weapon).Description));
                }
                doc.RemoveInventory(doc.Inventory.Count - 1);
                Check("skill.set reject excess", !Set(view, grid, 1, 201) && !doc.IsDirty);
                Check("skill.set reject below base", !Set(view, grid, 1, 19) && !doc.IsDirty);
                Check("skill.set reject skipped value", !Set(view, grid, 0, 198) && !doc.IsDirty);
                bool changed = Set(view, grid, 0, 199) && Set(view, grid, 1, 200);
                byte[] exact = (byte[])baseline.Clone();
                PrototypeFields.Write(exact, doc.Skills[0].Offset, 67);
                PrototypeFields.Write(exact, doc.Skills[1].Offset, 180);
                Check("skill.set changed only selected skill bytes", changed && doc.ToBytes().SequenceEqual(exact));
                File.WriteAllBytes(path, doc.ToBytes());
                var after = SaveDocument.Load(path, catalog);
                Invoke(view, "DisplayDocument", after, "SLOT01");
                Check("skill.set read back", (int)grid.Rows[0].Cells[1].Value == 199 &&
                    (int)grid.Rows[1].Cells[1].Value == 200 && !after.IsDirty);
                bool atCap = Set(view, grid, 0, 200);
                Check("skill.set tagged cap", second ? !atCap && !after.IsDirty : atCap && after.Skills[0].Value == 68);
                Check("skill.set recalculate on agility change", Set(view, Field<DataGridView>(view, "numbers"), 5, 9)
                    && (int)grid.Rows[1].Cells[1].Value == (second ? 198 : 199));
                var all = SaveDocument.Load(path, catalog);
                all.SetTaggedSkill(0, 8);
                Invoke(view, "DisplayDocument", all, "SLOT01");
                tag = Field<TableLayoutPanel>(view, "taggedSkills").Controls.OfType<ComboBox>().First();
                all.SetPerk(38, 1);
                Invoke(view, "RefreshSkillValues");
                Invoke(tag, "OnMouseEnter", EventArgs.Empty);
                Check("skill.tip tagged sneak after perk change", tag.AccessibleDescription.Contains("光線"));
                all.SetPerk(38, 0);
                all.SetTaggedSkill(0, 0);
                Invoke(view, "DisplayDocument", all, "SLOT01");
                byte[] allTargets = (byte[])baseline.Clone();
                bool allAccepted = true;
                for (int i = 0; i < 18; i++)
                {
                    allAccepted &= Set(view, grid, i, i == 0 ? 199 : 200);
                    PrototypeFields.Write(allTargets, all.Skills[i].Offset, i == 0 ? 67 : 200 - expected[i]);
                }
                Check("skill.set every skill maps to its own field", allAccepted && allTargets.SequenceEqual(all.ToBytes()));
                if (second)
                {
                    var fourth = SaveDocument.Load(path, catalog);
                    fourth.SetPerk(51, 1);
                    fourth.SetTaggedSkill(3, 6);
                    Invoke(view, "DisplayDocument", fourth, "SLOT01");
                    Check("skill.tip fourth slot exception", Field<TableLayoutPanel>(view, "taggedSkills")
                        .Controls.OfType<ComboBox>().Last().AccessibleDescription.Contains("不另加 20"));
                    var original = SaveDocument.Load(args[1], catalog);
                    Invoke(view, "DisplayDocument", original, "SLOT01");
                    Check("skill.set preserve existing values above 200", (int)grid.Rows[0].Cells[1].Value == 300 &&
                        (int)grid.Rows[1].Cells[1].Value == 220 && Set(view, grid, 1, 220) &&
                        !original.IsDirty && File.ReadAllBytes(args[1]).SequenceEqual(original.ToBytes()));
                    Check("skill.tip refresh after lowering an existing high value",
                        grid.Rows[1].Cells[1].ToolTipText.Contains("目前超過") && Set(view, grid, 1, 200) &&
                        !grid.Rows[1].Cells[1].ToolTipText.Contains("目前超過"));
                    original = SaveDocument.Load(args[1], catalog);
                    Invoke(view, "DisplayDocument", original, "SLOT01");
                    CheckFirearm(view, catalog, original, path);
                }
                // Simulate a local translation with no readable messages in the resource cache only.
                var cache = Field<System.Collections.Generic.Dictionary<string, byte[]>>(catalog, "saveResources");
                string key = Path.Combine(Path.GetDirectoryName(catalog.MessageRelativePath), "skill.msg");
                var data = cache[key];
                try
                {
                    cache[key] = new byte[0];
                    var missing = SaveDocument.Load(path, catalog);
                    Invoke(view, "DisplayDocument", missing, "SLOT01");
                    Check("skill.tip missing translation", HasRowHelp(grid, 18) &&
                        grid.Rows[0].Cells[0].ToolTipText.Contains("命中") && !missing.IsDirty);
                }
                catch (InvalidDataException ex) { Check("skill.tip missing translation " + ex.Message, false); }
                finally { cache[key] = data; }

                // Exercise the resource loader's size check before a message can reach the cache.
                string root = Path.Combine(Path.GetTempPath(), "EditorChecks-" + Guid.NewGuid().ToString("N"));
                string emptyFile = Path.Combine(root, key);
                string originalRoot = catalog.DataRoot;
                PropertyInfo dataRoot = typeof(GameCatalog).GetProperty("DataRoot");
                Directory.CreateDirectory(Path.GetDirectoryName(emptyFile));
                try
                {
                    File.WriteAllBytes(emptyFile, new byte[0]);
                    dataRoot.SetValue(catalog, root, null);
                    cache.Remove(key);
                    var empty = SaveDocument.Load(path, catalog);
                    Invoke(view, "DisplayDocument", empty, "SLOT01");
                    Check("skill.tip empty file on disk", HasRowHelp(grid, 18) &&
                        grid.Rows[0].Cells[0].ToolTipText.Contains("命中") &&
                        !cache.ContainsKey(key) && !empty.IsDirty && File.ReadAllBytes(path).SequenceEqual(empty.ToBytes()));
                }
                catch (InvalidDataException ex) { Check("skill.tip empty file on disk " + ex.Message, false); }
                finally
                {
                    dataRoot.SetValue(catalog, originalRoot, null);
                    cache[key] = data;
                    Directory.Delete(root, true);
                }
            }
            return failures == 0 ? 0 : 1;
        }
        finally { File.Delete(path); }
    }
}
