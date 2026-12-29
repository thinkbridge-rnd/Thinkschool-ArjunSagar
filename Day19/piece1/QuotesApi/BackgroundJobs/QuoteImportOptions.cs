using System.ComponentModel.DataAnnotations;

namespace QuotesApi.BackgroundJobs;

public sealed class QuoteImportOptions
{
    public const string SectionName = "QuoteImport";

    /// <summary>Jobs that may wait in memory. The job being processed is not counted.</summary>
    [Range(1, 1000)]
    public int QueueCapacity { get; init; } = 20;

    /// <summary>Artificial delay per job, only for demonstrating slow work locally. Off by default.</summary>
    [Range(0, 60_000)]
    public int SimulatedWorkMs { get; init; }
}
