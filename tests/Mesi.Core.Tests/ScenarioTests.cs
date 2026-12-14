using MESI_Simulator;
using MESI_Simulator.Scenarios;
using NUnit.Framework;

namespace Mesi.Core.Tests;

/// <summary>Every claim the tutorial makes through a scenario is checked here.</summary>
[TestFixture]
public class ScenarioTests
{
    private static IEnumerable<TestCaseData> AllScenarios() =>
        Catalog.All.Select(s => new TestCaseData(s.Id).SetName($"Scenario {s.Id}"));

    private static IEnumerable<TestCaseData> ScheduleIndependentScenarios() =>
        Catalog.All.Where(s => s.ScheduleIndependent).Select(s => new TestCaseData(s.Id).SetName($"Scenario {s.Id} on random schedules"));

    [TestCaseSource(nameof(AllScenarios))]
    public void BehavesAsDescribed(string id)
    {
        var session = new ScenarioSession(Catalog.Find(id)!);

        session.RunToEnd();

        Assert.That(session.Error, Is.Null);
        Assert.That(session.IsFinished, Is.True);
        Assert.That(session.CheckExpectations().Where(r => !r.Passed).Select(r => $"{r.Expectation.Description} (actual {r.Actual})"), Is.Empty);
    }

    [TestCaseSource(nameof(ScheduleIndependentScenarios))]
    public void HoldsOnAnySchedule(string id)
    {
        var scenario = Catalog.Find(id)!;
        for (var seed = 0; seed < 50; seed++)
        {
            var session = new ScenarioSession(scenario, () => new RandomScheduler(seed));
            session.RunToEnd();

            Assert.That(session.Error, Is.Null, $"seed {seed}");
            Assert.That(session.CheckExpectations().Where(r => !r.Passed).Select(r => r.Expectation.Description), Is.Empty, $"seed {seed}");
        }
    }

    [Test]
    public void IdsAreUnique() =>
        Assert.That(Catalog.All.Select(s => s.Id).Append(Catalog.Playground.Id), Is.Unique);

    [Test]
    public void ForcedSchedulesAreUsedInFull()
    {
        foreach (var scenario in Catalog.All.Where(s => s.Schedule.Count > 0))
        {
            var session = new ScenarioSession(scenario);
            for (var i = 0; i < scenario.Schedule.Count; i++)
            {
                Assert.That(session.ScriptedNext, Is.EqualTo(scenario.Schedule[i]), $"{scenario.Id} step {i + 1}");
                session.Step();
            }
        }
    }
}

[TestFixture]
public class ScenarioSessionTests
{
    [Test]
    public void StepBackRestoresTheExactState()
    {
        var session = new ScenarioSession(Catalog.Wikipedia);
        for (var i = 0; i < 4; i++) session.Step();
        var traceAfterFour = string.Join("\n", session.Simulator.Trace);
        session.Step();

        session.StepBack();

        Assert.That(string.Join("\n", session.Simulator.Trace), Is.EqualTo(traceAfterFour));
        Assert.That(session.History, Has.Count.EqualTo(4));
    }

    [Test]
    public void StepBackWithARandomSchedulerContinuesTheSameRun()
    {
        var straight = new ScenarioSession(Catalog.StoreBufferingFenced, () => new RandomScheduler(3));
        straight.RunToEnd();

        var session = new ScenarioSession(Catalog.StoreBufferingFenced, () => new RandomScheduler(3));
        for (var i = 0; i < 5; i++) session.Step();
        session.StepBack();
        session.StepBack();
        session.RunToEnd();

        Assert.That(session.History, Is.EqualTo(straight.History));
    }

    [Test]
    public void StepBackThenStepFollowsTheScheduleAgain()
    {
        var session = new ScenarioSession(Catalog.Wikipedia);
        session.Step();
        session.Step();
        session.StepBack();

        session.RunToEnd();

        Assert.That(session.AllExpectationsMet, Is.True);
    }

    [Test]
    public void ResetStartsOver()
    {
        var session = new ScenarioSession(Catalog.Wikipedia);
        session.RunToEnd();

        session.Reset();

        Assert.That(session.History, Is.Empty);
        Assert.That(session.MainTrace, Is.Empty);
        Assert.That(session.Simulator.Processors.Select(p => p.Cache.StateOf(0x40)), Is.All.EqualTo(MesiState.Invalid));
    }

    [Test]
    public void ProgramErrorsAreReportedNotThrown()
    {
        var session = new ScenarioSession(new Scenario
        {
            Id = "bad", Title = "bad", Summary = "", Programs = ["ld a, [0x40]", "ld q, [0x40]"],
        });

        Assert.That(session.Error, Does.StartWith("CPU 1 program: line 1:"));
        Assert.That(session.CanStep, Is.False);
    }

    [Test]
    public void RuntimeErrorsAreReported_AndStepBackRecovers()
    {
        var session = new ScenarioSession(new Scenario
        {
            Id = "oob", Title = "oob", Summary = "", Options = new() { MemorySize = 256 },
            Programs = ["ld a, [0x40]\nld a, [0x400]"],
        });

        session.Step();
        session.Step();

        Assert.That(session.Error, Does.Contain("outside memory"));
        Assert.That(session.StepBack(), Is.True);
        Assert.That(session.Error, Is.Null);
        Assert.That(session.Simulator.Processors[0].Cache.StateOf(0x40), Is.EqualTo(MesiState.Exclusive));
    }

    [Test]
    public void SpinningForeverIsReported()
    {
        var session = new ScenarioSession(new Scenario
        {
            Id = "spin", Title = "spin", Summary = "", Programs = ["w: ld a, [0x40]\nbeq a, 0, w"],
        });

        session.RunToEnd(maxSteps: 50);

        Assert.That(session.Error, Does.Contain("Still running"));
    }

    [Test]
    public void PlaygroundActionsRunAndCanBeUndone()
    {
        var session = new ScenarioSession(Catalog.Playground);

        Assert.That(session.Do(0, "st 5, [x]"), Is.True);
        Assert.That(session.Do(1, "ld a, [x]"), Is.True);
        Assert.That(session.Simulator.Processors[1].GetRegisterValue(Register.A), Is.EqualTo(5));
        Assert.That(session.Simulator.Processors.Select(p => p.Cache.StateOf(0x40).Letter()), Is.EqualTo("SSI"));

        session.StepBack();

        Assert.That(session.Simulator.Processors.Select(p => p.Cache.StateOf(0x40).Letter()), Is.EqualTo("MII"));
    }

    [Test]
    public void ManualStepsOverrideTheScheduler()
    {
        var session = new ScenarioSession(Catalog.StoreBufferingFenced);

        session.Step(Actor.Program(1));

        Assert.That(session.History, Is.EqualTo(new[] { new StepAction(Actor.Program(1)) }));
        Assert.That(session.Simulator.Processors[1].StoreBuffer, Has.Count.EqualTo(1));
    }
}
