namespace MESI_Simulator.Programs;

/// <summary>
/// Runs an <see cref="AssembledProgram"/> on a processor. Register instructions and branches run
/// immediately; each memory instruction waits for a scheduler turn. Between turns,
/// <see cref="ProgramCounter"/> points at the next memory instruction, which is what the UI highlights.
/// </summary>
public sealed class ProgramExecution(AssembledProgram program)
{
    /// <summary>Register-only instructions allowed in a row before the program is considered stuck.</summary>
    public const int MaxLocalInstructions = 10_000;

    public AssembledProgram Program { get; } = program;

    /// <summary>Index of the next instruction to execute.</summary>
    public int ProgramCounter { get; private set; }

    public bool IsHalted => ProgramCounter >= Program.Instructions.Count;

    public Instruction? Next => IsHalted ? null : Program.Instructions[ProgramCounter];

    public int InstructionsExecuted { get; private set; }

    public async Task Run(Processor processor)
    {
        var local = 0;
        while (!IsHalted)
        {
            var instruction = Program.Instructions[ProgramCounter];
            if (instruction.IsMemoryOperation)
            {
                local = 0;
                await Execute(processor, instruction);
                ProgramCounter++;
            }
            else
            {
                if (++local > MaxLocalInstructions)
                    throw new InvalidOperationException(
                        $"CPU {processor.Id} ran {MaxLocalInstructions} instructions without touching memory (line {instruction.SourceLine}); is it looping forever?");
                ProgramCounter = ExecuteLocal(processor, instruction);
            }
            InstructionsExecuted++;
            SkipToNextMemoryOperation(processor, ref local);
        }
    }

    /// <summary>
    /// Runs register instructions until the next memory instruction, so that between turns the program
    /// counter always shows the operation that will run on the processor's next turn.
    /// </summary>
    private void SkipToNextMemoryOperation(Processor processor, ref int local)
    {
        while (!IsHalted && !Program.Instructions[ProgramCounter].IsMemoryOperation)
        {
            if (++local > MaxLocalInstructions)
                throw new InvalidOperationException(
                    $"CPU {processor.Id} ran {MaxLocalInstructions} instructions without touching memory (line {Program.Instructions[ProgramCounter].SourceLine}); is it looping forever?");
            ProgramCounter = ExecuteLocal(processor, Program.Instructions[ProgramCounter]);
            InstructionsExecuted++;
        }
    }

    private static Task Execute(Processor processor, Instruction instruction) => instruction switch
    {
        LoadInstruction load => processor.Load(load.Address, load.Destination),
        StoreInstruction { Source.Register: { } register } store => processor.Store(register, store.Address),
        StoreInstruction store => processor.StoreValue(store.Source.Value, store.Address),
        FenceInstruction fence => processor.Fence(fence.Kind),
        _ => throw new InvalidOperationException($"{instruction} is not a memory instruction."),
    };

    private int ExecuteLocal(Processor processor, Instruction instruction)
    {
        switch (instruction)
        {
            case MoveInstruction move:
                processor.SetRegisterValue(move.Destination, move.Source.Evaluate(processor));
                return ProgramCounter + 1;
            case AddInstruction add:
                processor.SetRegisterValue(add.Destination, unchecked(add.Left.Evaluate(processor) + add.Right.Evaluate(processor)));
                return ProgramCounter + 1;
            case BranchInstruction branch:
                return branch.IsTaken(processor) ? branch.Target : ProgramCounter + 1;
            default:
                throw new InvalidOperationException($"{instruction} is not a register instruction.");
        }
    }
}
