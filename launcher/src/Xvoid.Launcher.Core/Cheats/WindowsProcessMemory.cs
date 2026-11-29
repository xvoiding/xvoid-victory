using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Xvoid.Launcher.Core.Cheats;

/// <summary>The memory of a running process, through the Windows calls Cheat Engine uses.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessMemory : IMemorySource, IDisposable
{
    const uint ProcessAccess = 0x0008 | 0x0010 | 0x0020 | 0x0400; // vm operation, read, write, query
    const uint MemCommit = 0x1000;
    const uint PageNoAccess = 0x01, PageGuard = 0x100;
    const uint Writable = 0x04 | 0x08 | 0x40 | 0x80; // read-write, write-copy, and the executable ones

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryBasicInformation
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nuint VirtualQueryEx(nint process, nint address, out MemoryBasicInformation info, nuint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool ReadProcessMemory(nint process, nint address, byte* buffer, nuint size, out nuint read);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool WriteProcessMemory(nint process, nint address, byte* buffer, nuint size, out nuint written);

    readonly nint _handle;

    WindowsProcessMemory(nint handle) => _handle = handle;

    /// <summary>Opens the process for reading and writing; null when Windows refuses (it has ended, or runs at a higher level).</summary>
    public static WindowsProcessMemory? Open(int processId)
    {
        var handle = OpenProcess(ProcessAccess, false, processId);
        return handle == 0 ? null : new WindowsProcessMemory(handle);
    }

    public IEnumerable<MemRegion> Regions()
    {
        long address = 0;
        var length = (nuint)Marshal.SizeOf<MemoryBasicInformation>();
        while (VirtualQueryEx(_handle, (nint)address, out var info, length) != 0)
        {
            var size = (long)info.RegionSize;
            if (size <= 0) yield break;
            if (info.State == MemCommit && (info.Protect & (PageNoAccess | PageGuard)) == 0 && (info.Protect & Writable) != 0)
                yield return new MemRegion((long)info.BaseAddress, size);
            var next = (long)info.BaseAddress + size;
            if (next <= address) yield break;
            address = next;
        }
    }

    public unsafe int Read(long address, Span<byte> buffer)
    {
        if (buffer.IsEmpty) return 0;
        fixed (byte* p = buffer)
            return ReadProcessMemory(_handle, (nint)address, p, (nuint)buffer.Length, out var read) || read > 0 ? (int)read : 0;
    }

    public unsafe bool Write(long address, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return false;
        fixed (byte* p = data)
            return WriteProcessMemory(_handle, (nint)address, p, (nuint)data.Length, out var written) && (int)written == data.Length;
    }

    public void Dispose() => CloseHandle(_handle);
}
