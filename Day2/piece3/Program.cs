using QuotesApi.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

await app.ApplyMigrationsAsync();

app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();

public partial class Program { }
