using ADOApi.Data;
using ADOApi.Interfaces;
using ADOApi.Services;
using ADOApi.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Moq;
using Xunit;

namespace ADOApi.Tests;

public class ProductionRegressionTests
{
    [Theory]
    [InlineData("x' OR [System.Id] > 0")]
    [InlineData("x\" OR 1=1")]
    [InlineData("x\nvalue")]
    public void WiqlFilter_RejectsQuerySyntax(string value)
        => Assert.Throws<ArgumentException>(() => WiqlValue.Validate(value));

    [Fact]
    public async Task AiErrors_AreNotReturnedAsGeneratedDocumentation()
    {
        var llm = new Mock<ILLMClient>();
        llm.Setup(x => x.GenerateAsync(It.IsAny<string>(), It.IsAny<string>(), default))
            .ThrowsAsync(new HttpRequestException("provider failed"));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new SemanticChatService(llm.Object).GetChatResponseAsync("system", "user"));
    }

    [Fact]
    public async Task ChatProposals_PersistMetadataAndValidAuditForeignKey()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new SecurityAdvisorDbContext(new DbContextOptionsBuilder<SecurityAdvisorDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new WorkItemProposalService(db, NullLogger<WorkItemProposalService>.Instance);
        var ids = await service.AddChatProposalsAsync("org/project/repo", "chat-1", new List<WorkItemProposal>
        {
            new() { Title = "Fix a bug", Description = "Details", WorkItemType = "Bug", Confidence = .9,
                Metadata = new() { ["source"] = "chat" } }
        });
        db.ChangeTracker.Clear();
        Assert.Single(ids);
        var proposal = await db.WorkItemProposals.SingleAsync();
        Assert.Equal("chat", proposal.Metadata["source"].ToString());
        var decision = await db.AgentDecisions.SingleAsync();
        Assert.NotEqual(Guid.Empty, decision.RunId);
        Assert.NotNull(await db.AgentRuns.FindAsync(decision.RunId));
    }

    [Fact]
    public async Task AiLimit_IsIndependentOfDefaultLimitWithSameWindow()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:DefaultMaxRequests"] = "100", ["RateLimiting:AiMaxRequests"] = "1"
        }).Build();
        var limiter = new RateLimitingMiddleware(_ => Task.CompletedTask,
            NullLogger<RateLimitingMiddleware>.Instance, config);
        DefaultHttpContext Request(string path)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            context.Response.Body = new MemoryStream();
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "tester") }, "Test"));
            return context;
        }
        await limiter.InvokeAsync(Request("/api/project/projects"));
        await limiter.InvokeAsync(Request("/api/docs/preview"));
        var denied = Request("/api/docs/preview");
        await limiter.InvokeAsync(denied);
        Assert.Equal(429, denied.Response.StatusCode);
    }
}

public class WorkItemRevisionTests
{
    [Fact]
    public async Task Update_SendsAtomicRevisionTestBeforeFieldChanges()
    {
        var sdk = new Mock<Microsoft.TeamFoundation.WorkItemTracking.WebApi.WorkItemTrackingHttpClient>(
            new Uri("https://dev.azure.com/test"), new Microsoft.VisualStudio.Services.Common.VssCredentials(), Array.Empty<DelegatingHandler>());
        Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument? sent = null;
        sdk.Setup(x => x.UpdateWorkItemAsync(
            It.IsAny<Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument>(), 42,
            null, null, null, null, null, default))
            .Callback<Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument, int, bool?, bool?, bool?,
                Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItemExpand?, object, CancellationToken>(
                (patch, _, _, _, _, _, _, _) => sent = patch)
            .ReturnsAsync(new Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItem { Id = 42 });
        var patch = new Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument
        {
            new() { Operation = Microsoft.VisualStudio.Services.WebApi.Patch.Operation.Add,
                Path = "/fields/System.Title", Value = "Updated" }
        };
        var service = new WorkItemService(sdk.Object, null!, NullLogger<WorkItemService>.Instance);
        await service.UpdateWorkItemAsync(patch, 42, 7);
        Assert.NotNull(sent);
        Assert.Equal(Microsoft.VisualStudio.Services.WebApi.Patch.Operation.Test, sent![0].Operation);
        Assert.Equal("/rev", sent[0].Path);
        Assert.Equal(7, sent[0].Value);
        Assert.Equal("/fields/System.Title", sent[1].Path);
    }
    [Fact]
    public async Task Iterations_ReadsClassificationTreeInsteadOfRepositories()
    {
        var sdk = new Mock<Microsoft.TeamFoundation.WorkItemTracking.WebApi.WorkItemTrackingHttpClient>(
            new Uri("https://dev.azure.com/test"), new Microsoft.VisualStudio.Services.Common.VssCredentials(), Array.Empty<DelegatingHandler>());
        sdk.Setup(x => x.GetClassificationNodeAsync("project",
            Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.TreeStructureGroup.Iterations, null, 14, null, default))
            .ReturnsAsync(new Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItemClassificationNode
            {
                Name = "project", Path = "project", Children = new[]
                {
                    new Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItemClassificationNode { Name = "Sprint 1", Path = "project/Sprint 1" }
                }
            });
        var service = new WorkItemService(sdk.Object, null!, NullLogger<WorkItemService>.Instance);
        Assert.Equal(new[] { "project", "project/Sprint 1" }, await service.GetIterationsAsync("project"));
    }

    [Fact]
    public async Task WorkItemReads_SplitLargeQueriesIntoSdkBatches()
    {
        var sdk = new Mock<Microsoft.TeamFoundation.WorkItemTracking.WebApi.WorkItemTrackingHttpClient>(
            new Uri("https://dev.azure.com/test"), new Microsoft.VisualStudio.Services.Common.VssCredentials(), Array.Empty<DelegatingHandler>());
        var sizes = new List<int>();
        sdk.Setup(x => x.GetWorkItemsAsync(It.IsAny<IEnumerable<int>>(), null, null, null, null, null, default))
            .Callback<IEnumerable<int>, IEnumerable<string>, DateTime?, Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItemExpand?,
                Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItemErrorPolicy?, object, CancellationToken>(
                (ids, _, _, _, _, _, _) => sizes.Add(ids.Count()))
            .ReturnsAsync(new List<Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItem>());
        var service = new WorkItemService(sdk.Object, null!, NullLogger<WorkItemService>.Instance);
        await service.GetWorkItemsAsync(Enumerable.Range(1, 401));
        Assert.Equal(new[] { 200, 200, 1 }, sizes);
    }

}

public class AzureDevOpsCreationTests
{
    [Fact]
    public async Task CreateWorkItem_UsesConfiguredServiceAndPreservesFields()
    {
        var workItems = new Mock<IWorkItemService>();
        Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument? captured = null;
        workItems.Setup(x => x.CreateWorkItemAsync(It.IsAny<Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument>(), "project", "Task"))
            .Callback<Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument, string, string>((patch, _, _) => captured = patch)
            .ReturnsAsync(new Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models.WorkItem { Id = 12 });
        var config = new ConfigurationBuilder().Build();
        using var connection = new Microsoft.VisualStudio.Services.WebApi.VssConnection(new Uri("https://dev.azure.com/test"),
            new Microsoft.VisualStudio.Services.Common.VssBasicCredential("", "test"));
        var service = new AzureDevOpsService(workItems.Object, NullLogger<AzureDevOpsService>.Instance, null!, null!,
            new ResiliencePolicies(NullLogger<ResiliencePolicies>.Instance, config), Mock.Of<ICachingService>(), config);
        var id = await service.AddWorkItemAsync("project", "Task", "Title", "Description", "user", "tag", 2.5, "History");
        Assert.Equal(12, id);
        Assert.Contains(captured!, x => x.Path == "/fields/System.Title" && Equals(x.Value, "Title"));
        Assert.Contains(captured!, x => x.Path == "/fields/Microsoft.VSTS.Scheduling.OriginalEstimate" && Equals(x.Value, 2.5));
        Assert.DoesNotContain(captured!, x => x.Path == "/fields/System.IterationPath");
    }
}
