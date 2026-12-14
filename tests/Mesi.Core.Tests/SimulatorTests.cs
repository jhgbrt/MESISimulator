using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

[TestFixture]
public class SimulatorTests
{
    [Test]
    public void FreshMemoryReadsZero()
    {
        var sim = new Simulator();

        Assert.That(sim.ReadValue(0, 0), Is.EqualTo(0));
    }

    [Test]
    public void Registers()
    {
        var sim = new Simulator();
        var p = sim.Processors[0];

        p.SetRegisterValue(Register.A, 1234);
        p.SetRegisterValue(Register.B, 1);
        p.Add(Register.A, Register.B, Register.C);

        Assert.That(p.GetRegisterValue(Register.C), Is.EqualTo(1235));
    }

    [Test]
    public void BEqualsAPlusOne()
    {
        var sim = new Simulator();
        MemoryAddress a = 0xAA, b = 0xBB;

        sim.Run(async p =>
        {
            p.SetRegisterValue(Register.A, 1);
            await p.Store(Register.A, a);
            p.SetRegisterValue(Register.B, 1);
            p.Add(Register.A, Register.B, Register.C);
            await p.Store(Register.C, b);
        });

        Assert.That(sim.ReadValue(1, a), Is.EqualTo(1));
        Assert.That(sim.ReadValue(1, b), Is.EqualTo(2));
    }

    [Test]
    public void SimulatorsAreIndependent()
    {
        var first = new Simulator();
        var second = new Simulator();

        first.Write(0, 0x10, 1);

        Assert.That(second.ReadValue(0, 0x10), Is.EqualTo(0));
        Assert.That(first.ReadValue(0, 0x10), Is.EqualTo(1));
    }

    [Test]
    public void SpinLoopFinishes_BecauseTheSchedulerInterleaves()
    {
        var sim = new Simulator();
        MemoryAddress flag = 0x20;
        var spins = 0;

        sim.Run(
            async p =>
            {
                do { await p.Load(flag, Register.A); spins++; }
                while (p.GetRegisterValue(Register.A) == 0);
            },
            async p =>
            {
                p.SetRegisterValue(Register.A, 1);
                await p.Store(Register.A, flag);
            });

        Assert.That(spins, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void EachStepRunsOneMemoryOperation()
    {
        var sim = new Simulator();
        sim.Start(async p =>
        {
            await p.Load(0x00, Register.A);
            await p.Load(0x10, Register.A);
        });

        Assert.That(sim.RunnableActors(), Is.EqualTo(new[] { Actor.Program(0) }));
        sim.Step(Actor.Program(0));
        Assert.That(sim.State(0, 0x00), Is.EqualTo(MesiState.Exclusive));
        Assert.That(sim.State(0, 0x10), Is.EqualTo(MesiState.Invalid));
        sim.Step(Actor.Program(0));
        Assert.That(sim.IsFinished, Is.True);
    }

    [Test]
    public void SpinningForever_IsReported()
    {
        var sim = new Simulator();

        Assert.That(
            () => sim.Run(async p => { while (true) await p.Load(0, Register.A); }),
            Throws.InvalidOperationException.With.Message.Contains("Not finished"));
    }

    [Test]
    public void UsingAnotherCpusProcessor_IsRejected()
    {
        var sim = new Simulator();

        Assert.That(
            () => sim.Run(0, _ => sim.Processors[1].Load(0, Register.A)),
            Throws.InvalidOperationException);
    }

    [Test]
    public void AwaitingSomethingElse_IsRejected()
    {
        var sim = new Simulator();

        Assert.That(
            () => sim.Run(0, async _ => await Task.Delay(10)),
            Throws.InvalidOperationException.With.Message.Contains("awaited something other"));
    }

    [Test]
    public void SteppingAnActorThatCannotRun_IsRejected()
    {
        var sim = new Simulator();

        Assert.That(() => sim.Step(Actor.Program(0)), Throws.InvalidOperationException);
    }

    [Test]
    public void RoundRobin_AlternatesBetweenPrograms()
    {
        var sim = new Simulator();
        var order = new List<int>();
        sim.Run(
            async p => { for (var i = 0; i < 3; i++) { await p.Load(0x00, Register.A); order.Add(0); } },
            async p => { for (var i = 0; i < 3; i++) { await p.Load(0x10, Register.A); order.Add(1); } });

        Assert.That(order, Is.EqualTo(new[] { 0, 1, 0, 1, 0, 1 }));
    }
}
