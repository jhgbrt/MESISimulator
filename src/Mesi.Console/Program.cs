using MESI_Simulator;
using MESI_Simulator.Scenarios;

// Runs every scenario of the catalogue, prints its trace and checks its expectations.
// Exit code 0 means every scenario behaved as the tutorial says it does.
var filter = args.FirstOrDefault();
var failures = 0;

foreach (var scenario in Catalog.All.Where(s => filter is null || s.Id == filter))
{
    Console.WriteLine();
    Console.WriteLine(new string('=', scenario.Title.Length + scenario.Id.Length + 3));
    Console.WriteLine($"{scenario.Title} ({scenario.Id})");
    Console.WriteLine(new string('=', scenario.Title.Length + scenario.Id.Length + 3));
    Console.WriteLine(scenario.Summary);
    Console.WriteLine();

    var session = new ScenarioSession(scenario);
    session.RunToEnd();
    foreach (var e in session.MainTrace)
        Console.WriteLine(e is StepStarted ? e.ToString() : $"    {e}");

    if (session.Error is { } error)
    {
        Console.WriteLine($"ERROR: {error}");
        failures++;
        continue;
    }

    foreach (var result in session.CheckExpectations())
    {
        Console.WriteLine($"{(result.Passed ? "ok  " : "FAIL")} {result.Expectation.Description}{(result.Passed ? "" : $" (actual: {result.Actual})")}");
        if (!result.Passed) failures++;
    }
}

Console.WriteLine();
Console.WriteLine(failures == 0 ? "ALL SCENARIOS BEHAVED AS EXPECTED" : $"{failures} EXPECTATION(S) FAILED");
return failures == 0 ? 0 : 1;
