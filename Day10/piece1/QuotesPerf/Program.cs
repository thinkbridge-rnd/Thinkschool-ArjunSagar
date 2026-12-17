using System.Globalization;
using QuotesPerf;

// Digit grouping must not depend on the machine locale.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// Order matters: the guard runs first, so nothing below can reach a database that is not the local QuotesPerformance one.
try
{
    var target = LocalTarget.FromEnvironment();
    Console.WriteLine($"target: {target.Display} (local-only guard passed)");

    await PerfDatabase.EnsureAsync(target);

    TrackingDemo.Run(PerfDatabase.Options(target));
    Console.WriteLine();
    Console.WriteLine("dataset re-validated after the demonstrations:");
    await PerfDatabase.ValidateAsync(target);

    TrackingBenchmark.Run(PerfDatabase.Options(target));

    Console.WriteLine();
    Console.WriteLine("dataset re-validated after the benchmark:");
    await PerfDatabase.ValidateAsync(target);
    Console.WriteLine("RESULT: OK");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"RESULT: FAILED ({ex.GetType().Name}): {ex.Message}");
    return 1;
}
