using System.Numerics;

namespace MESI_Simulator;

/// <summary>
/// Shape of a direct-mapped cache. Both sizes must be powers of two, so an address splits into
/// tag, index and offset bits.
/// </summary>
public sealed record CacheGeometry
{
    public CacheGeometry(int lineSize, int numberOfLines)
    {
        if (lineSize < 1 || !BitOperations.IsPow2(lineSize))
            throw new ArgumentOutOfRangeException(nameof(lineSize), lineSize, "The line size must be a power of two.");
        if (numberOfLines < 1 || !BitOperations.IsPow2(numberOfLines))
            throw new ArgumentOutOfRangeException(nameof(numberOfLines), numberOfLines, "The number of lines must be a power of two.");
        LineSize = lineSize;
        NumberOfLines = numberOfLines;
    }

    public int LineSize { get; }

    public int NumberOfLines { get; }

    /// <summary>The line that holds <paramref name="address"/>.</summary>
    public AlignedAddress Align(MemoryAddress address) => new(address.Value & ~(uint)(LineSize - 1));

    /// <summary>Position of <paramref name="address"/> inside its line.</summary>
    public int OffsetOf(MemoryAddress address) => (int)(address.Value & (uint)(LineSize - 1));

    /// <summary>The cache slot a line maps to.</summary>
    public int IndexOf(AlignedAddress line) => (int)(line.Value / (uint)LineSize & (uint)(NumberOfLines - 1));

    /// <summary>
    /// Splits the range [<paramref name="address"/>, <paramref name="address"/> + <paramref name="length"/>)
    /// into pieces that each lie within one line.
    /// </summary>
    public IEnumerable<(MemoryAddress Address, int Start, int Length)> SplitByLine(MemoryAddress address, int length)
    {
        var start = 0;
        while (start < length)
        {
            var current = address.Offset(start);
            var chunk = Math.Min(length - start, LineSize - OffsetOf(current));
            yield return (current, start, chunk);
            start += chunk;
        }
    }
}
