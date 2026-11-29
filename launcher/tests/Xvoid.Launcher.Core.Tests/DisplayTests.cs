using Xvoid.Launcher.Core;
using Xunit;

namespace Xvoid.Launcher.Core.Tests;

public class DisplayTests
{
    static SystemSnapshot Laptop() => new(32, 20, 30, 28, 16, true, true,
        new[] { new GpuInfo("NVIDIA GeForce RTX 4060 Laptop GPU", GpuVendor.Nvidia, 8, "32.0") }, 70);

    static readonly AppPaths Paths = new(Path.Combine(Path.GetTempPath(), "xvoid-test-display"));

    static Settings Configured() => new() { GameExe = Path.Combine(Path.GetTempPath(), "game", "title.exe") };

    static LaunchPlan Play(Settings s, EngineKind kind = EngineKind.Nvidia) => Plans.Play(s, Laptop(), Paths, "victory.exe", kind);

    [Fact]
    public void Full_screen_is_on_by_default_for_the_nvidia_engine()
    {
        Assert.True(new Settings().Fullscreen);
        Assert.Equal("1", Play(Configured()).Environment["VICTORY_FULLSCREEN"]);
    }

    [Fact]
    public void Turned_off_it_says_so_outright()
    {
        var s = Configured(); s.Fullscreen = false;
        Assert.Equal("0", Play(s).Environment["VICTORY_FULLSCREEN"]);
    }

    [Fact]
    public void The_amd_engine_is_left_alone_because_its_commit_has_no_such_switch()
    {
        Assert.DoesNotContain("VICTORY_FULLSCREEN", Play(Configured(), EngineKind.Amd).Environment.Keys);
    }

    [Fact]
    public void A_value_the_person_put_in_the_extra_environment_stays()
    {
        var s = Configured();
        s.ExtraEnvironment["VICTORY_FULLSCREEN"] = "stretch";
        Assert.Equal("stretch", Play(s).Environment["VICTORY_FULLSCREEN"]);
    }
}
