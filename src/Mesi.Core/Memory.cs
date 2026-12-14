using System.Buffers.Binary;

namespace MESI_Simulator;

/// <summary>Main memory. It has no coherence state: it is simply stale while some cache holds a line in Modified.</summary>
public sealed class Memory
{
    private readonly byte[] _bytes;
    private readonly int _lineSize;

    public Memory(int size, int lineSize)
    {
        if (size <= 0 || size % lineSize != 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "Memory size must be a positive multiple of the line size.");
        _bytes = new byte[size];
        _lineSize = lineSize;
    }

    public int Size => _bytes.Length;

    /// <summary>Reads memory directly, bypassing the caches. For display and tests; the CPUs never do this.</summary>
    public byte[] Peek(MemoryAddress address, int length)
    {
        CheckRange(address.Value, length);
        return _bytes.AsSpan((int)address.Value, length).ToArray();
    }

    public int PeekInt32(MemoryAddress address) => BinaryPrimitives.ReadInt32LittleEndian(Peek(address, sizeof(int)));

    internal byte[] ReadLine(AlignedAddress line)
    {
        CheckRange(line.Value, _lineSize);
        return _bytes.AsSpan((int)line.Value, _lineSize).ToArray();
    }

    internal void WriteLine(AlignedAddress line, ReadOnlySpan<byte> data)
    {
        CheckRange(line.Value, _lineSize);
        data.CopyTo(_bytes.AsSpan((int)line.Value, _lineSize));
    }

    private void CheckRange(uint address, int length)
    {
        if (length < 0 || address + (ulong)length > (ulong)_bytes.Length)
            throw new ArgumentOutOfRangeException(nameof(address), $"0x{address:x4}+{length} is outside memory (size {_bytes.Length}).");
    }
}
