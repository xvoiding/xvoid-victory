using Xunit;
using System.Buffers.Binary;
using Xvoid.Launcher.Core.Cheats;

namespace Xvoid.Launcher.Core.Tests;

/// <summary>A process's memory as byte arrays at addresses.</summary>
sealed class FakeMemory : IMemorySource
{
    readonly SortedDictionary<long, byte[]> _regions = new();
    public void Map(long start, int size) => _regions[start] = new byte[size];
    public IEnumerable<MemRegion> Regions() => _regions.Select(r => new MemRegion(r.Key, r.Value.Length));

    (byte[] Data, int Offset)? Find(long address)
    {
        foreach (var (start, data) in _regions)
            if (address >= start && address < start + data.Length) return (data, (int)(address - start));
        return null;
    }

    public int Read(long address, Span<byte> buffer)
    {
        if (Find(address) is not var (data, offset)) return 0;
        var n = Math.Min(buffer.Length, data.Length - offset);
        data.AsSpan(offset, n).CopyTo(buffer);
        return n;
    }

    public bool Write(long address, ReadOnlySpan<byte> bytes)
    {
        if (Find(address) is not var (data, offset) || offset + bytes.Length > data.Length) return false;
        bytes.CopyTo(data.AsSpan(offset));
        return true;
    }

    public void SetInt(long address, int value)
    {
        var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, value); Write(address, b);
    }

    public int GetInt(long address)
    {
        Span<byte> b = stackalloc byte[4]; Read(address, b); return BinaryPrimitives.ReadInt32LittleEndian(b);
    }
}

public sealed class CheatTests
{
    static byte[] Int(int v) => ValueKinds.Parse(ValueKind.Int32, v.ToString())!;

    [Fact]
    public void A_first_scan_finds_the_value_on_four_byte_boundaries_only()
    {
        var mem = new FakeMemory();
        mem.Map(0x10000, 4096);
        mem.SetInt(0x10000 + 8, 4215);
        mem.SetInt(0x10000 + 100, 4215);
        // 4215 at an odd offset is not a number the game keeps there
        mem.Write(0x10000 + 201, Int(4215));
        var scan = new ScanSession();
        scan.First(mem, ValueKind.Int32, Int(4215));
        Assert.Equal(new long[] { 0x10008, 0x10064 }, scan.Addresses(10));
        Assert.Equal("4215", scan.LastValue(0));
    }

    [Fact]
    public void Scanning_again_keeps_only_what_became_the_new_value()
    {
        var mem = new FakeMemory();
        mem.Map(0x20000, 8192);
        foreach (var off in new[] { 16, 400, 4000 }) mem.SetInt(0x20000 + off, 4215);
        var scan = new ScanSession();
        scan.First(mem, ValueKind.Int32, Int(4215));
        Assert.Equal(3, scan.Count);

        mem.SetInt(0x20000 + 400, 3900);          // the money was spent: only one of them follows it
        mem.SetInt(0x20000 + 16, 7);
        scan.Next(mem, ScanMode.Exact, Int(3900));
        Assert.Equal(new long[] { 0x20000 + 400 }, scan.Addresses(5));
        Assert.Equal("3900", scan.LastValue(0));
    }

    [Fact]
    public void Changed_unchanged_increased_and_decreased_follow_the_last_scan()
    {
        var mem = new FakeMemory();
        mem.Map(0x30000, 4096);
        foreach (var off in new[] { 0, 4, 8, 12 }) mem.SetInt(0x30000 + off, 50);
        var scan = new ScanSession();
        scan.First(mem, ValueKind.Int32, Int(50));
        mem.SetInt(0x30000 + 0, 60);  // up
        mem.SetInt(0x30000 + 4, 40);  // down
        // 8 and 12 stay
        var up = new ScanSession(); up.First(mem, ValueKind.Int32, Int(50)); // fresh scan of what is still 50
        Assert.Equal(2, up.Count);

        scan.Next(mem, ScanMode.Increased, null);
        Assert.Equal(new long[] { 0x30000 }, scan.Addresses(9));

        var s2 = new ScanSession(); mem.SetInt(0x30000, 50); mem.SetInt(0x30004, 50);
        s2.First(mem, ValueKind.Int32, Int(50));
        mem.SetInt(0x30000, 51); mem.SetInt(0x30004, 49);
        var dec = Clone(s2, mem); dec.Next(mem, ScanMode.Decreased, null);
        Assert.Equal(new long[] { 0x30004 }, dec.Addresses(9));
        var chg = Clone(s2, mem); chg.Next(mem, ScanMode.Changed, null);
        Assert.Equal(new long[] { 0x30000, 0x30004 }, chg.Addresses(9));
        var same = Clone(s2, mem); same.Next(mem, ScanMode.Unchanged, null);
        Assert.Equal(new long[] { 0x30008, 0x3000C }, same.Addresses(9));
    }

    // a scan is single-use state, so each mode starts from the same memory as at the first scan
    static ScanSession Clone(ScanSession first, FakeMemory mem)
    {
        var copy = new ScanSession();
        var snapshot = new FakeMemory();
        foreach (var r in mem.Regions()) snapshot.Map(r.Start, (int)r.Size);
        // rebuild: values as at the first scan, which the test sets again below
        copy.First(Revert(mem), ValueKind.Int32, Int(50));
        return copy;
    }

    static FakeMemory Revert(FakeMemory mem)
    {
        // The first-scan state of the memory used above: 50 at the four offsets.
        var back = new FakeMemory();
        back.Map(0x30000, 4096);
        foreach (var off in new[] { 0, 4, 8, 12 }) back.SetInt(0x30000 + off, 50);
        return back;
    }

    [Fact]
    public void Whole_numbers_of_eight_bytes_and_floats_are_found_too_even_across_a_chunk_edge()
    {
        var mem = new FakeMemory();
        mem.Map(0x100000, 5 * 1024 * 1024);
        var big = ValueKinds.Parse(ValueKind.Int64, "5000000000")!;
        // a value that begins four bytes before the 4 MB chunk edge
        mem.Write(0x100000 + 4 * 1024 * 1024 - 4, big);
        var f = ValueKinds.Parse(ValueKind.Float, "12.5")!;
        mem.Write(0x100000 + 1000, f);

        var s64 = new ScanSession(); s64.First(mem, ValueKind.Int64, big);
        Assert.Equal(new long[] { 0x100000 + 4 * 1024 * 1024 - 4 }, s64.Addresses(4));
        var sf = new ScanSession(); sf.First(mem, ValueKind.Float, f);
        Assert.Equal(new long[] { 0x100000 + 1000 }, sf.Addresses(4));
        Assert.Equal("12.5", sf.LastValue(0));
    }

    [Fact]
    public void A_value_that_is_everywhere_stops_the_scan_and_says_so()
    {
        var mem = new FakeMemory();
        mem.Map(0x1000, 4096);   // all zeros
        var scan = new ScanSession { MaxMatches = 100 };
        scan.First(mem, ValueKind.Int32, Int(0));
        Assert.True(scan.Truncated);
        Assert.Equal(100, scan.Count);
        scan.Reset();
        Assert.False(scan.Started);
        Assert.Equal(0, scan.Count);
    }

    [Fact]
    public void Numbers_are_typed_and_added_by_kind()
    {
        Assert.Null(ValueKinds.Parse(ValueKind.Int32, "12.5"));
        Assert.Null(ValueKinds.Parse(ValueKind.Int32, "99999999999"));
        Assert.Null(ValueKinds.Parse(ValueKind.Float, "abc"));
        Assert.Equal("-5", ValueKinds.Format(ValueKind.Int32, ValueKinds.Parse(ValueKind.Int32, "-5")!));
        Assert.Equal("1000100", ValueKinds.Format(ValueKind.Int32, ValueKinds.Add(ValueKind.Int32, Int(100), 1_000_000)!));
        Assert.Null(ValueKinds.Add(ValueKind.Int32, Int(int.MaxValue), 1));    // would wrap
        Assert.Equal("7.5", ValueKinds.Format(ValueKind.Float, ValueKinds.Add(ValueKind.Float, ValueKinds.Parse(ValueKind.Float, "5")!, 2.5)!));
    }

    [Fact]
    public void A_cheat_list_sets_adds_and_holds_a_value_until_it_is_let_go()
    {
        var mem = new FakeMemory();
        mem.Map(0x5000, 4096);
        mem.SetInt(0x5000, 100);
        using var cheats = new CheatList();
        cheats.Attach(mem, everyMs: 10);
        var money = cheats.Add("Money", 0x5000, ValueKind.Int32);

        Assert.True(cheats.Set(money, Int(999_999)));
        Assert.Equal(999_999, mem.GetInt(0x5000));

        Assert.True(cheats.Freeze(money, true));
        mem.SetInt(0x5000, 12);                 // the game spends it
        Thread.Sleep(250);
        Assert.Equal(999_999, mem.GetInt(0x5000));   // held

        cheats.Freeze(money, false);
        mem.SetInt(0x5000, 12);
        Thread.Sleep(150);
        Assert.Equal(12, mem.GetInt(0x5000));   // let go

        Assert.Same(money, cheats.Find("Money"));
        cheats.Add("Money", 0x5004, ValueKind.Int32);          // the same name replaces
        Assert.Single(cheats.Entries);
        cheats.Remove("Money");
        Assert.Null(cheats.Find("Money"));
    }

    [Fact]
    public void Nothing_is_read_or_written_once_the_game_is_gone()
    {
        var cheats = new CheatList();
        var e = cheats.Add("Money", 0x5000, ValueKind.Int32);
        Assert.Null(cheats.Read(e));
        Assert.False(cheats.Set(e, Int(1)));
        Assert.False(cheats.Freeze(e, true));
    }
}
