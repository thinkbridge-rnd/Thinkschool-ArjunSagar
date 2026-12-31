using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using QuotesApi.Authorization;
using QuotesApi.Repositories;

namespace QuotesApi.Collections.Commands;

public sealed record RemoveCollectionItemCommand(int CollectionId, int QuoteId, ClaimsPrincipal User)
    : IRequest<CollectionCommandResult>;

public sealed class RemoveCollectionItemHandler : IRequestHandler<RemoveCollectionItemCommand, CollectionCommandResult>
{
    private readonly ICollectionRepository _repository;
    private readonly IAuthorizationService _authorization;

    public RemoveCollectionItemHandler(ICollectionRepository repository, IAuthorizationService authorization)
    {
        _repository = repository;
        _authorization = authorization;
    }

    public async Task<CollectionCommandResult> Handle(RemoveCollectionItemCommand command, CancellationToken ct)
    {
        var collection = await _repository.GetByIdAsync(command.CollectionId, ct);

        if (collection is null)
            return new CollectionCommandResult(CollectionCommandStatus.CollectionNotFound);

        var ownership = await _authorization.AuthorizeAsync(command.User, collection, Policies.CanModifyOwnCollection);

        if (!ownership.Succeeded)
            return new CollectionCommandResult(CollectionCommandStatus.Forbidden);

        try
        {
            collection.RemoveItem(command.QuoteId);

            await _repository.UpdateAsync(collection, ct);

            return new CollectionCommandResult(CollectionCommandStatus.Success);
        }
        catch (InvalidOperationException ex)
        {
            return new CollectionCommandResult(CollectionCommandStatus.Invalid, Detail: ex.Message);
        }
    }
}
