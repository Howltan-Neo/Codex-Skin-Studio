using CodexDreamSkin.Manager;

internal static class StudioUsageTests
{
  internal static void Run()
  {
    const long second = TimeSpan.TicksPerSecond;
    StudioUsageProcess Manager(long cpu = 5 * second) => new(10, 1, 100, cpu, 1000);
    StudioUsageProcess Host(long cpu = 2 * second) => new(20, 10, 110, cpu, 2000);
    var root = new StudioUsageRoot(20, 110);
    var candidates = new[]
    {
      Manager(), Host(),
      new StudioUsageProcess(30, 20, 120, second, 3000),
      new StudioUsageProcess(60, 30, 130, second, 6000),
      new StudioUsageProcess(40, 10, 120, second, 4000), // Other direct child, not a scene host.
      new StudioUsageProcess(50, 20, 99, second, 5000), // Existed before the claimed parent.
      new StudioUsageProcess(70, 30, 110, second, 7000), // Existed before its parent.
      new StudioUsageProcess(80, 81, 140, second, 8000),
      new StudioUsageProcess(81, 80, 140, second, 8100), // Unrelated cycle.
    };
    var owned = StudioUsage.SelectOwned(10, [root], candidates);
    Check(owned.Select(item => item.Id).Order().SequenceEqual([10, 20, 30, 60]),
      "only the identified host and descendants are included");
    Check(StudioUsage.SelectOwned(10, [new StudioUsageRoot(20, 111)], candidates)
      .Select(item => item.Id).SequenceEqual([10]), "a reused root PID is rejected");
    Check(StudioUsage.SelectOwned(10, [new StudioUsageRoot(40, 120)], candidates).Count == 2,
      "only an explicitly supplied direct child can be a root");
    Check(StudioUsage.SelectOwned(10, [new StudioUsageRoot(30, 120)], candidates).Count == 1,
      "a non-direct child cannot be promoted to a root");
    Check(StudioUsage.SelectOwned(999, [root], candidates).Count == 0,
      "an unverifiable manager rejects the whole tree");

    var first = StudioUsage.Calculate(owned, null, 0, 100, 4);
    Check(first.CpuPercent is null && first.WorkingSetBytes == 12_000 && first.ProcessCount == 4,
      "first sample has memory and no CPU delta");
    var previous = owned.ToDictionary(item => item.Id);
    var now = new[]
    {
      Manager(6 * second), Host(5 * second),
      new StudioUsageProcess(30, 20, 121, 60 * second, 3500), // Same PID, new process.
      new StudioUsageProcess(61, 20, 140, second, 500), // Newly started.
    };
    var sample = StudioUsage.Calculate(now, previous, 200, 100, 4);
    Check(sample.CpuPercent is { } cpu && Math.Abs(cpu - 50) < .001 &&
      sample.WorkingSetBytes == 7000 && sample.ProcessCount == 4,
      "CPU uses only matching process identities and reports whole-machine percentage");
    Check(StudioUsage.Calculate(now, previous, 1, 100, 1).CpuPercent == 100,
      "CPU remains within whole-machine range");
    Check(StudioUsage.Calculate(now, previous, 0, 100, 1).CpuPercent is null,
      "zero elapsed time does not create a misleading value");
    Check(StudioUsage.Calculate([], previous, 200, 100, 4).CpuPercent is null,
      "an unavailable manager does not report idle CPU");

    // This smoke sample observes only the test process. The caller owns test
    // execution and no artificial process, app data, or watcher is opened.
    var usage = new StudioUsage();
    var live = usage.Read();
    Check(live.CpuPercent is null && live.ProcessCount == 1 && live.WorkingSetBytes > 0,
      "the running test process can be sampled without a scene root");
    var secondSample = usage.Read();
    Check(secondSample.ProcessCount == 1 && secondSample.CpuPercent is >= 0 and <= 100,
      "the running test process yields a bounded follow-up CPU sample");
    Console.WriteLine("PASS Studio usage ownership, PID reuse, CPU normalization and self sampling");
  }

  private static void Check(bool condition, string message)
  {
    if (!condition) throw new InvalidOperationException(message);
  }
}
