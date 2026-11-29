namespace Xvoid.Launcher.Core.Cheats;

/// <summary>A number found in the game's memory, with a name, that can be read, set, added to and held.</summary>
public sealed class CheatEntry
{
    public required string Name { get; init; }
    public required long Address { get; init; }
    public required ValueKind Kind { get; init; }
    /// <summary>Written back every moment while set: the value the number is held at.</summary>
    public byte[]? Held { get; set; }
    public bool Frozen => Held is not null;
}

/// <summary>The found numbers and the thread that holds the frozen ones.</summary>
public sealed class CheatList : IDisposable
{
    readonly object _gate = new();
    readonly List<CheatEntry> _entries = new();
    Timer? _timer;
    IMemorySource? _memory;

    public IReadOnlyList<CheatEntry> Entries { get { lock (_gate) return _entries.ToArray(); } }

    public CheatEntry? Find(string name) { lock (_gate) return _entries.FirstOrDefault(e => e.Name == name); }

    /// <summary>Adds an entry, replacing one of the same name.</summary>
    public CheatEntry Add(string name, long address, ValueKind kind)
    {
        var entry = new CheatEntry { Name = name, Address = address, Kind = kind };
        lock (_gate) { _entries.RemoveAll(e => e.Name == name); _entries.Add(entry); }
        return entry;
    }

    public void Remove(string name) { lock (_gate) _entries.RemoveAll(e => e.Name == name); }

    public void Clear() { lock (_gate) _entries.Clear(); }

    /// <summary>Starts holding frozen entries against <paramref name="memory"/> every <paramref name="everyMs"/> ms.</summary>
    public void Attach(IMemorySource memory, int everyMs = 40)
    {
        Detach();
        _memory = memory;
        _timer = new Timer(_ => Hold(), null, everyMs, everyMs);
    }

    public void Detach()
    {
        _timer?.Dispose(); _timer = null; _memory = null;
        lock (_gate) foreach (var e in _entries) e.Held = null;
    }

    void Hold()
    {
        var memory = _memory;
        if (memory is null) return;
        CheatEntry[] now;
        lock (_gate) now = _entries.Where(e => e.Frozen).ToArray();
        foreach (var e in now)
            if (e.Held is { } held) memory.Write(e.Address, held);
    }

    public byte[]? Read(CheatEntry entry)
    {
        var memory = _memory;
        if (memory is null) return null;
        var buffer = new byte[ValueKinds.Size(entry.Kind)];
        return memory.Read(entry.Address, buffer) == buffer.Length ? buffer : null;
    }

    public bool Set(CheatEntry entry, byte[] value)
    {
        var memory = _memory;
        if (memory is null) return false;
        if (entry.Frozen) entry.Held = value;
        return memory.Write(entry.Address, value);
    }

    /// <summary>Holds the entry at <paramref name="value"/> from now on (and writes it now).</summary>
    public bool Hold(CheatEntry entry, byte[] value)
    {
        var memory = _memory;
        if (memory is null) return false;
        entry.Held = value;
        return memory.Write(entry.Address, value);
    }

    /// <summary>Holds the entry at what it is now, or lets it go. False when the value cannot be read.</summary>
    public bool Freeze(CheatEntry entry, bool on)
    {
        if (!on) { entry.Held = null; return true; }
        var now = Read(entry);
        if (now is null) return false;
        entry.Held = now;
        return true;
    }

    public void Dispose() => Detach();
}
