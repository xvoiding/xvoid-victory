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

public sealed class TextureRoomAndBackupTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("xvoid-bk-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    // ---- texture room
    [Fact]
    public void An_8_GB_card_gets_room_for_dlss_and_frame_generation()
    {
        // budget guessed as 8 * 1024 * 0.82 = 6717 MB (the card showed 7188 idle and 6693 with other programs on it)
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Auto, 8, true, null));   // DLSS: 900 + 400 reserved
        Assert.Equal(62, TextureRoom.Percent(TextureMemory.Auto, 8, true, 0));      // ready: + 1200
        Assert.Equal(53, TextureRoom.Percent(TextureMemory.Auto, 8, true, 2));      // on: + 1800
        Assert.Equal(71, TextureRoom.Percent(TextureMemory.MoreRoom, 8, true, null)); // + 600
        Assert.Equal(44, TextureRoom.Percent(TextureMemory.MoreRoom, 8, true, 2));
        Assert.Equal(35, TextureRoom.Percent(TextureMemory.MoreRoom, 4, true, 2));  // never under 35
    }

    [Fact]
    public void A_big_card_keeps_the_engines_own_values_and_the_engines_own_choice_always_does()
    {
        // A card with room to spare keeps the engine's values (80 with frame generation on, 86 ready) and sets nothing for DLSS alone.
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Auto, 24, true, 2));
        Assert.Equal(86, TextureRoom.Percent(TextureMemory.Auto, 24, true, 0));
        Assert.Null(TextureRoom.Percent(TextureMemory.Auto, 16, true, null));
        // A 16 GB card with frame generation on is just under the engine's 80, so it gets the smaller number it needs.
        Assert.Equal(76, TextureRoom.Percent(TextureMemory.Auto, 16, true, 2));
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Engine, 8, true, 2));
        Assert.Null(TextureRoom.Percent(TextureMemory.Engine, 8, true, null));
    }

    [Fact]
    public void Texture_room_is_left_alone_without_dlss_or_a_known_card()
    {
        Assert.Null(TextureRoom.Percent(TextureMemory.Auto, 8, false, null));
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Auto, null, true, 2));   // unknown card: the engine's own number
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Auto, 0, true, 2));
        // The engine's own budget, once a run has logged it, sizes the room even when Windows does not say how big the card is.
        Assert.Equal(53, TextureRoom.Percent(TextureMemory.Auto, null, true, 2, 6693));   // this PC's run: a budget of 6693 MB
        Assert.Equal(53, TextureRoom.Percent(TextureMemory.Auto, 0, true, 2, 6693));
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Engine, null, true, 2, 6693));
        Assert.Equal(80, TextureRoom.Percent(TextureMemory.Auto, null, true, 2, 400));    // a nonsense budget is ignored
    }

    // ---- DLSS health, from the lines this PC's 74-minute run printed
    [Fact]
    public void The_engines_dlss_lines_are_read()
    {
        var d = LogParser.ParseDlssFrame("2026-11-29T03:11:45Z  INFO victory_gpu::streamline: DLSS per frame: 0.00 upscalings by DLSS, 1.25 failed, 0.00 left to the title's FidelityFX (2 by DLSS so far)")!;
        Assert.Equal(1.25, d.Failed);
        Assert.Equal(2, d.TotalByDlss);
        var g = LogParser.ParseFrameGen("INFO victory_gpu::streamline: DLSS Frame Generation: 8 presents with it on, 0 off, 0 frames shown by it (status 0x0)")!;
        Assert.Equal((8, 0, 0L), (g.On, g.Off, g.Shown));
        Assert.True(LogParser.IsDlssOutOfVram("WARN victory_gpu::streamline: DLSS: the upscaling was not recorded: slEvaluateFeature: warning: out of VRAM (39) (the output keeps what it had) id=20744"));
        Assert.False(LogParser.IsDlssOutOfVram("WARN victory_gpu::device: out of VRAM somewhere else"));
        Assert.Null(LogParser.ParseDlssFrame("INFO something else"));
    }

    [Fact]
    public void The_over_budget_note_after_the_total_is_read_and_its_absence_is_zero()
    {
        var plain = LogParser.ParseDlssFrame("INFO victory_gpu::streamline: DLSS per frame: 1.00 upscalings by DLSS, 0.00 failed, 0.00 left to the title's FidelityFX (5000 by DLSS so far)")!;
        Assert.Equal(0, plain.OverBudget);
        Assert.Equal(5000, plain.TotalByDlss);
        var over = LogParser.ParseDlssFrame("INFO victory_gpu::streamline: DLSS per frame: 1.00 upscalings by DLSS, 0.00 failed, 0.00 left to the title's FidelityFX (5000 by DLSS so far); 0.75 of them with the card's memory past its budget")!;
        Assert.Equal(0.75, over.OverBudget);
        Assert.Equal(1.0, over.Upscalings);
        Assert.True(LogParser.IsDlssOutOfVram("WARN victory_gpu::streamline: DLSS: Streamline recorded an upscaling with the card's memory past its budget (warning: out of VRAM, 39): DLSS goes on"));
    }

    [Fact]
    public void The_cards_memory_budget_is_read_from_the_engines_lines()
    {
        Assert.Equal(7188, LogParser.ParseCardBudgetMb("INFO victory_gpu::host: video memory as the system counts it, right before the swap chain is made: the card's own: budget 7188 MB, in use 77 MB, 3722 MB could still be reserved, 0 MB reserved; the PC's shared with the card: budget 15467 MB, in use 209 MB"));
        Assert.Equal(6693, LogParser.ParseCardBudgetMb("INFO victory_gpu::host: the texture queue's room: 7773 MB in use - 68 MB free in texture blocks + 0 MB kept for card copies of title buffers + 563 MB kept for render targets = 8268 MB against a line of 5354 MB (80.0 % of a budget of 6693 MB; 5098 MB after face headroom)"));
        Assert.Null(LogParser.ParseCardBudgetMb("INFO victory_gpu::host: 6.4 fps, 156.2 ms/frame"));
        Assert.Null(LogParser.ParseCardBudgetMb("the card's own: budget 12 MB"));
    }

    [Fact]
    public void The_newest_run_log_gives_the_lowest_budget_from_its_two_ends_only()
    {
        var logs = Path.Combine(_dir, "logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "run-20261128-000000.log"), "the card's own: budget 5000 MB, in use 1 MB\n");
        var lines = new List<string> { "INFO the card's own: budget 7188 MB, in use 77 MB" };
        lines.AddRange(Enumerable.Repeat("INFO " + new string('x', 200) + " (80.0 % of a budget of 4000 MB; ", 20)); // the middle, never read
        File.WriteAllText(Path.Combine(logs, "run-20261129-000000.log"), string.Join('\n', lines) + "\nINFO the texture queue's room: 1 MB (80.0 % of a budget of 6693 MB; 5098 MB\n");
        File.SetLastWriteTimeUtc(Path.Combine(logs, "run-20261128-000000.log"), new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Path.Combine(logs, "run-20261129-000000.log"), new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc));
        // read in full (the file is smaller than head + tail), the lowest of the newest log wins: the middle line's 4000
        Assert.Equal(4000, LogHygiene.LastCardBudgetMb(logs, 500_000, 500_000));
        // only the two ends: the head has 7188, the tail 6693, and the middle's 4000 is never read
        Assert.Equal(6693, LogHygiene.LastCardBudgetMb(logs, 120, 90));
        Assert.Null(LogHygiene.LastCardBudgetMb(Path.Combine(_dir, "nologs")));
    }

    [Fact]
    public void Dlss_is_called_failing_working_or_too_early()
    {
        var s = TimeSpan.FromSeconds;
        Assert.Null(DlssHealth.Describe(false, null, s(600), 0, 100, 100, 0));          // not asked
        Assert.Null(DlssHealth.Describe(true, 2, s(20), 0, 0, 0, 0));                   // too early
        var vram = DlssHealth.Describe(true, 2, s(300), 2, 40, 40, 0)!;                  // this PC's run
        Assert.True(vram.Problem);
        Assert.Contains("ran out of VRAM", vram.Text);
        Assert.Contains("More room for DLSS", vram.Text);
        Assert.True(DlssHealth.Describe(true, null, s(300), 5, 30, 0, 0)!.Problem);     // failing without the VRAM word
        var past = DlssHealth.Describe(true, 2, s(300), 5000, 0, 400, 900, 120)!;        // upscaling fine, memory past its budget
        Assert.False(past.Problem);
        Assert.Contains("DLSS is working, and frame generation is adding frames.", past.Text);
        Assert.Contains("More room for DLSS", past.Text);
        Assert.DoesNotContain("past its budget", DlssHealth.Describe(true, 2, s(300), 5000, 0, 400, 900, 3)!.Text); // a few seconds is nothing
        Assert.Null(DlssHealth.Describe(true, null, s(300), 5, 0, 0, 0));               // nothing to say yet
        var ok = DlssHealth.Describe(true, null, s(300), 5000, 0, 0, 0)!;
        Assert.False(ok.Problem);
        Assert.Equal("DLSS is working.", ok.Text);
        Assert.Contains("adding frames", DlssHealth.Describe(true, 2, s(300), 5000, 0, 0, 900)!.Text);
        Assert.True(DlssHealth.Describe(true, 2, s(300), 5000, 0, 0, 0)!.Problem);      // working, but no frames shown
        Assert.False(DlssHealth.Describe(true, 2, s(60), 5000, 0, 0, 0)!.Problem);      // frame gen gets 90 s
    }

    // ---- save backups
    string Data()
    {
        var d = Path.Combine(_dir, "data");
        foreach (var parts in new[] { new[] { "7952987A", "saves", "0009", "SARC0000", "v1", "0" }, new[] { "7952987A", "saves", "0009", "Player", "v6", "0" }, new[] { "7952987A", "storage", "settings", "settings.xml" } })
        {
            var rel = string.Join('/', parts);
            var p = Path.Combine(new[] { d }.Concat(parts).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, "save " + rel);
        }
        // Crash dumps and the like are not saves.
        var tmp = Path.Combine(d, "7952987A", "temp", "x.dmp");
        Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
        File.WriteAllText(tmp, "dump");
        return d;
    }

    [Fact]
    public void A_backup_copies_saves_and_storage_only_and_matches_byte_for_byte()
    {
        var data = Data();
        var backups = Path.Combine(_dir, "backups");
        var r = SaveBackup.Run(data, backups, new DateTime(2026, 11, 28, 23, 17, 5));

        Assert.False(r.Skipped);
        Assert.Equal(3, r.Files);
        Assert.Equal(Path.Combine(backups, "2026-11-28_231705"), r.Folder);
        Assert.Equal("save 7952987A/saves/0009/SARC0000/v1/0",
            File.ReadAllText(Path.Combine(r.Folder!, "7952987A", "saves", "0009", "SARC0000", "v1", "0")));
        Assert.True(File.Exists(Path.Combine(r.Folder!, "7952987A", "storage", "settings", "settings.xml")));
        Assert.False(Directory.Exists(Path.Combine(r.Folder!, "7952987A", "temp")));
        Assert.True(File.Exists(Path.Combine(r.Folder!, "RESTORE.txt")));
    }

    [Fact]
    public void Nothing_is_copied_again_until_a_save_changes()
    {
        var data = Data();
        var backups = Path.Combine(_dir, "backups");
        var first = SaveBackup.Run(data, backups, new DateTime(2026, 11, 28, 23, 17, 0));
        var again = SaveBackup.Run(data, backups, new DateTime(2026, 11, 28, 23, 40, 0));
        Assert.True(again.Skipped);
        Assert.Equal(first.Folder, again.Folder);
        Assert.Single(new DirectoryInfo(backups).GetDirectories());

        File.WriteAllText(Path.Combine(data, "7952987A", "saves", "0009", "SARC0000", "v1", "0"), "progress 4%");
        var changed = SaveBackup.Run(data, backups, new DateTime(2026, 11, 28, 23, 55, 0));
        Assert.False(changed.Skipped);
        Assert.Equal(2, new DirectoryInfo(backups).GetDirectories().Length);
    }

    [Fact]
    public void No_saves_means_nothing_to_back_up_and_no_folder()
    {
        var r = SaveBackup.Run(Path.Combine(_dir, "empty"), Path.Combine(_dir, "backups"), DateTime.Now);
        Assert.True(r.Skipped);
        Assert.Equal(0, r.Files);
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));
    }

    [Fact]
    public void Only_the_newest_ten_automatic_backups_are_kept_and_labelled_ones_stay()
    {
        var data = Data();
        var backups = Path.Combine(_dir, "backups");
        var manual = SaveBackup.Run(data, backups, new DateTime(2026, 1, 1, 0, 0, 0), "manual");
        var save = Path.Combine(data, "7952987A", "saves", "0009", "SARC0000", "v1", "0");
        for (var i = 1; i <= 13; i++)
        {
            File.WriteAllText(save, "progress " + i);
            Assert.False(SaveBackup.Run(data, backups, new DateTime(2026, 2, 1, 0, i, 0)).Skipped);
        }
        var names = new DirectoryInfo(backups).GetDirectories().Select(d => d.Name).OrderBy(n => n).ToList();
        Assert.Contains("2026-01-01_000000_manual", names);
        Assert.Equal(10, names.Count(n => n.StartsWith("2026-02-01")));
        Assert.DoesNotContain("2026-02-01_000100", names);   // the oldest automatic ones went
        Assert.Contains("2026-02-01_001300", names);
        Assert.NotNull(manual.Folder);
    }
}
