using Xvoid.Launcher.Core;
using Xunit;

namespace Xvoid.Launcher.Core.Tests;

public sealed class PreparedMarksTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("xvoid-marks-").FullName;

    string Exe(string folder, string content)
    {
        var d = Path.Combine(_dir, folder);
        Directory.CreateDirectory(d);
        var p = Path.Combine(d, "victory.exe");
        File.WriteAllText(p, content);
        return p;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void The_same_program_under_a_new_tag_keeps_its_marks()
    {
        var a = PreparedMarks.Stamp(Exe("v0.1.7", "engine bytes"));
        var b = PreparedMarks.Stamp(Exe("v0.1.8", "engine bytes"));
        Assert.NotNull(a);
        Assert.Equal(a, b);

        var s = new Settings();
        s.ShadersPrepared["nvidia"] = a!;
        Assert.True(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, b, "NVIDIA v0.1.8"));
    }

    [Fact]
    public void A_changed_program_loses_them()
    {
        var a = PreparedMarks.Stamp(Exe("old", "engine bytes"));
        var b = PreparedMarks.Stamp(Exe("new", "engine bytes, changed"));
        Assert.NotEqual(a, b);

        var s = new Settings();
        s.PipelinesPrepared["nvidia"] = a!;
        Assert.False(PreparedMarks.Is(s.PipelinesPrepared, EngineKind.Nvidia, b, "NVIDIA v0.1.8"));
    }

    [Fact]
    public void A_mark_is_per_engine()
    {
        var stamp = PreparedMarks.Stamp(Exe("x", "bytes"));
        var s = new Settings();
        s.ShadersPrepared["amd"] = stamp!;
        Assert.False(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, stamp, "NVIDIA v1"));
        Assert.True(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Amd, stamp, "AMD v1"));
    }

    [Fact]
    public void No_program_is_never_prepared()
    {
        Assert.Null(PreparedMarks.Stamp(null));
        Assert.Null(PreparedMarks.Stamp(Path.Combine(_dir, "missing", "victory.exe")));
        var s = new Settings();
        s.ShadersPrepared["nvidia"] = "NVIDIA not installed";
        Assert.False(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, null, "NVIDIA v1"));
    }

    [Fact]
    public void An_old_tag_mark_counts_while_that_tag_is_installed_and_becomes_a_hash()
    {
        var stamp = PreparedMarks.Stamp(Exe("v0.1.7", "engine bytes"));
        var s = new Settings();
        s.ShadersPrepared["nvidia"] = "NVIDIA v0.1.7";
        s.PipelinesPrepared["nvidia"] = "NVIDIA v0.1.7";

        Assert.True(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, stamp, "NVIDIA v0.1.7"));
        Assert.True(PreparedMarks.Upgrade(s, EngineKind.Nvidia, "NVIDIA v0.1.7", stamp));
        Assert.Equal(stamp, s.ShadersPrepared["nvidia"]);
        Assert.Equal(stamp, s.PipelinesPrepared["nvidia"]);

        // Now a rebuild under another tag still counts.
        Assert.True(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, stamp, "NVIDIA v0.1.8"));
    }

    [Fact]
    public void An_old_mark_for_another_tag_is_left_alone()
    {
        var stamp = PreparedMarks.Stamp(Exe("v0.1.8", "engine bytes"));
        var s = new Settings();
        s.ShadersPrepared["nvidia"] = "NVIDIA v0.1.5";
        Assert.False(PreparedMarks.Upgrade(s, EngineKind.Nvidia, "NVIDIA v0.1.8", stamp));
        Assert.Equal("NVIDIA v0.1.5", s.ShadersPrepared["nvidia"]);
        Assert.False(PreparedMarks.Is(s.ShadersPrepared, EngineKind.Nvidia, stamp, "NVIDIA v0.1.8"));
    }

    [Fact]
    public void The_stamp_follows_a_file_that_is_rewritten()
    {
        var p = Exe("x", "first");
        var a = PreparedMarks.Stamp(p);
        File.WriteAllText(p, "second, and longer");
        Assert.NotEqual(a, PreparedMarks.Stamp(p));
    }

    [Fact]
    public void The_warm_up_mark_keeps_its_name()
    {
        var p = Exe("w", "engine bytes");
        var paths = new AppPaths(Path.Combine(_dir, "root"));
        Assert.Equal(Path.Combine(paths.Warmed, PreparedMarks.Hash16(p)), WarmUp.MarkFile(paths, p));
        Assert.Equal(16, PreparedMarks.Hash16(p).Length);
    }
}
