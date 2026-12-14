using MESI_Simulator;
using MESI_Simulator.Programs;
using NUnit.Framework;

namespace Mesi.Core.Tests;

[TestFixture]
public class AssemblerTests
{
    private static readonly Dictionary<string, uint> Symbols = new() { ["x"] = 0x40 };

    [Test]
    public void ParsesEveryInstruction()
    {
        var program = Assembler.Assemble("""
            ; comment
            start:  ld a, [0x40]   # another comment
                    st b, [x+4]
                    st 7, [x]
                    mov c, -3
                    add d, c, 10
                    fence
                    fence store
                    fence load
                    beq a, 0, start
                    bne a, b, end
                    jmp start
            end:
            """, Symbols);

        Assert.That(program.Instructions, Is.EqualTo(new Instruction[]
        {
            new LoadInstruction(2, Register.A, 0x40),
            new StoreInstruction(3, Operand.Of(Register.B), 0x44),
            new StoreInstruction(4, Operand.Of(7), 0x40),
            new MoveInstruction(5, Register.C, Operand.Of(-3)),
            new AddInstruction(6, Register.D, Operand.Of(Register.C), Operand.Of(10)),
            new FenceInstruction(7, FenceKind.Full),
            new FenceInstruction(8, FenceKind.Store),
            new FenceInstruction(9, FenceKind.Load),
            new BranchInstruction(10, BranchCondition.Equal, Register.A, Operand.Of(0), "start", 0),
            new BranchInstruction(11, BranchCondition.NotEqual, Register.A, Operand.Of(Register.B), "end", 11),
            new BranchInstruction(12, BranchCondition.Always, null, default, "start", 0),
        }));
    }

    [Test]
    public void ReportsEveryErrorWithItsLine()
    {
        var e = Assert.Throws<AssemblyException>(() => Assembler.Assemble("""
            ld a, [nowhere]
            ld e, [0x40]
            frob a
            jmp missing
            st a, 0x40
            dup:
            dup:
            """));

        Assert.That(e!.Errors.Select(x => x.Line), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 7 }));
        Assert.That(e.Errors[0].Message, Does.Contain("unknown symbol 'nowhere'"));
        Assert.That(e.Errors[1].Message, Does.Contain("not a register"));
        Assert.That(e.Errors[2].Message, Does.Contain("unknown instruction"));
        Assert.That(e.Errors[3].Message, Does.Contain("unknown label"));
        Assert.That(e.Errors[4].Message, Does.Contain("brackets"));
        Assert.That(e.Errors[5].Message, Does.Contain("defined twice"));
    }

    [Test]
    public void EmptySourceIsAnEmptyProgram() =>
        Assert.That(Assembler.Assemble("  \n; nothing\n").Instructions, Is.Empty);
}

[TestFixture]
public class ProgramExecutionTests
{
    private static ProgramExecution Run(Simulator sim, int cpu, string source)
    {
        var execution = new ProgramExecution(Assembler.Assemble(source, new Dictionary<string, uint> { ["x"] = 0x40 }));
        sim.Run(cpu, execution.Run);
        return execution;
    }

    [Test]
    public void ExecutesArithmeticBranchesAndMemory()
    {
        var sim = new Simulator();

        Run(sim, 0, """
                mov a, 0
                mov d, 5
            loop:
                add a, a, d
                add d, d, -1
                bne d, 0, loop
                st a, [x]
            """);

        Assert.That(sim.Memory.PeekInt32(0x40), Is.EqualTo(0), "the value is in CPU 0's cache, not yet in memory");
        Assert.That(sim.ReadValue(1, 0x40), Is.EqualTo(15));
    }

    [Test]
    public void ProgramCounterPointsAtTheNextMemoryOperationBetweenTurns()
    {
        var sim = new Simulator();
        var execution = new ProgramExecution(Assembler.Assemble("mov a, 1\nst a, [0x40]\nmov b, 2\nadd b, b, 1\nld c, [0x40]\nmov d, 9"));

        sim.Start(execution.Run);
        Assert.That(execution.ProgramCounter, Is.EqualTo(1));

        sim.Step(Actor.Program(0));
        Assert.That(execution.ProgramCounter, Is.EqualTo(4));
        Assert.That(sim.Processors[0].GetRegisterValue(Register.B), Is.EqualTo(3));

        sim.Step(Actor.Program(0));
        Assert.That(execution.IsHalted, Is.True);
        Assert.That(sim.Processors[0].GetRegisterValue(Register.D), Is.EqualTo(9));
    }

    [Test]
    public void LoopWithoutMemoryAccessIsReported()
    {
        var sim = new Simulator();

        Assert.That(() => Run(sim, 0, "spin: jmp spin"),
            Throws.InvalidOperationException.With.Message.Contains("without touching memory"));
    }
}
