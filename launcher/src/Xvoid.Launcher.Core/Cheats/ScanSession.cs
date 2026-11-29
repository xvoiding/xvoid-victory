using System.Buffers.Binary;

namespace Xvoid.Launcher.Core.Cheats;

public enum ScanMode { Exact, Changed, Unchanged, Increased, Decreased }

/// <summary>
/// Cheat Engine's way of finding a number: scan everything for the value, change it in the game, scan the matches again, until
/// few are left. Matches are kept as addresses with the value they had at the last scan.
/// </summary>
public sealed class ScanSession
{
    /// <summary>Matches kept at most: past this the scan says the value is too common to follow.</summary>
    public int MaxMatches { get; init; } = 4_000_000;
    const int Chunk = 4 * 1024 * 1024;
    const int Page = 4096;
    const int Window = 64 * 1024;

    long[] _addresses = Array.Empty<long>();
    byte[] _previous = Array.Empty<byte>();
    double _progress;

    public ValueKind Kind { get; private set; }
    public bool Started { get; private set; }
    public int Count { get; private set; }
    /// <summary>The first scan stopped at <see cref="MaxMatches"/>: the value is too common; pick a less common one.</summary>
    public bool Truncated { get; private set; }
    public double Progress => Volatile.Read(ref _progress);

    public void Reset()
    {
        _addresses = Array.Empty<long>(); _previous = Array.Empty<byte>();
        Count = 0; Started = false; Truncated = false; _progress = 0;
    }

    public IReadOnlyList<long> Addresses(int max) => _addresses.Take(Math.Min(max, Count)).ToArray();

    /// <summary>Scans the writable memory for <paramref name="value"/> (bytes of <paramref name="kind"/>), on 4-byte boundaries.</summary>
    public void First(IMemorySource memory, ValueKind kind, byte[] value, CancellationToken cancel = default)
    {
        var size = ValueKinds.Size(kind);
        if (value.Length != size) throw new ArgumentException("The value does not fit the kind.", nameof(value));
        Reset();
        Kind = kind;
        var hits = new List<long>();
        var found = new List<byte>();
        var regions = memory.Regions().ToList();
        double total = Math.Max(1, regions.Sum(r => (double)r.Size)), done = 0;
        var buffer = new byte[Chunk + 4];
        foreach (var region in regions)
        {
            for (long offset = 0; offset < region.Size; offset += Chunk)
            {
                cancel.ThrowIfCancellationRequested();
                var want = (int)Math.Min(Chunk, region.Size - offset);
                // 8-byte values begin at 4-byte steps, so a chunk reads 4 bytes past its end to see the last one whole.
                var extra = size == 8 && offset + want < region.Size ? 4 : 0;
                var read = ReadBest(memory, region.Start + offset, buffer.AsSpan(0, want + extra));
                for (var i = 0; i + size <= read && i < want; i += 4)
                {
                    if (!buffer.AsSpan(i, size).SequenceEqual(value)) continue;
                    if (hits.Count >= MaxMatches) { Truncated = true; goto finished; }
                    hits.Add(region.Start + offset + i);
                    found.AddRange(value);
                }
                done += want;
                Volatile.Write(ref _progress, done / total);
            }
        }
    finished:
        _addresses = hits.ToArray();
        _previous = found.ToArray();
        Count = _addresses.Length;
        Started = true;
        Volatile.Write(ref _progress, 1);
    }

    /// <summary>Keeps the matches whose value now fits <paramref name="mode"/>. <paramref name="value"/> is needed for Exact.</summary>
    public void Next(IMemorySource memory, ScanMode mode, byte[]? value, CancellationToken cancel = default)
    {
        if (!Started) throw new InvalidOperationException("Scan first.");
        var size = ValueKinds.Size(Kind);
        if (mode == ScanMode.Exact && (value is null || value.Length != size)) throw new ArgumentException("An exact scan needs a value.", nameof(value));
        var keepAddresses = new List<long>(Math.Min(Count, 1024));
        var keepValues = new List<byte>();
        var window = new byte[Window];
        long windowStart = 0; var windowLength = 0;
        var now = new byte[8];
        for (var n = 0; n < Count; n++)
        {
            if ((n & 0x3FFF) == 0) { cancel.ThrowIfCancellationRequested(); Volatile.Write(ref _progress, (double)n / Count); }
            var address = _addresses[n];
            if (address < windowStart || address + size > windowStart + windowLength)
            {
                windowStart = address;
                windowLength = ReadBest(memory, address, window);
            }
            if (address + size > windowStart + windowLength) continue; // gone: unreadable now
            var current = window.AsSpan((int)(address - windowStart), size);
            var before = _previous.AsSpan(n * size, size);
            if (!Matches(Kind, mode, current, before, value)) continue;
            keepAddresses.Add(address);
            current.CopyTo(now);
            keepValues.AddRange(now.AsSpan(0, size).ToArray());
        }
        _addresses = keepAddresses.ToArray();
        _previous = keepValues.ToArray();
        Count = _addresses.Length;
        Truncated = false;
        Volatile.Write(ref _progress, 1);
    }

    /// <summary>The value an address held at the last scan, as text.</summary>
    public string? LastValue(int index) =>
        index >= 0 && index < Count ? ValueKinds.Format(Kind, _previous.AsSpan(index * ValueKinds.Size(Kind), ValueKinds.Size(Kind))) : null;

    static bool Matches(ValueKind kind, ScanMode mode, ReadOnlySpan<byte> now, ReadOnlySpan<byte> before, byte[]? value)
    {
        switch (mode)
        {
            case ScanMode.Exact: return now.SequenceEqual(value);
            case ScanMode.Unchanged: return now.SequenceEqual(before);
            case ScanMode.Changed: return !now.SequenceEqual(before);
        }
        var cmp = Compare(kind, now, before);
        return mode == ScanMode.Increased ? cmp > 0 : cmp < 0;
    }

    static int Compare(ValueKind kind, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => kind switch
    {
        ValueKind.Int32 => BinaryPrimitives.ReadInt32LittleEndian(a).CompareTo(BinaryPrimitives.ReadInt32LittleEndian(b)),
        ValueKind.Int64 => BinaryPrimitives.ReadInt64LittleEndian(a).CompareTo(BinaryPrimitives.ReadInt64LittleEndian(b)),
        _ => BinaryPrimitives.ReadSingleLittleEndian(a).CompareTo(BinaryPrimitives.ReadSingleLittleEndian(b)),
    };

    /// <summary>Reads as much of the span as can be read: a failed read of a big stretch is tried again page by page.</summary>
    static int ReadBest(IMemorySource memory, long address, Span<byte> buffer)
    {
        var read = memory.Read(address, buffer);
        if (read == buffer.Length || read > 0) return read;
        var total = 0;
        for (var at = 0; at < buffer.Length; at += Page)
        {
            var part = memory.Read(address + at, buffer.Slice(at, Math.Min(Page, buffer.Length - at)));
            if (part == 0) break;
            total += part;
            if (part < Math.Min(Page, buffer.Length - at)) break;
        }
        return total;
    }
}
