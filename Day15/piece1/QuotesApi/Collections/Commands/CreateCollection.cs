using MediatR;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Collections.Commands;

/// <summary>The owner is the validated caller identity resolved by the endpoint, never a request field.</summary>
public sealed record CreateCollectionCommand(string? Name, QuoteOwner Owner) : IRequest<CollectionCommandResult>;

public sealed class CreateCollectionHandler : IRequestHandler<CreateCollectionCommand, CollectionCommandResult>
{
    private readonly ICollectionRepository _repository;

    public CreateCollectionHandler(ICollectionRepository repository) => _repository = repository;

    public async Task<CollectionCommandResult> Handle(CreateCollectionCommand command, CancellationToken ct)
    {
        try
        {
            // The aggregate validates the name (3-80 characters).
            var collection = new Collection(command.Name!, command.Owner);

            await _repository.AddAsync(collection, ct);

            return new CollectionCommandResult(CollectionCommandStatus.Success, collection);
        }
        catch (ArgumentException ex)
        {
            return new CollectionCommandResult(CollectionCommandStatus.Invalid, Detail: ex.Message);
        }
    }
}
