using ADOApi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ADOApi.Tests;

public class AzureDevOpsConnectionFactoryTests
{
    private static AzureDevOpsConnectionFactory Create(params (string Key, string? Value)[] values)
    {
        var settings = values.ToDictionary(x => x.Key, x => x.Value);
        settings["AzureDevOps:OrganizationUrl"] = "https://dev.azure.com/test";
        return new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            NullLogger<AzureDevOpsConnectionFactory>.Instance);
    }

    [Fact]
    public async Task ExplicitPatMode_CreatesConnection()
    {
        using var connection = await Create(("AzureDevOps:UseEntraAuth", "false"),
            ("AzureDevOps:PersonalAccessToken", "test-token")).CreateConnectionAsync();
        Assert.Equal("https://dev.azure.com/test", connection.Uri.ToString().TrimEnd('/'));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[Your PAT]")]
    public async Task MissingPat_FailsClosed(string? pat)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Create(("AzureDevOps:UseEntraAuth", "false"), ("AzureDevOps:PersonalAccessToken", pat)).CreateConnectionAsync());
        Assert.Contains("PersonalAccessToken", error.Message);
    }

    [Fact]
    public async Task MissingEntraCredentials_DoesNotFallBackToPat()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Create(("AzureDevOps:UseEntraAuth", "true"), ("AzureDevOps:PersonalAccessToken", "valid-pat")).CreateConnectionAsync());
        Assert.Contains("AzureDevOpsEntra", error.Message);
    }
}
