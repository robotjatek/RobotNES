using System.Buffers.Binary;
using System.Text;

namespace NESCore.SaveState;

/// <summary>
/// Little-endian binary reader over an immutable buffer. Mirrors <see cref="StateWriter"/>.
/// Any read past the end of the buffer throws <see cref="SaveStateCorruptedException"/>,
/// so a truncated or mismatched file fails loudly instead of silently restoring garbage.
/// </summary>
public sealed class StateReader
{
    private readonly byte[] _data;
    private int _position;

    public StateReader(ReadOnlySpan<byte> data) => _data = data.ToArray();

    public int Position => _position;
    public bool AtEnd => _position >= _data.Length;

    public byte ReadByte()
    {
        Ensure(1);
        return _data[_position++];
    }

    public bool ReadBool() => ReadByte() != 0;

    public ushort ReadUShort()
    {
        Ensure(2);
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(_position, 2));
        _position += 2;
        return value;
    }

    public uint ReadUInt()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public int ReadInt()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public double ReadDouble()
    {
        Ensure(8);
        var value = BinaryPrimitives.ReadDoubleLittleEndian(_data.AsSpan(_position, 8));
        _position += 8;
        return value;
    }

    public ulong ReadULong()
    {
        Ensure(8);
        var value = BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(_position, 8));
        _position += 8;
        return value;
    }

    public float ReadFloat()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadSingleLittleEndian(_data.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public byte[] ReadBytes(int count)
    {
        Ensure(count);
        var result = new byte[count];
        Array.Copy(_data, _position, result, 0, count);
        _position += count;
        return result;
    }

    public string ReadString()
    {
        var length = (int)ReadUInt();
        return Encoding.UTF8.GetString(ReadBytes(length));
    }

    private void Ensure(int count)
    {
        if (_position + count > _data.Length)
            throw new SaveStateCorruptedException(
                $"Save state truncated: needed {count} byte(s) at offset {_position}, only {_data.Length - _position} available.");
    }
}
