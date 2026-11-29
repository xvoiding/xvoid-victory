using System.Text;
using Xvoid.Launcher.Core;
using Xunit;

namespace Xvoid.Launcher.Core.Tests;

public sealed class RamAndLogTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("xvoid-ram-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData(32, 8.0, RamLevel.Fine)]
    [InlineData(32, 5.0, RamLevel.Low)]
    [InlineData(32, 2.9, RamLevel.Critical)]
    [InlineData(32, 0.013, RamLevel.Critical)]
    [InlineData(16, 4.5, RamLevel.Fine)]   // limits scale down: 4 GB low, 1.9 GB critical
    [InlineData(16, 3.0, RamLevel.Low)]
    [InlineData(16, 1.5, RamLevel.Critical)]
    [InlineData(0, 0.0, RamLevel.Fine)]    // a failed read is not a warning
    public void Free_ram_levels(double ram, double free, RamLevel expected) => Assert.Equal(expected, RamCheck.Level(ram, free));

    [Fact]
    public void Programs_are_added_up_by_name_and_the_small_and_system_ones_left_out()
    {
        const long gb = 1024L * 1024 * 1024;
        var hogs = RamCheck.Group(new (string, long)[]
        {
            ("chrome", 2 * gb), ("chrome", 3 * gb), ("chrome", gb / 4),
            ("ollama_llama_server", 6 * gb), ("ollama", gb / 2),
            ("System", 9 * gb), ("victory", 8 * gb), ("notepad", gb / 10), ("Discord", gb + gb / 2),
        });
        Assert.Equal(new[] { "Ollama", "Chrome", "Discord" }, hogs.Select(h => h.Name));
        Assert.Equal(6.5, hogs[0].Gb, 2);
        Assert.Equal(5.25, hogs[1].Gb, 2);
    }

    [Fact]
    public void The_notice_names_the_programs_and_mentions_frame_generation_only_when_it_is_on()
    {
        var hogs = new[] { new MemoryHog("Chrome", 5.1), new MemoryHog("Ollama", 3.4) };
        Assert.Null(RamCheck.Evaluate(32, 12, hogs, true));

        var on = RamCheck.Evaluate(32, 1.6, hogs, true)!;
        Assert.Equal(RamLevel.Critical, on.Level);
        Assert.Contains("Only 1.6 GB", on.Text);
        Assert.Contains("Chrome 5.1 GB", on.Text);
        Assert.Contains("Ollama 3.4 GB", on.Text);
        Assert.Contains("frame generation", on.Text);

        var off = RamCheck.Evaluate(32, 1.6, hogs, false)!;
        Assert.DoesNotContain("frame generation", off.Text);

        var low = RamCheck.Evaluate(32, 4.8, Array.Empty<MemoryHog>(), false)!;
        Assert.Equal(RamLevel.Low, low.Level);
        Assert.DoesNotContain("Using the most", low.Text);
    }

    [Fact]
    public void Free_ram_is_read_from_the_pressure_line_and_the_crash_report()
    {
        Assert.Equal(13, LogParser.ParseFreeRamMb("WARN victory_gpu::residency: host memory pressure: limiting texture prefetch pid=10992 frame=12841 physical_free_mib=13 available_commit_mib=51870 buffer_mirror_span_mib=1078"));
        Assert.Equal(1642520 / 1024.0, LogParser.ParseFreeRamMb("INFO title: BacktraceBreakpad:...:488:parameter `system.memory.free`, value: `1642520`")!.Value, 3);
        Assert.Null(LogParser.ParseFreeRamMb("INFO victory_gpu::host: the system changed the budget of the card's memory"));
        Assert.Null(LogParser.ParseFreeRamMb("parameter `system.memory.total`, value: `33250816`"));
    }

    [Fact]
    public void A_crash_with_almost_no_free_ram_is_called_out_of_memory()
    {
        var low = ExitAdvice.Explain(-1073741819, false, false, 13)!;
        Assert.Contains("ran out of RAM", low);
        Assert.Contains("13 MB", low);

        Assert.Contains("access violation", ExitAdvice.Explain(-1073741819, false, false, 2676)!);
        Assert.Contains("access violation", ExitAdvice.Explain(-1073741819, false, false)!);
        // A failed allocation the engine reported itself keeps its own, commit-based advice.
        Assert.Contains("Windows had no commit left", ExitAdvice.Explain(-1073740791, true, false, 13)!);
        Assert.Null(ExitAdvice.Explain(0, false, false, 5));
    }

    [Fact]
    public void A_huge_crash_file_is_cut_to_its_last_lines()
    {
        var path = Path.Combine(_dir, "launcher-crash.txt");
        using (var w = new StreamWriter(path, false, new UTF8Encoding(false)))
            for (var i = 0; i < 4000; i++) w.WriteLine($"entry {i:D5} " + new string('x', 60));
        var before = new FileInfo(path).Length;

        Assert.True(LogHygiene.CapFile(path, maxBytes: 100_000, keepBytes: 20_000));
        var after = File.ReadAllText(path);
        Assert.True(new FileInfo(path).Length < 21_000);
        Assert.True(new FileInfo(path).Length < before / 10);
        Assert.StartsWith("[", after);
        Assert.Contains("earlier bytes removed", after.Split('\n')[0]);
        // The first kept line is whole, and the file still ends with the last entry.
        Assert.Matches(@"^entry \d{5} x{60}$", after.Split('\n')[1].TrimEnd('\r'));
        Assert.EndsWith("entry 03999 " + new string('x', 60) + Environment.NewLine, after);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_small_or_missing_file_is_left_alone()
    {
        var path = Path.Combine(_dir, "small.txt");
        File.WriteAllText(path, "short");
        Assert.False(LogHygiene.CapFile(path, maxBytes: 1000, keepBytes: 100));
        Assert.Equal("short", File.ReadAllText(path));
        Assert.False(LogHygiene.CapFile(Path.Combine(_dir, "missing.txt")));
    }
}
