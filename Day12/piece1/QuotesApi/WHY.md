# Why a rich domain model?

Earlier, the quote entity was just a class with public setters and no business logic of its own. The validation was done outside the entity, so if a developer forgot to call the validator, an invalid quote could still be created and saved in the database.

After refactoring, the entity handles its own validation. We made the constructor private and introduced a static create method which checks the author and text before creating a quote. It returns either a valid quote or domain errors. We also made the setters private so that the text cannot be modified once the quote is created.

Suppose we introduce a bulk import feature in the future and a developer creates a quote having 5000 characters without calling the validator. In the earlier anemic model, this would get stored in the database without any error. But with the rich model, the factory method would reject this input before creating the object itself.

We also implemented soft deletion instead of permanently deleting quotes from the db. The global query filter makes sure deleted quotes are not returned in normal queries.

Having the business rules inside the entity makes the code easier to maintain and also makes testing these rules much simpler without involving the db or api.