namespace MESI_Simulator;

/// <summary>One slot of a cache: which line it holds (the tag), its MESI state and its bytes.</summary>
public sealed class CacheLine
{
    internal CacheLine(int lineSize) => Data = new byte[lineSize];

    public AlignedAddress Tag { get; internal set; }

    public MesiState State { get; internal set; }

    public ReadOnlyMemory<byte> Contents => Data;

    internal byte[] Data { get; }

    public override string ToString() => $"{Tag} {State.Letter()} {Convert.ToHexString(Data)}";
}
