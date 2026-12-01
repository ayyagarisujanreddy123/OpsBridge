using OpsBridge;
using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var dbFile = builder.Configuration["OPSBRIDGE_DB_PATH"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "data", "opsbridge.sqlite");
builder.Services.AddSingleton(new CaseRepository(dbFile));
builder.Services.AddCors(options => options.AddPolicy("local-ui", policy => policy
    .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors("local-ui");

app.MapGet("/health", () => Results.Ok(new { status = "ok", storage = "sqlite" }));

var api = app.MapGroup("/api");
api.MapGet("/items", (CaseRepository store, string? status, string? priority, string? search) =>
    Results.Ok(store.List(status, priority, search)));
api.MapGet("/items/{id:guid}", (Guid id, CaseRepository store) =>
    store.Get(id) is { } item ? Results.Ok(item) : Results.NotFound(new { error = "Item not found." }));

api.MapPost("/items", (NewItemRequest input, CaseRepository store) =>
{
    if (!Workflow.TryValidate(input, out var error)) return Results.BadRequest(new { error });
    var result = store.Create(input);
    return result.Created
        ? Results.Created($"/api/items/{result.Item.Id}", result)
        : Results.Ok(result);
});

api.MapPatch("/items/{id:guid}/status", (Guid id, StatusRequest input, CaseRepository store) =>
{
    var result = store.ChangeStatus(id, input.Status, input.Reason);
    if (result.Updated) return Results.Ok(result.Item);
    return result.Error == "Work item not found."
        ? Results.NotFound(new { error = result.Error })
        : Results.Conflict(new { error = result.Error });
});
api.MapPatch("/items/{id:guid}/assign", (Guid id, AssignRequest input, CaseRepository store) =>
{
    var result = store.Assign(id, input.AssignedTo);
    if (result.Updated) return Results.Ok(result.Item);
    return result.Error == "Work item not found."
        ? Results.NotFound(new { error = result.Error })
        : Results.Conflict(new { error = result.Error });
});

api.MapGet("/items/{id:guid}/history", (Guid id, CaseRepository store) =>
    store.Get(id) is null ? Results.NotFound(new { error = "Item not found." }) : Results.Ok(store.History(id)));
api.MapGet("/audit", (CaseRepository store) => Results.Ok(store.Audit()));
api.MapGet("/metrics", (CaseRepository store) => Results.Ok(store.Metrics()));

// Import endpoint is protected independently from local demonstration UI.
// Configure a strong OPSBRIDGE_INGEST_KEY before running integrations.
api.MapPost("/import", (HttpRequest request, ImportRequest input,
    IConfiguration configuration, CaseRepository store) =>
{
    var configuredKey = configuration["OPSBRIDGE_INGEST_KEY"];
    if (string.IsNullOrEmpty(configuredKey))
        return Results.Problem("Import disabled: configure OPSBRIDGE_INGEST_KEY.", statusCode: 503);
    var suppliedKey = request.Headers["X-API-Key"].ToString();
    var expected = Encoding.UTF8.GetBytes(configuredKey);
    var actual = Encoding.UTF8.GetBytes(suppliedKey);
    if (actual.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(actual, expected))
        return Results.Unauthorized();
    if (input.Items is null || input.Items.Count is < 1 or > 100)
        return Results.BadRequest(new { error = "Provide 1 to 100 items per batch." });
    // Validate the entire batch before doing any database writes.
    foreach (var item in input.Items)
    {
        if (!Workflow.TryValidate(item, out var error))
            return Results.BadRequest(new { error });
    }
    var created = 0;
    foreach (var item in input.Items)
        if (store.Create(item).Created) created++;
    return Results.Ok(new ImportResult(input.Items.Count, created, input.Items.Count - created));
});

app.Run();

public partial class Program { }
