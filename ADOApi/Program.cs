using ADOApi.Interfaces;
using ADOApi.Services;
using ADOApi.Exceptions;
using ADOApi.Utilities;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Mvc.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web;
using Microsoft.OpenApi.Models;
using System.Collections.Generic;
using Microsoft.VisualStudio.Services.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.Core.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.SemanticKernel;
using IAuthService = ADOApi.Interfaces.IAuthenticationService;
using AuthService = ADOApi.Services.AuthenticationService;
using Microsoft.EntityFrameworkCore;
using ADOApi.Data;

using System;
using System.Net.Http;

var builder = WebApplication.CreateBuilder(args);

// Configure configuration sources
builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);

// Read KeyVault uri from current configuration
var kvUri = builder.Configuration["KeyVault:VaultUri"];
if (!string.IsNullOrEmpty(kvUri))
{
    var credential = new Azure.Identity.DefaultAzureCredential();
    builder.Configuration.AddAzureKeyVault(new Uri(kvUri), credential);
}

// Add services to the container.
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();

// Require authentication in every environment; tests replace the authentication handler.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"));
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
    options => options.TokenValidationParameters.RoleClaimType = "roles");
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser().Build();
    options.AddPolicy("ADO.ReadOnly", policy => policy.RequireAuthenticatedUser()
        .RequireRole("ADO.ReadOnly", "ADO.Contributor", "ADO.Admin"));
    options.AddPolicy("ADO.Contributor", policy => policy.RequireAuthenticatedUser()
        .RequireRole("ADO.Contributor", "ADO.Admin"));
    options.AddPolicy("ADO.Admin", policy => policy.RequireAuthenticatedUser().RequireRole("ADO.Admin"));
});

builder.Services.AddControllers();

// Add API versioning
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    options.ApiVersionReader = new UrlSegmentApiVersionReader();
});

// Configure Azure DevOps clients
builder.Services.AddScoped<VssConnection>(sp =>
{
    var factory = sp.GetRequiredService<IAzureDevOpsConnectionFactory>();
    return factory.CreateConnectionAsync().GetAwaiter().GetResult();
});

builder.Services.AddScoped<WorkItemTrackingHttpClient>(sp =>
{
    var connection = sp.GetRequiredService<VssConnection>();
    return connection.GetClient<WorkItemTrackingHttpClient>();
});

builder.Services.AddScoped<GitHttpClient>(sp =>
{
    var connection = sp.GetRequiredService<VssConnection>();
    return connection.GetClient<GitHttpClient>();
});

builder.Services.AddScoped<ProjectHttpClient>(sp =>
{
    var connection = sp.GetRequiredService<VssConnection>();
    return connection.GetClient<ProjectHttpClient>();
});

// Register services
builder.Services.AddScoped<IWorkItemService, WorkItemService>();
builder.Services.AddScoped<IAzureDevOpsService, AzureDevOpsService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IQueryService, QueryService>();
builder.Services.AddScoped<ICachingService, CachingService>();
builder.Services.AddScoped<IWebhookService, WebhookService>();
builder.Services.AddScoped<IRepositoryService, RepositoryService>();
builder.Services.AddScoped<IDocsGenerationService, DocsGenerationService>();
builder.Services.AddScoped<ISecurityAdvisorService, SecurityAdvisorService>();
builder.Services.AddScoped<ISecurityGovernanceService, SecurityGovernanceService>();
builder.Services.AddScoped<IPullRequestCommentService, PullRequestCommentService>();

// Register repository memory services
builder.Services.AddScoped<IRepoMemoryService, RepoMemoryService>();
builder.Services.AddScoped<IInsightService, InsightService>();
builder.Services.AddScoped<IWorkItemLinkService, WorkItemLinkService>();
builder.Services.AddScoped<IAgentRunService, AgentRunService>();
builder.Services.AddScoped<IFingerprintService, FingerprintService>();
builder.Services.AddScoped<WorkItemProposalService>();

// Configure database provider switching (SQLite default, Azure SQL optional)
var databaseProvider = builder.Configuration["Database:Provider"] ?? "SQLite";
switch (databaseProvider.ToUpperInvariant())
{
    case "SQLSERVER":
        builder.Services.AddDbContext<SecurityAdvisorDbContext>(options =>
            options.UseSqlServer(
                builder.Configuration.GetConnectionString("SecurityAdvisorDb") ??
                throw new InvalidOperationException("SQL Server connection string 'SecurityAdvisorDb' is required when using SQL Server provider"),
                sqlOptions => sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorNumbersToAdd: null)));
        break;
    case "SQLITE":
        builder.Services.AddDbContext<SecurityAdvisorDbContext>(options =>
            options.UseSqlite(
                builder.Configuration.GetConnectionString("SecurityAdvisorDb") ??
                "Data Source=securityadvisor.db"));
        break;
    default:
        throw new InvalidOperationException("Database:Provider must be SQLite or SqlServer.");
}

// Register Security Advisor repository
builder.Services.AddScoped<ISecurityAdvisorRepository, SecurityAdvisorRepository>();

// Register Azure DevOps connection factory
builder.Services.AddSingleton<IAzureDevOpsConnectionFactory, AzureDevOpsConnectionFactory>();

// Configure HttpClient for Ollama
builder.Services.AddHttpClient("Ollama", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

// Register LLM clients
builder.Services.AddScoped<AzureOpenAiClient>();
builder.Services.AddScoped<OllamaClient>();

// Register ILLMClient with factory
builder.Services.AddScoped<ILLMClient>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var provider = config["LLM:Provider"] ?? "AzureOpenAI";

    return provider switch
    {
        "Ollama" => sp.GetRequiredService<OllamaClient>(),
        _ => sp.GetRequiredService<AzureOpenAiClient>()
    };
});

// Add Swagger with OAuth2 support (Authorize button)
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "ADO API", Version = "v1" });

    // OAuth2 / OpenID Connect configuration for Azure AD
    var authority = builder.Configuration["AzureAd:Instance"] ?? "https://login.microsoftonline.com/";
    var tenant = builder.Configuration["AzureAd:TenantId"] ?? "common";
    var tokenUrl = new Uri($"{authority}{tenant}/oauth2/v2.0/token");
    var authorizationUrl = new Uri($"{authority}{tenant}/oauth2/v2.0/authorize");

    c.AddSecurityDefinition("oauth2", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.OAuth2,
        Flows = new OpenApiOAuthFlows
        {
            AuthorizationCode = new OpenApiOAuthFlow
            {
                AuthorizationUrl = authorizationUrl,
                TokenUrl = tokenUrl,
                Scopes = new Dictionary<string, string>
                {
                    { builder.Configuration["AzureAd:Scope"] ?? builder.Configuration["AzureAd:Audience"] ?? "api://default/.default", "Access API" }
                }
            }
        }
    });

    c.OperationFilter<ADOApi.Utilities.SwaggerAuthorizeOperationFilter>();
});

// Add logging
builder.Services.AddLogging();
// Audit logger
builder.Services.AddSingleton<IAuditLogger, AuditLogger>();

// Register background services
builder.Services.AddHostedService<RiskAcceptanceExpiryService>();

// Resilience policies for Azure DevOps calls
builder.Services.AddSingleton<ResiliencePolicies>();
// Semantic chat adapter
builder.Services.AddScoped<ADOApi.Interfaces.ISemanticChatService, ADOApi.Services.SemanticChatService>();

// Register chat services
builder.Services.AddScoped<ADOApi.Services.Chat.RepoChatAgentService>();
builder.Services.AddScoped<ADOApi.Services.Chat.RepoChatContextBuilder>();

var app = builder.Build();

// Validate deployment configuration before opening the database.
if (!app.Environment.IsDevelopment())
{
    var missing = new System.Collections.Generic.List<string>();
    var provider = app.Configuration["LLM:Provider"] ?? "AzureOpenAI";

    var required = new List<string> { "AzureAd:TenantId", "AzureAd:ClientId", "AzureDevOps:OrganizationUrl" };
    if (app.Configuration.GetValue<bool>("AzureDevOps:UseEntraAuth"))
        required.AddRange(new[] { "AzureDevOpsEntra:TenantId", "AzureDevOpsEntra:ClientId", "AzureDevOpsEntra:ClientSecret" });
    else
        required.Add("AzureDevOps:PersonalAccessToken");
    required.AddRange(provider == "Ollama" ? new[] { "Ollama:Model" } : new[] { "OpenAI:ApiKey", "OpenAI:Endpoint", "OpenAI:Deployment" });
    foreach (var key in required)
    {
        var value = app.Configuration[key];
        if (string.IsNullOrWhiteSpace(value) || value.Contains('[') || value.Contains('<') || value.Contains("your-", StringComparison.OrdinalIgnoreCase))
            if (!missing.Contains(key)) missing.Add(key);
    }
    if (provider is not ("Ollama" or "AzureOpenAI"))
        throw new InvalidOperationException("LLM:Provider must be Ollama or AzureOpenAI.");
    if (missing.Count > 0)
    {
        app.Logger.LogCritical("Missing required secrets/configuration: {Missing}", string.Join(',', missing));
        throw new InvalidOperationException($"Missing required secrets/configuration: {string.Join(',', missing)}");
    }
}

// Initialize new databases with the final service provider, after configuration validation.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<SecurityAdvisorDbContext>().Database.EnsureCreated();
}

// Add global exception handling
app.UseMiddleware<GlobalExceptionHandler>();

app.UseRouting();
app.UseAuthentication();

// Correlation and actor capture for audit
app.UseMiddleware<ADOApi.Middleware.AuditCorrelationMiddleware>();

// Add rate limiting
app.UseMiddleware<RateLimitingMiddleware>();

// Enable Swagger
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "ADO API V1");
    c.RoutePrefix = string.Empty;
    // Configure OAuth2 client for Swagger UI
    var clientId = app.Configuration["AzureAd:ClientId"];
    if (!string.IsNullOrEmpty(clientId))
    {
        c.OAuthClientId(clientId);
        c.OAuthUsePkce();
    }
});

app.UseAuthorization();
app.MapControllerRoute(
    name: "default",
    pattern: "{version:apiVersion=1.0}/api/{controller}/{action}/{id?}");

app.Run();

public partial class Program { }
