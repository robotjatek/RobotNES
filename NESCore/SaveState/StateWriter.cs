using System.Buffers.Binary;
using System.Text;

namespace NESCore.SaveState;

/// <summary>
/// Little-endian binary writer over a growable buffer. Every component writes its own
/// private fields through this in a fixed field order; the reader mirrors that order.
/// Explicit primitives (no reflection / object serialization) keep the format stable
/// and versionable.
/// </summary>
public sealed class StateWriter
{
    private readonly List<byte> _bytes = [];

    public int Length => _bytes.Count;

    public void Write(byte value) => _bytes.Add(value);

    public void Write(bool value) => _bytes.Add(value ? (byte)1 : (byte)0);

    public void Write(ushort value) => WriteUShort(value);

    public void Write(uint value) => WriteUInt(value);

    public void Write(int value) => WriteInt(value);

    public void Write(ulong value) => WriteULong(value);

    public void Write(float value) => WriteFloat(value);

    public void Write(double value) => WriteDouble(value);

    public void WriteUShort(ushort value)
    {
        Span<byte> tmp = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(tmp, value);
        _bytes.Add(tmp[0]);
        _bytes.Add(tmp[1]);
    }

    public void WriteUInt(uint value)
    {
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, value);
        foreach (var b in tmp) _bytes.Add(b);
    }

    public void WriteInt(int value)
    {
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(tmp, value);
        foreach (var b in tmp) _bytes.Add(b);
    }

    public void WriteDouble(double value)
    {
        Span<byte> tmp = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(tmp, value);
        foreach (var b in tmp) _bytes.Add(b);
    }

    public void WriteULong(ulong value)
    {
        Span<byte> tmp = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, value);
        foreach (var b in tmp) _bytes.Add(b);
    }

    public void WriteFloat(float value)
    {
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(tmp, value);
        foreach (var b in tmp) _bytes.Add(b);
    }

    public void WriteBytes(ReadOnlySpan<byte> data)
    {
        foreach (var b in data) _bytes.Add(b);
    }

    public void WriteString(string value)
    {
        var data = Encoding.UTF8.GetBytes(value);
        WriteUInt((uint)data.Length);
        WriteBytes(data);
    }

    public byte[] ToArray() => _bytes.ToArray();
}
