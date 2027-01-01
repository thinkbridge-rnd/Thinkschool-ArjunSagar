namespace QuotesApi.Collections;

public enum CollectionCommandStatus
{
    Success,
    CollectionNotFound,
    Forbidden,
    QuoteNotFound,

    /// <summary>A domain rule rejected the command. <see cref="CollectionCommandResult.Detail"/> carries the rule's message.</summary>
    Invalid
}

/// <summary>
/// Outcome of a collection command. Handlers know nothing about HTTP; the endpoint maps the status
/// to a status code. <see cref="Collection"/> is set on success when the command has a result to return.
/// </summary>
public sealed record CollectionCommandResult(
    CollectionCommandStatus Status,
    Models.Collection? Collection = null,
    string? Detail = null);
