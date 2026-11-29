using System.Buffers.Binary;
using System.Globalization;

namespace Xvoid.Launcher.Core.Cheats;

/// <summary>What a number in the game's memory is stored as.</summary>
public enum ValueKind { Int32, Int64, Float }

public static class ValueKinds
{
    public static int Size(ValueKind kind) => kind == ValueKind.Int64 ? 8 : 4;

    public static string Name(ValueKind kind) => kind switch
    {
        ValueKind.Int32 => "WHOLE NUMBER (4 BYTES)",
        ValueKind.Int64 => "WHOLE NUMBER (8 BYTES)",
        _ => "DECIMAL (FLOAT)",
    };

    /// <summary>The bytes of a number as typed, or null when it is not a number of that kind.</summary>
    public static byte[]? Parse(ValueKind kind, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        switch (kind)
        {
            case ValueKind.Int32:
                if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)) return null;
                var b4 = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b4, i); return b4;
            case ValueKind.Int64:
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) return null;
                var b8 = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b8, l); return b8;
            default:
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) || float.IsNaN(f) || float.IsInfinity(f)) return null;
                var bf = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(bf, f); return bf;
        }
    }

    public static string Format(ValueKind kind, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Size(kind)) return "?";
        return kind switch
        {
            ValueKind.Int32 => BinaryPrimitives.ReadInt32LittleEndian(bytes).ToString(CultureInfo.InvariantCulture),
            ValueKind.Int64 => BinaryPrimitives.ReadInt64LittleEndian(bytes).ToString(CultureInfo.InvariantCulture),
            _ => BinaryPrimitives.ReadSingleLittleEndian(bytes).ToString("0.###", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The value read from memory plus <paramref name="delta"/>, as bytes of the same kind; null when the value does not fit.</summary>
    public static byte[]? Add(ValueKind kind, ReadOnlySpan<byte> current, double delta)
    {
        if (current.Length < Size(kind)) return null;
        switch (kind)
        {
            case ValueKind.Int32:
            {
                var v = BinaryPrimitives.ReadInt32LittleEndian(current) + Math.Round(delta);
                if (v is < int.MinValue or > int.MaxValue) return null;
                var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, (int)v); return b;
            }
            case ValueKind.Int64:
            {
                var v = (decimal)BinaryPrimitives.ReadInt64LittleEndian(current) + (decimal)Math.Round(delta);
                if (v < long.MinValue || v > long.MaxValue) return null;
                var b = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, (long)v); return b;
            }
            default:
            {
                var v = BinaryPrimitives.ReadSingleLittleEndian(current) + (float)delta;
                if (float.IsNaN(v) || float.IsInfinity(v)) return null;
                var b = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(b, v); return b;
            }
        }
    }
}
