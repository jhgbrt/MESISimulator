namespace MESI_Simulator.Programs;

/// <summary>A source operand: a register or a constant.</summary>
public readonly record struct Operand(Register? Register, int Value)
{
    public static Operand Of(Register register) => new(register, 0);

    public static Operand Of(int value) => new(null, value);

    public int Evaluate(Processor processor) => Register is { } r ? processor.GetRegisterValue(r) : Value;

    public override string ToString() => Register is { } r ? r.ToString().ToLowerInvariant() : Value.ToString();
}

/// <summary>One instruction of a CPU program. <see cref="SourceLine"/> is the 1-based line it came from.</summary>
public abstract record Instruction(int SourceLine)
{
    /// <summary>True when the instruction needs a turn from the scheduler (it touches memory or the buffers).</summary>
    public abstract bool IsMemoryOperation { get; }
}

/// <summary><c>ld r, [address]</c></summary>
public sealed record LoadInstruction(int SourceLine, Register Destination, MemoryAddress Address) : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => true;
}

/// <summary><c>st r|constant, [address]</c></summary>
public sealed record StoreInstruction(int SourceLine, Operand Source, MemoryAddress Address) : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => true;
}

/// <summary><c>fence</c>, <c>fence store</c>, <c>fence load</c></summary>
public sealed record FenceInstruction(int SourceLine, FenceKind Kind) : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => true;
}

/// <summary><c>mov r, r|constant</c></summary>
public sealed record MoveInstruction(int SourceLine, Register Destination, Operand Source) : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => false;
}

/// <summary><c>add r, r|constant, r|constant</c></summary>
public sealed record AddInstruction(int SourceLine, Register Destination, Operand Left, Operand Right) : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => false;
}

public enum BranchCondition
{
    Always,
    Equal,
    NotEqual,
}

/// <summary><c>jmp label</c>, <c>beq r, r|constant, label</c>, <c>bne r, r|constant, label</c></summary>
public sealed record BranchInstruction(int SourceLine, BranchCondition Condition, Register? Register, Operand Compare, string Label, int Target)
    : Instruction(SourceLine)
{
    public override bool IsMemoryOperation => false;

    public bool IsTaken(Processor processor) => Condition switch
    {
        BranchCondition.Always => true,
        BranchCondition.Equal => processor.GetRegisterValue(Register!.Value) == Compare.Evaluate(processor),
        _ => processor.GetRegisterValue(Register!.Value) != Compare.Evaluate(processor),
    };
}
