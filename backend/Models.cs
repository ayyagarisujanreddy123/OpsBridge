namespace OpsBridge;

// Every external record has a stable (sourceSystem, externalId) identity.
// The API owns internal IDs; clients cannot choose or overwrite them.
public sealed record NewItemRequest(
    string? Title, string? SourceSystem, string? ExternalId,
    string? Description, string? Priority, string? AssignedTo, string? Category);

public sealed record StatusRequest(string? Status, string? Reason);
public sealed record AssignRequest(string? AssignedTo);
public sealed record ImportRequest(List<NewItemRequest>? Items);
public sealed record ImportResult(int Received, int Created, int Existing);
public sealed record CreateItemResult(Item Item, bool Created);
public sealed record ChangeResult(bool Updated, string? Error, Item? Item);

public sealed record Item(
    Guid Id, string Title, string SourceSystem, string ExternalId,
    string? Description, string Priority, string? AssignedTo, string Category,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AuditEntry(
    long Id, Guid ItemId, string? ItemTitle, string EventType,
    string? OldValue, string? NewValue, string? Reason, DateTimeOffset OccurredAt);

public sealed record QueueMetrics(int Total, Dictionary<string, int> ByStatus,
    Dictionary<string, int> ByPriority, int Unassigned, int ActivityLast24Hours);

public static class Workflow
{
    public static readonly string[] Statuses = ["new", "in_progress", "blocked", "completed", "cancelled"];
    public static readonly string[] Priorities = ["low", "normal", "high", "urgent"];

    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        ["new"] = ["in_progress", "cancelled"],
        ["in_progress"] = ["blocked", "completed", "cancelled"],
        ["blocked"] = ["in_progress", "cancelled"],
        ["completed"] = [],
        ["cancelled"] = []
    };

    public static bool CanTransition(string from, string to) =>
        Allowed.TryGetValue(from, out var options) && options.Contains(to, StringComparer.Ordinal);

    public static bool TryValidate(NewItemRequest? input, out string? error)
    {
        error = null;
        if (input is null) { error = "An item is required."; return false; }
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 180)
            error = "Title must have 1 to 180 characters.";
        else if (string.IsNullOrWhiteSpace(input.SourceSystem) || input.SourceSystem.Trim().Length > 50)
            error = "Source system must have 1 to 50 characters.";
        else if (string.IsNullOrWhiteSpace(input.ExternalId) || input.ExternalId.Trim().Length > 100)
            error = "External ID must have 1 to 100 characters.";
        else if (input.Description is { Length: > 2000 })
            error = "Description is too long (maximum 2,000 characters).";
        else if (input.AssignedTo is { Length: > 80 })
            error = "Assignee name is too long (maximum 80 characters).";
        else if (input.Category is { Length: > 60 })
            error = "Category is too long (maximum 60 characters).";
        else if (!Priorities.Contains((input.Priority ?? "normal").Trim().ToLowerInvariant()))
            error = "Priority must be low, normal, high, or urgent.";
        return error is null;
    }
}
