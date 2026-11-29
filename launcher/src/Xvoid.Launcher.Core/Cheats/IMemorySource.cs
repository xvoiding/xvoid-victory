namespace Xvoid.Launcher.Core.Cheats;

/// <summary>A stretch of the game's memory that can be read and written.</summary>
public readonly record struct MemRegion(long Start, long Size);

/// <summary>The memory of the running game, or a stand-in for it in tests.</summary>
public interface IMemorySource
{
    /// <summary>The committed, writable regions, in address order.</summary>
    IEnumerable<MemRegion> Regions();

    /// <summary>Reads up to <paramref name="buffer"/>.Length bytes; returns how many were read (0 when the address cannot be read).</summary>
    int Read(long address, Span<byte> buffer);

    bool Write(long address, ReadOnlySpan<byte> data);
}
