using Xvoid.Launcher.Core;
using Xunit;

namespace Xvoid.Launcher.Core.Tests;

public class ScriptHookTests
{
    static SystemSnapshot Laptop() => new(32, 20, 30, 28, 16, true, true,
        new[] { new GpuInfo("NVIDIA GeForce RTX 4060 Laptop GPU", GpuVendor.Nvidia, 8, "32.0") }, 70);

    static readonly AppPaths Paths = new(Path.Combine(Path.GetTempPath(), "xvoid-test-shvi"));

    /// <summary>A game folder with the files an install leaves, less the ones named in <paramref name="leaveOut"/>.</summary>
    static string GameFolder(params string[] leaveOut)
    {
        var game = Directory.CreateTempSubdirectory("xvoid-game").FullName;
        var shvi = Path.Combine(game, "shvi");
        Directory.CreateDirectory(Path.Combine(shvi, "plugins"));
        Directory.CreateDirectory(Path.Combine(shvi, "natives"));
        var files = new[]
        {
            Path.Combine(shvi, "shvi_core.dll"),
            Path.Combine(shvi, "plugins", "trainer.asi"),
            Path.Combine(shvi, "natives", ScriptHookVi.GameBuild + ".json"),
        };
        foreach (var f in files)
            if (!leaveOut.Contains(Path.GetFileName(f))) File.WriteAllText(f, "");
        return game;
    }

    static Settings On(string game) => new() { GameExe = Path.Combine(game, "game_scarlett_master.exe"), ScriptHook = true };

    [Fact]
    public void Nothing_next_to_the_game_is_not_installed()
    {
        var game = Directory.CreateTempSubdirectory("xvoid-game").FullName;
        Assert.Equal(ScriptHookState.NotInstalled, ScriptHookVi.Check(game).State);
        Assert.False(ScriptHookVi.Check(game).CanLoad);
    }

    [Fact]
    public void No_game_chosen_is_not_installed()
    {
        Assert.Equal(ScriptHookState.NotInstalled, ScriptHookVi.Check(null).State);
        Assert.Equal(ScriptHookState.NotInstalled, ScriptHookVi.Check("").State);
    }

    [Fact]
    public void A_full_install_is_ready()
    {
        var status = ScriptHookVi.Check(GameFolder());
        Assert.Equal(ScriptHookState.Ready, status.State);
        Assert.True(status.CanLoad);
    }

    [Theory]
    [InlineData("trainer.asi", "trainer")]
    [InlineData("1794606036.json", "native table")]
    public void A_missing_piece_is_named(string leaveOut, string said)
    {
        var status = ScriptHookVi.Check(GameFolder(leaveOut));
        Assert.Equal(ScriptHookState.Incomplete, status.State);
        Assert.Contains(said, status.Summary);
        // The hook itself is there, so it still loads: the trainer just has less to offer.
        Assert.True(status.CanLoad);
    }

    [Fact]
    public void The_engine_is_told_to_load_it_when_it_is_on_and_installed()
    {
        var game = GameFolder();
        var plan = Plans.Play(On(game), Laptop(), Paths, "victory.exe", EngineKind.Nvidia);
        Assert.Equal(ScriptHookVi.CoreDll(game), plan.Environment[ScriptHookVi.EngineVariable]);
    }

    [Fact]
    public void It_is_left_alone_when_the_switch_is_off()
    {
        var game = GameFolder();
        var s = On(game); s.ScriptHook = false;
        Assert.DoesNotContain(ScriptHookVi.EngineVariable, Plans.Play(s, Laptop(), Paths, "victory.exe", EngineKind.Nvidia).Environment.Keys);
    }

    [Fact]
    public void It_is_left_alone_when_it_is_not_installed()
    {
        var game = Directory.CreateTempSubdirectory("xvoid-game").FullName;
        Assert.DoesNotContain(ScriptHookVi.EngineVariable, Plans.Play(On(game), Laptop(), Paths, "victory.exe", EngineKind.Nvidia).Environment.Keys);
    }

    [Fact]
    public void The_amd_engine_is_not_asked_to_load_it()
    {
        var game = GameFolder();
        Assert.False(ScriptHookVi.EngineCanLoad(EngineKind.Amd));
        Assert.DoesNotContain(ScriptHookVi.EngineVariable, Plans.Play(On(game), Laptop(), Paths, "victory.exe", EngineKind.Amd).Environment.Keys);
    }

    [Fact]
    public void The_menu_key_comes_from_the_install_marker()
    {
        var game = GameFolder();
        Assert.Equal("F4", ScriptHookVi.MenuKey(game));
        File.WriteAllLines(Path.Combine(game, "shvi", "xvoid-install.txt"), new[] { "ScriptHook VI abc", "key F8, theme ViceCity" });
        Assert.Equal("F8", ScriptHookVi.MenuKey(game));
    }

    [Fact]
    public void The_installer_is_embedded_and_pinned_to_the_commit_the_launcher_names()
    {
        var script = ScriptHookVi.InstallerScript();
        Assert.Contains("[Parameter(Mandatory = $true)][string]$GameFolder", script);
        // The script's default and the launcher's constant must not drift apart.
        Assert.Contains($"[string]$Commit = '{ScriptHookVi.Commit}'", script);
        Assert.Contains($"$Build = '{ScriptHookVi.GameBuild}'", script);
        Assert.Contains(ScriptHookVi.Repo, script);
    }

    [Fact]
    public void The_installer_names_the_visual_studio_generator_instead_of_leaving_it_to_cmake()
    {
        // A MinGW CMake on the PATH defaults to Ninja, which cannot take -A x64 and finds no compiler.
        var script = ScriptHookVi.InstallerScript();
        Assert.Contains("'-G', $generator, '-A', 'x64'", script);
        Assert.Contains("'Visual Studio 17 2022'", script);
    }

    [Fact]
    public void The_installer_is_written_with_a_byte_order_mark()
    {
        var dir = Directory.CreateTempSubdirectory("xvoid-script").FullName;
        var path = ScriptHookVi.WriteInstaller(dir);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
    }

    [Fact]
    public void The_fun_rows_are_embedded_and_name_the_natives_they_stand_in_for()
    {
        var fun = ScriptHookVi.FunSource();
        foreach (var id in new[] { "fun.explobullets", "fun.firebullets", "fun.explopunch", "fun.firepunch", "fun.blasttype", "fun.firetype", "fun.blastsize", "fun.range" })
            Assert.Contains($"\"{id}\"", fun);
        Assert.Contains("ADD_EXPLOSION", fun);
        Assert.All(fun, c => Assert.True(c < 128, "the include is read as ANSI by MSVC without a byte order mark, so it stays ASCII"));
    }

    [Fact]
    public void The_installer_adds_the_fun_rows_with_two_single_line_patches()
    {
        // Single lines only: the author's files may have Windows line endings, which a multi-line match would miss.
        var script = ScriptHookVi.InstallerScript();
        Assert.Contains("xvoid_fun.inc", script);
        Assert.Contains("{C::Weapons, \"Ammo\", {\"weapon.infclip\",", script);
        Assert.Contains("A::SET_PED_DROPS_WEAPONS_WHEN_DEAD(c.ped, 0, !f.on); });", script);
        Assert.Contains("\"fun $(if ($funDone)", script);
        // every id the group lists is one the include registers
        var fun = ScriptHookVi.FunSource();
        foreach (var id in new[] { "fun.explobullets", "fun.firebullets", "fun.explopunch", "fun.firepunch", "fun.blasttype", "fun.firetype", "fun.blastsize", "fun.range" })
            Assert.Contains($"\"{id}\"", script);
    }

    [Fact]
    public void The_installer_is_written_with_the_fun_rows_beside_it()
    {
        var dir = Directory.CreateTempSubdirectory("xvoid-script").FullName;
        ScriptHookVi.WriteInstaller(dir);
        var inc = Path.Combine(dir, "xvoid_fun.inc");
        Assert.True(File.Exists(inc));
        Assert.Equal(ScriptHookVi.FunSource(), File.ReadAllText(inc));
        Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(inc)[..3]);
    }

    [Fact]
    public void An_install_without_the_fun_rows_says_to_build_again_and_one_with_them_does_not()
    {
        var game = GameFolder();
        var old = ScriptHookVi.Check(game);
        Assert.Equal(ScriptHookState.Ready, old.State);
        Assert.Contains("Fun rows", old.Summary);
        Assert.False(ScriptHookVi.HasFunRows(game));

        File.WriteAllLines(Path.Combine(game, "shvi", "xvoid-install.txt"), new[] { "ScriptHook VI abc", "key F8, theme ViceCity", "fun yes" });
        Assert.True(ScriptHookVi.HasFunRows(game));
        // made before the driving switch existed: it is the one thing left to add
        Assert.False(ScriptHookVi.HasDriveHook(game));
        var half = ScriptHookVi.Check(game).Summary;
        Assert.DoesNotContain("Fun rows", half);
        Assert.Contains("driving keys", half);

        File.WriteAllLines(Path.Combine(game, "shvi", "xvoid-install.txt"), new[] { "ScriptHook VI abc", "key F8, theme ViceCity", "fun yes", "drive yes" });
        Assert.True(ScriptHookVi.HasDriveHook(game));
        // made before the LEONIDA-X menu existed: that is the one thing left to add
        Assert.False(ScriptHookVi.HasLeonidaMenu(game));
        Assert.Contains("LEONIDA-X menu", ScriptHookVi.Check(game).Summary);
        Assert.DoesNotContain("driving keys", ScriptHookVi.Check(game).Summary);

        File.WriteAllLines(Path.Combine(game, "shvi", "xvoid-install.txt"), new[] { "ScriptHook VI abc", "key F8, theme ViceCity", "fun yes", "drive yes", "leonida yes" });
        Assert.True(ScriptHookVi.HasLeonidaMenu(game));
        Assert.Equal("Installed.", ScriptHookVi.Check(game).Summary);
        Assert.Equal("F8", ScriptHookVi.MenuKey(game));
    }

    [Fact]
    public void The_driving_switch_is_embedded_and_sets_the_variable_the_engine_reads()
    {
        var hpp = ScriptHookVi.DriveSource();
        Assert.Contains("XVOID_DRIVING", hpp);
        Assert.Contains("namespace xvoid_drive", hpp);
        Assert.Contains("inline void Publish(bool inVehicle)", hpp);
        Assert.Contains("#include <cstdlib>", hpp);     // it stands in for this include, so it brings it
        Assert.Contains("_putenv_s", hpp);
        Assert.All(hpp, c => Assert.True(c < 128, "the include is read as ANSI by MSVC without a byte order mark, so it stays ASCII"));
    }

    [Fact]
    public void The_installer_adds_the_driving_switch_with_two_single_line_patches_and_says_so_in_its_marker()
    {
        var script = ScriptHookVi.InstallerScript();
        Assert.Contains("xvoid_drive.hpp", script);
        Assert.Contains("$includeAt = '#include <cstdlib>'", script);
        Assert.Contains("$tickAt = 'if (!Valid(ctx_.ped)) return;'", script);
        Assert.Contains("xvoid_drive::Publish(ctx_.inVehicle);", script);
        Assert.Contains("\"drive $(if ($driveDone)", script);
        Assert.Contains("$hpp = Join-Path $trainerDir 'trainer.hpp'\n    $funSource", script.Replace("\r\n", "\n"));   // set before either step needs it
        // the engine side reads the same name
        Assert.Contains("XVOID_DRIVING", ScriptHookVi.DriveSource());
    }

    [Fact]
    public void The_installer_is_written_with_the_driving_switch_beside_it()
    {
        var dir = Directory.CreateTempSubdirectory("xvoid-script2").FullName;
        ScriptHookVi.WriteInstaller(dir);
        var hpp = Path.Combine(dir, "xvoid_drive.hpp");
        Assert.True(File.Exists(hpp));
        Assert.Equal(ScriptHookVi.DriveSource(), File.ReadAllText(hpp));
        Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(hpp)[..3]);
    }

    [Fact]
    public void The_leonida_menu_is_embedded_ascii_and_registers_every_row_the_menu_page_uses()
    {
        var inc = ScriptHookVi.LeonidaSource();
        Assert.All(inc, c => Assert.True(c < 128, "the include is read as ANSI by MSVC without a byte order mark, so it stays ASCII"));
        foreach (var id in new[] { "lx.bulletproof", "lx.fireproof", "lx.explosionproof", "lx.nofall", "lx.noclip", "lx.learn", "lx.playas", "lx.playasgo", "lx.back",
                                   "lx.saveperson", "lx.outfitlearn", "lx.outfit", "lx.outfitgo", "lx.search", "lx.autocollect", "lx.repairclean", "lx.time",
                                   "lx.nonpcs", "lx.hotkeys", "lx.inspect", "lx.companion" })
            Assert.Contains($"\"{id}\"", inc);
        // the hooks the installer calls
        foreach (var hook in new[] { "void RegisterLeonida()", "void BuildLeonidaPage(shvi::ui::Menu& menu)", "static void XvoidKey(", "void XvoidHotkeys(bool menuOpen)", "bool XvoidTakeDirty()" })
            Assert.Contains(hook, inc);
        // the line the installer rewrites when the menu is on F4
        Assert.Contains("kXvoidMenuVk = 0x77;", inc);
        // what this build cannot do is said, not faked
        Assert.Contains("relationship", inc);
        Assert.DoesNotContain("\"lx.relationship", inc);
        Assert.DoesNotContain("\"lx.skip", inc);
        Assert.DoesNotContain("\"lx.clothes", inc);
    }

    [Fact]
    public void The_installer_adds_the_leonida_menu_all_or_nothing_with_single_line_patches_and_says_so_in_its_marker()
    {
        var script = ScriptHookVi.InstallerScript();
        Assert.Contains("xvoid_leonida.inc", script);
        foreach (var anchor in new[]
        {
            "enum class Category { Player, Weapons, Vehicle, Spawn, Teleport, Time, Weather, World, Misc, Count };",
            "'    Ref lastSpawned_{};'",
            "'#include <cstring>'",
            "void OnKey(std::uint32_t vk, int isDown, void* user) {",
            "std::make_unique<ui::Menu>(\"VI TRAINER\")",
            "t.XvoidTakeDirty()",
            "RegisterLeonida();",
            "BuildLeonidaPage(menu);",
            "XvoidHotkeys(menu->IsOpen());",
        })
            Assert.Contains(anchor, script);
        // none is added unless every anchor is found
        Assert.Contains("if ($missing.Count -gt 0)", script);
        Assert.Contains("\"leonida $(if ($leonidaDone)", script);
        // F4 as the menu key moves "never wanted" to F8 in the include itself
        Assert.Contains("kXvoidMenuVk = 0x77;' 'kXvoidMenuVk = 0x73;'", script);
        // every anchor line is one line: the author's files may have Windows line endings
        foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
            if (line.TrimStart().StartsWith("$enumAt =") || line.TrimStart().StartsWith("$memberAt ="))
                Assert.EndsWith("'", line.TrimEnd());
    }

    [Fact]
    public void The_installer_is_written_with_the_leonida_menu_beside_it()
    {
        var dir = Directory.CreateTempSubdirectory("xvoid-script3").FullName;
        ScriptHookVi.WriteInstaller(dir);
        var inc = Path.Combine(dir, "xvoid_leonida.inc");
        Assert.True(File.Exists(inc));
        Assert.Equal(ScriptHookVi.LeonidaSource(), File.ReadAllText(inc));
        Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(inc)[..3]);
    }

    [Fact]
    public void The_installer_arguments_quote_the_paths_and_carry_the_choices()
    {
        var args = ScriptHookVi.InstallerArguments(@"C:\a b\Install.ps1", @"D:\Xbox Series X GTA 6", @"C:\w x", viceCity: true, f8: true);
        Assert.Contains("-File \"C:\\a b\\Install.ps1\"", args);
        Assert.Contains("-GameFolder \"D:\\Xbox Series X GTA 6\"", args);
        Assert.Contains("-Theme ViceCity -Key F8", args);
        Assert.Contains("-Theme Stock -Key F4", ScriptHookVi.InstallerArguments("s", "g", "w", viceCity: false, f8: false));
    }

    [Fact]
    public void The_switch_is_off_by_default_and_the_installer_choices_start_on()
    {
        Assert.False(new Settings().ScriptHook);
        Assert.True(new Settings().ScriptHookViceCity);
        Assert.True(new Settings().ScriptHookF8);
    }
}
