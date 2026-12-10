using QuotesApi.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        // Framework-detected client errors (e.g. a query value that cannot be bound to an int) keep their
        // own 4xx status. Only the generic status text is returned, never the exception message.
        if (context.Exception is BadHttpRequestException bad)
        {
            context.HttpContext.Response.StatusCode = bad.StatusCode;
            context.ProblemDetails.Status = bad.StatusCode;
            context.ProblemDetails.Title = "Bad Request";
            context.ProblemDetails.Detail = null;
        }
    });

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

await app.ApplyMigrationsAsync();
await app.SeedDevUserAsync();

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();

public partial class Program { }
