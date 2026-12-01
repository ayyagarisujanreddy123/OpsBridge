using OpsBridge;
using Xunit;

namespace OpsBridge.Tests;

public sealed class WorkflowTests
{
    [Theory]
    [InlineData("new", "in_progress", true)]
    [InlineData("new", "completed", false)]
    [InlineData("in_progress", "blocked", true)]
    [InlineData("blocked", "in_progress", true)]
    [InlineData("completed", "new", false)]
    [InlineData("cancelled", "in_progress", false)]
    public void StatusRules_AreEnforced(string from, string to, bool expected)
        => Assert.Equal(expected, Workflow.CanTransition(from, to));

    [Fact]
    public void Validation_RejectsInvalidPriority()
    {
        var input = new NewItemRequest("Task", "crm", "X-42", null, "invalid", null, null);
        Assert.False(Workflow.TryValidate(input, out var error));
        Assert.Contains("Priority", error);
    }

    [Fact]
    public void ImportedIdentity_IsIdempotent_AndPersistsAcrossRestarts()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opsbridge-test-{Guid.NewGuid():N}.sqlite");
        try
        {
            var store = new CaseRepository(path);
            var input = new NewItemRequest("Invoice exception", "CRM", "EX-99", "Check payment", "high", null, "billing");
            var created = store.Create(input);
            var existing = store.Create(input with { SourceSystem = "crm", ExternalId = "ex-99" });
            Assert.True(created.Created);
            Assert.False(existing.Created);
            Assert.Equal(created.Item.Id, existing.Item.Id);
            Assert.Single(store.Audit());
            var reopened = new CaseRepository(path);
            Assert.Equal(created.Item.Id, reopened.Get(created.Item.Id)?.Id);
        }
        finally { RemoveDatabase(path); }
    }

    [Fact]
    public void TransitionAndAssignment_WriteAuditHistory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opsbridge-test-{Guid.NewGuid():N}.sqlite");
        try
        {
            var store = new CaseRepository(path);
            var item = store.Create(new NewItemRequest("Triage", "servicedesk", "S-1", null, "normal", null, null)).Item;
            Assert.True(store.Assign(item.Id, "Avery").Updated);
            Assert.True(store.ChangeStatus(item.Id, "in_progress", "Started review").Updated);
            Assert.False(store.ChangeStatus(item.Id, "new", "Invalid rewind").Updated);
            Assert.Equal(3, store.History(item.Id).Count);
            Assert.Equal("in_progress", store.Get(item.Id)?.Status);
            Assert.Equal(1, store.Metrics().Total);
        }
        finally { RemoveDatabase(path); }
    }

    private static void RemoveDatabase(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(path + suffix)) File.Delete(path + suffix);
    }
}
