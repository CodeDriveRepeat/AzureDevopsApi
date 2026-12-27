# AzureDevopsApi

A self-hosted .NET 10 API and React workspace for Azure DevOps work items, repository operations, and AI-assisted documentation using Azure OpenAI or local Ollama.

[Project website](https://codedriverepeat.github.io/AzureDevopsApi/) · [API catalog](API_CATALOG.md) · [Deployment](DEPLOYMENT.md) · [Production readiness review](PRODUCTION_READINESS.md)

## Status

Preview. Automated tests cover local behavior with mocked Azure services and SQLite persistence. Validate Entra ID, Azure DevOps permissions, the selected model provider, and the target database before production deployment. PAT lifecycle operations and identity-specific recent activity return HTTP 501 because delegated identity support is not implemented.

GitHub Pages hosts the public project guide. Run the API and optional authenticated React UI on a separate host; the Pages site does not run a backend or accept credentials.

## Capabilities

- Create, query, update and link Azure DevOps work items, with atomic revision checks for updates.
- Browse repository files, commits and branches; apply file changes.
- Generate documentation drafts and review them before applying changes to a branch.
- Use Azure OpenAI or local Ollama for assisted analysis.
- Authenticate callers with Entra JWTs and authorize access with `ADO.ReadOnly`, `ADO.Contributor` and `ADO.Admin` application roles.
- Record audit events, cache read operations, and throttle requests per user and IP.

Roles are hierarchical: contributors can read and write; admins can use all three policies. The backend uses its own configured Azure DevOps service identity. API roles grant access to resources that identity can access; this is not per-user Azure DevOps authorization.

## Build and test

Requires .NET 10 SDK and Node.js 22.12 or later.

```bash
git clone https://github.com/CodeDriveRepeat/AzureDevopsApi.git
cd AzureDevopsApi
dotnet test ADOApi.sln
cd adoapi-ui
npm ci
npm run lint
npm run build
```

Tests do not require live Azure credentials. CI runs backend tests and frontend checks on `main` and pull requests. Secret scanning and vulnerability scanning are blocking workflow checks; configure branch protection to require them for merges.

## Configuration

Backend settings come from `ADOApi/appsettings.json`, environment variables, user secrets and optionally Azure Key Vault. Replace the placeholders; never commit real credentials. Environment variables use `__` in place of `:`.

| Setting | Purpose |
| --- | --- |
| `AzureAd:TenantId`, `AzureAd:ClientId`, `AzureAd:Audience` | Entra tenant, API registration and expected audience |
| `AzureDevOps:OrganizationUrl` | Organization URL such as `https://dev.azure.com/example` |
| `AzureDevOps:UseEntraAuth` | `true` for service-principal credentials; `false` for explicit PAT mode |
| `AzureDevOpsEntra:TenantId`, `ClientId`, `ClientSecret` | Required for Entra access to Azure DevOps |
| `AzureDevOps:PersonalAccessToken` | Required only for explicit PAT mode |
| `LLM:Provider` | `AzureOpenAI` or `Ollama` |
| `OpenAI:Endpoint`, `ApiKey`, `Deployment` | Required for Azure OpenAI |
| `Ollama:BaseUrl`, `Ollama:Model` | Ollama endpoint and model |
| `Database:Provider` | `SQLite` or `SqlServer` |
| `ConnectionStrings:SecurityAdvisorDb` | Database connection string; SQLite defaults to a local file |
| `KeyVault:VaultUri` | Optional vault URI; configured vault access failures stop startup |

For development, initialize user secrets and set the applicable credentials:

```bash
dotnet user-secrets init --project ADOApi
dotnet user-secrets set --project ADOApi "AzureDevOpsEntra:ClientSecret" "YOUR_SECRET"
dotnet user-secrets set --project ADOApi "OpenAI:ApiKey" "YOUR_KEY"
dotnet run --project ADOApi
```

Use a test organization and run only on trusted development interfaces. Authentication is required in **every** environment. Non-development startup validates required settings and rejects common placeholder values. Interactive Swagger UI is at the API root (`/`), with the OpenAPI document at `/swagger/v1/swagger.json`. Routes generally use `/api/{controller}`; see controller attributes and the API catalog for specific endpoints.

## React workspace

Copy [adoapi-ui/.env.example](adoapi-ui/.env.example) to `adoapi-ui/.env.local` and fill in the public registration IDs and API URL. Register the UI's redirect URI in Entra ID. Serve the UI and API on the same origin or configure an explicit CORS policy on your backend/proxy. A blank API URL uses the current origin (the Vite development proxy forwards `/api` to localhost:5000).

```bash
cd adoapi-ui
npm ci
npm run dev
```

Only public configuration belongs in `VITE_*` values; they are embedded in browser assets. Never put a PAT, client secret or model API key in the UI. Repository intelligence screens are preview integrations; verify their route and response contracts before enabling them for users.

## Operational boundaries

- Back up the database and use a persistent volume. Startup creates a new database but does not upgrade an existing schema; migrations are a production release gate.
- Documentation applies write one file per commit. On failure the API returns 502 with the files already written; inspect the branch before retrying.
- Structured filters reject quotes and control characters rather than accepting arbitrary WIQL syntax. Raw-query endpoints remain privileged by the API read policy.
- AI output is untrusted. Prompt instructions and text cleanup do not guarantee resistance to prompt injection. Review generated changes and restrict the service identity's permissions.
- Rate limits are local to one process. Use a trusted ingress for shared limits, TLS, network restrictions and request-size enforcement.

See [SECURITY.md](SECURITY.md) and [PRODUCTION_READINESS.md](PRODUCTION_READINESS.md) for remaining deployment gates.

[View this repository on GitDiagram](https://gitdiagram.com/CodeDriveRepeat/AzureDevopsApi)
