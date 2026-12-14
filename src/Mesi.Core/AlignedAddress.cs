namespace MESI_Simulator;

/// <summary>The address of the first byte of a cache line. Create one with <see cref="CacheGeometry.Align"/>.</summary>
public readonly record struct AlignedAddress(uint Value)
{
    public override string ToString() => $"0x{Value:x4}";
}
