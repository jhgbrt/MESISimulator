namespace MESI_Simulator;

/// <summary>A byte address in main memory.</summary>
public readonly record struct MemoryAddress(uint Value)
{
    public static implicit operator MemoryAddress(uint value) => new(value);

    public MemoryAddress Offset(int bytes) => new((uint)(Value + bytes));

    public override string ToString() => $"0x{Value:x4}";
}
