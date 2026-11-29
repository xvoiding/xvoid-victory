using Xvoid.Launcher.Core;
using Xunit;

namespace Xvoid.Launcher.Core.Tests;

public class KeybindsTests
{
    /// <summary>The bindings.ini the launcher copied from the engine until v0.1.14.</summary>
    const string OldFile = """
        # Edit while the game is closed, or save for your next launch.
        Sensitivity = 0.135
        MoveUp = W
        MoveDown = S
        MoveLeft = A
        MoveRight = D
        RT = Mouse1
        LT = Mouse2
        A = Shift, Enter
        B = R, Backspace
        X = Space
        Y = F
        LB = Tab
        RB = Q
        LS = Ctrl
        RS = Mouse3
        Menu = Esc
        View = V
        DpadUp = Up
        DpadDown = Down
        DpadLeft = Left
        DpadRight = Right
        """;

    static string Has(string text, string id) => string.Join(",", Keybinds.Keys(text, id));

    [Fact]
    public void The_default_scheme_has_shift_run_c_crouch_and_space_jump()
    {
        var t = Keybinds.Template(ControlScheme.Default);
        Assert.Equal("Shift", Has(t, "LS"));          // click the left stick: run, again: sprint
        Assert.Equal("C,Backspace", Has(t, "B"));     // B crouches, and goes back in menus
        Assert.Equal("Space,Enter", Has(t, "A"));     // A jumps, and confirms in menus
        Assert.Equal("Mouse1", Has(t, "RT"));
        Assert.Equal("Mouse2", Has(t, "LT"));
    }

    [Fact]
    public void The_classic_scheme_has_shift_run_and_c_crouch_too()
    {
        var t = Keybinds.Template(ControlScheme.Classic);
        Assert.Equal("Shift,Enter", Has(t, "A"));     // run is on A
        Assert.Contains("C", Keybinds.Keys(t, "LS")); // crouch is the left stick click
        Assert.Equal("Space", Has(t, "X"));           // jump
    }

    [Theory]
    [InlineData(ControlScheme.Default)]
    [InlineData(ControlScheme.Classic)]
    public void A_template_has_no_two_buttons_on_one_key_and_matches_its_own_scheme_only(ControlScheme scheme)
    {
        var t = Keybinds.Template(scheme);
        Assert.Empty(Keybinds.Clashes(t));
        Assert.True(Keybinds.MatchesScheme(t, scheme));
        Assert.False(Keybinds.MatchesScheme(t, scheme == ControlScheme.Default ? ControlScheme.Classic : ControlScheme.Default));
        Assert.False(Keybinds.IsOldDefault(t) && scheme == ControlScheme.Default);
    }

    [Theory]
    [InlineData(ControlScheme.Default)]
    [InlineData(ControlScheme.Classic)]
    public void Every_button_is_listed_once_with_a_label(ControlScheme scheme)
    {
        var ids = Keybinds.Groups(scheme).SelectMany(g => g.Actions).Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var inFile = Keybinds.Template(scheme).Split('\n').Select(l => l.Split('=')[0].Trim()).Where(n => n.Length > 0 && !n.StartsWith('#')).ToList();
        foreach (var id in ids.Where(i => i != "DriveToggle")) Assert.Contains(id, inFile);   // the hand switch has no line until it has a key
        Assert.Equal(23, ids.Count);   // the 20 buttons, the two driving ones and the hand switch
        Assert.All(Keybinds.Groups(scheme).SelectMany(g => g.Actions), a => Assert.False(string.IsNullOrWhiteSpace(a.Label)));
    }

    [Fact]
    public void The_mouse_shoots_on_foot_and_w_and_s_drive_in_a_vehicle()
    {
        foreach (var scheme in new[] { ControlScheme.Default, ControlScheme.Classic })
        {
            var t = Keybinds.Template(scheme);
            Assert.Equal("Mouse1", Has(t, "RT"));
            Assert.Equal("Mouse2", Has(t, "LT"));
            Assert.Equal("W", Has(t, "Drive.RT"));
            Assert.Equal("S", Has(t, "Drive.LT"));
            Assert.Empty(Keybinds.Keys(t, "DriveToggle"));            // no line: the engine would read an empty one as a mistake
            Assert.DoesNotContain(t.Split('\n'), l => l.StartsWith("DriveToggle"));
        }
    }

    [Fact]
    public void W_as_forward_and_as_accelerate_is_not_a_clash_but_a_second_use_in_one_layer_is()
    {
        var t = Keybinds.Template(ControlScheme.Default);
        Assert.Empty(Keybinds.Clashes(t));                                          // W is MoveUp on foot and Drive.RT driving
        var twice = Keybinds.SetKeys(t, "Drive.LT", new[] { "W" });
        Assert.Equal(new[] { "Drive.LT", "Drive.RT" }, Assert.Single(Keybinds.Clashes(twice)).Ids.OrderBy(x => x));
        var toggle = Keybinds.SetKeys(t, "DriveToggle", new[] { "Shift" });         // the switch is in both layers
        var clash = Assert.Single(Keybinds.Clashes(toggle));
        Assert.Equal(new[] { "DriveToggle", "LS" }, clash.Ids.OrderBy(x => x));
        Assert.Empty(Keybinds.Clashes(Keybinds.SetKeys(t, "DriveToggle", new[] { "G" })));
    }

    [Fact]
    public void A_button_left_with_no_key_has_no_line_so_the_engine_still_reads_the_file()
    {
        var t = Keybinds.Template(ControlScheme.Default);
        var none = Keybinds.SetKeys(t, "RT", Array.Empty<string>());
        Assert.DoesNotContain(none.Split('\n'), l => l.StartsWith("RT "));   // no RT line left (Drive.RT has its own)
        Assert.Empty(Keybinds.Keys(none, "RT"));
        Assert.Equal("W", Has(none, "Drive.RT"));
        // clearing the only key of a line removes it; a line that was never there stays out
        Assert.Equal("A = X\n", Keybinds.SetKeys("A = X\nB = Y\n", "B", Array.Empty<string>()));
        Assert.Equal("A = X\n", Keybinds.SetKeys("A = X\n", "B", Array.Empty<string>()));
    }

    [Fact]
    public void The_labels_follow_the_scheme()
    {
        string Label(ControlScheme s, string id) => Keybinds.Groups(s).SelectMany(g => g.Actions).First(a => a.Id == id).Label;
        Assert.StartsWith("Run", Label(ControlScheme.Default, "LS"));
        Assert.Equal("Crouch", Label(ControlScheme.Default, "B"));
        Assert.StartsWith("Run", Label(ControlScheme.Classic, "A"));
        Assert.Equal("Crouch", Label(ControlScheme.Classic, "LS"));
    }

    [Fact]
    public void Reading_ignores_comments_case_and_spaces()
    {
        var text = "# a = b\r\nMOVEUP =  w ,  Up  # forward\r\nsensitivity=0.2\r\n";
        Assert.Equal(new[] { "w", "Up" }, Keybinds.Keys(text, "MoveUp"));
        Assert.Equal(0.2, Keybinds.SensitivityOf(text));
        Assert.Empty(Keybinds.Keys(text, "RT"));
        Assert.Equal(Keybinds.DefaultSensitivity, Keybinds.SensitivityOf("Sensitivity = nope\n"));
    }

    [Fact]
    public void Writing_replaces_the_first_line_drops_repeats_and_keeps_everything_else()
    {
        var text = "# keep me\r\nMoveUp = W\r\nRT = Mouse1\r\nMoveUp = Up\r\n";
        var next = Keybinds.SetKeys(text, "MoveUp", new[] { "I", "Up" });
        Assert.Equal("# keep me\r\nMoveUp = I, Up\r\nRT = Mouse1\r\n", next);
        Assert.Equal("# keep me\n\nX = Space\n".Replace("\n\n", "\n"), Keybinds.SetKeys("# keep me\n", "X", new[] { "Space" }));
        Assert.EndsWith("Y = F\n", Keybinds.SetKeys("RT = Mouse1\n", "Y", new[] { "F" }));
        Assert.Equal("Sensitivity = 0.3\n", Keybinds.WithSensitivity("Sensitivity = 0.135\n", 0.3));
    }

    [Fact]
    public void A_slot_is_replaced_cleared_or_added_and_a_key_is_never_listed_twice()
    {
        var two = new[] { "Space", "Enter" };
        Assert.Equal(new[] { "X", "Enter" }, Keybinds.WithSlot(two, 0, "X"));
        Assert.Equal(new[] { "Space", "X" }, Keybinds.WithSlot(two, 1, "X"));
        Assert.Equal(new[] { "Enter" }, Keybinds.WithSlot(two, 0, null));
        Assert.Equal(new[] { "Space" }, Keybinds.WithSlot(two, 1, null));
        Assert.Equal(new[] { "Space", "Q" }, Keybinds.WithSlot(new[] { "Space" }, 1, "Q"));
        Assert.Equal(new[] { "Q" }, Keybinds.WithSlot(Array.Empty<string>(), 0, "Q"));
        // Enter moved to the first slot leaves the second one's old key out, once
        Assert.Equal(new[] { "Enter" }, Keybinds.WithSlot(two, 0, "ENTER").Select(k => k.ToUpperInvariant() == "ENTER" ? "Enter" : k));
        // a key past the second slot survives
        Assert.Equal(new[] { "X", "B", "C" }, Keybinds.WithSlot(new[] { "A", "B", "C" }, 0, "X"));
    }

    [Fact]
    public void The_file_an_older_launcher_copied_is_recognised_but_one_with_a_key_changed_is_not()
    {
        Assert.True(Keybinds.IsOldDefault(OldFile));
        Assert.True(Keybinds.IsOldDefault(OldFile.Replace("0.135", "0.4")));   // sensitivity is not a key
        Assert.True(Keybinds.IsOldDefault(OldFile.ToLowerInvariant().Replace("sensitivity", "Sensitivity")));
        Assert.False(Keybinds.IsOldDefault(OldFile.Replace("RB = Q", "RB = E")));
        Assert.False(Keybinds.IsOldDefault(OldFile.Replace("LS = Ctrl", "LS = Ctrl, C")));
        Assert.False(Keybinds.IsOldDefault(""));
    }

    [Fact]
    public void An_untouched_old_file_moves_to_the_default_layout_and_keeps_the_sensitivity_and_a_copy()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys").FullName);
        File.WriteAllText(paths.Bindings, OldFile.Replace("0.135", "0.25"));
        Assert.True(Keybinds.MigrateOldDefault(paths, ControlScheme.Default));
        var now = File.ReadAllText(paths.Bindings);
        Assert.Equal("Shift", Has(now, "LS"));
        Assert.Equal(0.25, Keybinds.SensitivityOf(now));
        Assert.Contains("LS = Ctrl", File.ReadAllText(paths.Bindings + ".old"));
        // a second time there is nothing left to move
        Assert.False(Keybinds.MigrateOldDefault(paths, ControlScheme.Default));
    }

    [Fact]
    public void Changed_keys_and_the_classic_choice_are_left_alone()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys2").FullName);
        var mine = OldFile.Replace("RB = Q", "RB = E");
        File.WriteAllText(paths.Bindings, mine);
        Assert.False(Keybinds.MigrateOldDefault(paths, ControlScheme.Default));
        Assert.Equal(mine, File.ReadAllText(paths.Bindings));
        File.WriteAllText(paths.Bindings, OldFile);
        Assert.False(Keybinds.MigrateOldDefault(paths, ControlScheme.Classic));   // Classic is what that file was
        Assert.Equal(OldFile, File.ReadAllText(paths.Bindings));
        Assert.True(Plans.EnsureBindings(paths, ControlScheme.Default));          // Play moves it
        Assert.Equal("Shift", Has(File.ReadAllText(paths.Bindings), "LS"));
    }

    [Fact]
    public void Two_buttons_on_one_key_are_reported()
    {
        var t = Keybinds.SetKeys(Keybinds.Template(ControlScheme.Default), "B", new[] { "Shift" });
        var clash = Assert.Single(Keybinds.Clashes(t));
        Assert.Equal("Shift", clash.Key, ignoreCase: true);
        Assert.Equal(new[] { "B", "LS" }, clash.Ids.OrderBy(x => x));
    }

    [Fact]
    public void Windows_keys_become_the_names_the_engine_reads()
    {
        Assert.Equal("W", Keybinds.NameOfVirtualKey('W'));
        Assert.Equal("5", Keybinds.NameOfVirtualKey('5'));
        Assert.Equal("Shift", Keybinds.NameOfVirtualKey(0xA0));   // left shift
        Assert.Equal("Shift", Keybinds.NameOfVirtualKey(0xA1));
        Assert.Equal("Ctrl", Keybinds.NameOfVirtualKey(0xA3));
        Assert.Equal("Alt", Keybinds.NameOfVirtualKey(0xA4));
        Assert.Equal("Mouse3", Keybinds.NameOfVirtualKey(0x04));
        Assert.Equal("Mouse5", Keybinds.NameOfVirtualKey(0x06));
        Assert.Equal("Space", Keybinds.NameOfVirtualKey(0x20));
        Assert.Equal("Esc", Keybinds.NameOfVirtualKey(0x1B));
        Assert.Equal("0x74", Keybinds.NameOfVirtualKey(0x74));    // F5
        Assert.Null(Keybinds.NameOfVirtualKey(0));
        Assert.Null(Keybinds.NameOfVirtualKey(255));
        for (var vk = 1; vk < 255; vk++) Assert.True(Keybinds.IsEngineKey(Keybinds.NameOfVirtualKey(vk)!), $"vk {vk}");
    }

    [Theory]
    [InlineData("W", true)]
    [InlineData("w", true)]
    [InlineData("Mouse1", true)]
    [InlineData("0x70", true)]
    [InlineData("0xFF", false)]
    [InlineData("0x00", false)]
    [InlineData("F5", false)]
    [InlineData("Home", false)]
    [InlineData("", false)]
    public void The_engine_reads_only_these_names(string name, bool ok) => Assert.Equal(ok, Keybinds.IsEngineKey(name));

    [Theory]
    [InlineData("Mouse1", "Left mouse")]
    [InlineData("MOUSE3", "Middle mouse")]
    [InlineData("w", "W")]
    [InlineData("Left", "Left arrow")]
    [InlineData("0x74", "F5")]
    [InlineData("0x64", "Numpad 4")]
    [InlineData("0x24", "Home")]
    [InlineData("0xBC", ",")]
    [InlineData("0xE5", "Key 0xE5")]
    public void Keys_are_shown_by_their_everyday_names(string name, string shown) => Assert.Equal(shown, Keybinds.Display(name));

    [Fact]
    public void The_file_is_read_from_disk_or_taken_from_the_template_and_written_in_utf8_without_a_mark()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys3").FullName);
        Assert.Equal(Keybinds.Template(ControlScheme.Classic), Keybinds.Load(paths, ControlScheme.Classic));
        Assert.False(File.Exists(paths.Bindings));       // reading writes nothing
        Keybinds.Save(paths, "RT = Mouse1\n");
        Assert.Equal("RT = Mouse1\n", Keybinds.Load(paths, ControlScheme.Default));
        Assert.NotEqual(0xEF, File.ReadAllBytes(paths.Bindings)[0]);
    }

    [Fact]
    public void An_untouched_default_file_without_driving_keys_gets_them_and_keeps_its_old_copy()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys4").FullName);
        // v0.1.15's file: the Default layout, no driving lines
        var v15 = string.Join("\n", Keybinds.Template(ControlScheme.Default).Split('\n').Where(l => !l.StartsWith("Drive") && !l.Contains("While driving"))) ;
        Assert.False(Keybinds.HasDrivingLines(v15));
        File.WriteAllText(paths.Bindings, v15);
        File.WriteAllText(paths.Bindings + ".old", "the older layout");
        Assert.True(Keybinds.Migrate(paths, ControlScheme.Default));
        var now = File.ReadAllText(paths.Bindings);
        Assert.Equal("W", Has(now, "Drive.RT"));
        Assert.Equal("S", Has(now, "Drive.LT"));
        Assert.Equal("Shift", Has(now, "LS"));
        Assert.Equal("the older layout", File.ReadAllText(paths.Bindings + ".old"));
        Assert.False(Keybinds.Migrate(paths, ControlScheme.Default));   // nothing more to add
    }

    [Fact]
    public void A_file_with_a_changed_key_or_driving_lines_of_its_own_is_left_as_it_is()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys5").FullName);
        var mine = Keybinds.SetKeys(string.Join("\n", Keybinds.Template(ControlScheme.Default).Split('\n').Where(l => !l.StartsWith("Drive"))), "RB", new[] { "E" });
        File.WriteAllText(paths.Bindings, mine);
        Assert.False(Keybinds.Migrate(paths, ControlScheme.Default));
        Assert.Equal(mine, File.ReadAllText(paths.Bindings));
        var own = Keybinds.SetKeys(Keybinds.Template(ControlScheme.Default), "Drive.RT", new[] { "Space" });
        File.WriteAllText(paths.Bindings, own);
        Assert.False(Keybinds.Migrate(paths, ControlScheme.Default));
        Assert.Equal(own, File.ReadAllText(paths.Bindings));
    }

    [Fact]
    public void An_old_layout_goes_straight_to_the_default_with_driving_keys()
    {
        var paths = new AppPaths(Directory.CreateTempSubdirectory("xvoid-keys6").FullName);
        File.WriteAllText(paths.Bindings, OldFile);
        Assert.True(Keybinds.Migrate(paths, ControlScheme.Default));
        var now = File.ReadAllText(paths.Bindings);
        Assert.Equal("Shift", Has(now, "LS"));
        Assert.Equal("W", Has(now, "Drive.RT"));
        Assert.Contains("LS = Ctrl", File.ReadAllText(paths.Bindings + ".old"));
    }

    [Fact]
    public void Switching_scheme_keeps_the_driving_keys_someone_set()
    {
        var mine = Keybinds.SetKeys(Keybinds.Template(ControlScheme.Default), "Drive.RT", new[] { "Space" });
        var classic = Keybinds.KeepDriving(Keybinds.Template(ControlScheme.Classic), mine);
        Assert.Equal("Space", Has(classic, "Drive.RT"));
        Assert.Equal("Shift", Has(classic, "A").Split(',')[0]);
        Assert.Equal(Keybinds.Template(ControlScheme.Classic), Keybinds.KeepDriving(Keybinds.Template(ControlScheme.Classic), Keybinds.Template(ControlScheme.Classic)));
    }

    [Fact]
    public void The_engines_own_bindings_file_is_the_default_layout()
    {
        // The repository's bindings.ini is what the engine embeds and falls back to; the launcher's template must not drift from it.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !(File.Exists(Path.Combine(dir.FullName, "bindings.ini")) && File.Exists(Path.Combine(dir.FullName, "Cargo.toml"))))
            dir = dir.Parent;
        if (dir is null) return;   // run from a copy of the launcher alone
        var engine = File.ReadAllText(Path.Combine(dir.FullName, "bindings.ini")).Replace("\r\n", "\n");
        Assert.Equal(Keybinds.Template(ControlScheme.Default), engine);
    }

    [Fact]
    public void The_scheme_is_a_setting_and_defaults_to_the_games_default()
    {
        Assert.Equal(ControlScheme.Default, new Settings().ControlScheme);
    }
}
