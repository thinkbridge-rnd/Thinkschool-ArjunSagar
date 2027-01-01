using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using QuotesApi.Authorization;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Collections.Commands;

public sealed record AddCollectionItemCommand(int CollectionId, int QuoteId, ClaimsPrincipal User)
    : IRequest<CollectionCommandResult>;

public sealed class AddCollectionItemHandler : IRequestHandler<AddCollectionItemCommand, CollectionCommandResult>
{
    private readonly ICollectionRepository _repository;
    private readonly IQuoteRepository _quoteRepository;
    private readonly IAuthorizationService _authorization;
    private readonly IClock _clock;

    public AddCollectionItemHandler(
        ICollectionRepository repository,
        IQuoteRepository quoteRepository,
        IAuthorizationService authorization,
        IClock clock)
    {
        _repository = repository;
        _quoteRepository = quoteRepository;
        _authorization = authorization;
        _clock = clock;
    }

    public async Task<CollectionCommandResult> Handle(AddCollectionItemCommand command, CancellationToken ct)
    {
        var collection = await _repository.GetByIdAsync(command.CollectionId, ct);

        if (collection is null)
            return new CollectionCommandResult(CollectionCommandStatus.CollectionNotFound);

        var ownership = await _authorization.AuthorizeAsync(command.User, collection, Policies.CanModifyOwnCollection);

        if (!ownership.Succeeded)
            return new CollectionCommandResult(CollectionCommandStatus.Forbidden);

        var quote = await _quoteRepository.GetByIdAsync(command.QuoteId, ct);

        if (quote is null)
            return new CollectionCommandResult(CollectionCommandStatus.QuoteNotFound, Detail: "Quote does not exist.");

        try
        {
            collection.AddItem(command.QuoteId, _clock.UtcNow.UtcDateTime);

            await _repository.UpdateAsync(collection, ct);

            return new CollectionCommandResult(CollectionCommandStatus.Success, collection);
        }
        catch (InvalidOperationException ex)
        {
            return new CollectionCommandResult(CollectionCommandStatus.Invalid, Detail: ex.Message);
        }
    }
}
