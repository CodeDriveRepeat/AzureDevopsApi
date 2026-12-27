# Deployment

The .NET API needs an ASP.NET Core backend host. The React workspace needs public Entra registration settings and access to that backend. GitHub Pages hosts only the static project guide in `site/`.

## Prepare the backend

1. Run `dotnet test ADOApi.sln` and the React checks in the [README](README.md).
2. Register the API with Entra ID, define its application roles, and assign only the required roles to callers. Set `AzureAd__TenantId`, `AzureAd__ClientId` and `AzureAd__Audience`.
3. Configure the Azure DevOps organization and a service principal with narrowly scoped project access. Set `AzureDevOps__UseEntraAuth=true` and the `AzureDevOpsEntra__*` credentials. Explicit PAT mode is available by setting `UseEntraAuth=false` and supplying the backend PAT.
4. Select `LLM__Provider=AzureOpenAI` with `OpenAI__Endpoint`, `OpenAI__ApiKey`, and `OpenAI__Deployment`, or `LLM__Provider=Ollama` with `Ollama__BaseUrl` and `Ollama__Model`.
5. Configure a persistent database connection. SQLite is the default; back up its volume. SQL Server is an optional provider requiring target-environment validation. Startup uses `EnsureCreated` for new databases; it does not migrate existing schemas. Establish a reviewed schema migration and backup/restore procedure before upgrading a deployed database.
6. Set `ASPNETCORE_ENVIRONMENT=Production`, configure HTTPS termination, allowed hosts, trusted proxy behavior, network access and ingress rate limits. Role policies stay active in Development too.

Publish the backend with:

```bash
dotnet publish ADOApi/ADOApi.csproj --configuration Release --output ./publish
```

Deploy that output to a host with a supported .NET 10 runtime. Configure secrets through the host's protected settings or Key Vault; do not include secrets in the publish directory.

## Key Vault

Set `KeyVault__VaultUri`, grant the host identity access to the required secrets, and store names using `--` for configuration nesting, such as `OpenAI--ApiKey`. The configuration provider uses `DefaultAzureCredential`. Failure to read a configured vault stops startup. A host managed identity for Key Vault is distinct from the configured Azure DevOps service principal.

## React UI

Fill in the public values from [adoapi-ui/.env.example](adoapi-ui/.env.example), register its exact redirect URI in Entra, then run `npm ci`, `npm run lint` and `npm run build` under Node.js 22.12 or later. Serve `adoapi-ui/dist` from a static host with an SPA fallback to `index.html`. Use the same origin as the API when possible; otherwise configure the backend/proxy with an explicit allowed-origin CORS policy. The production API URL defaults to the UI origin, never a user's localhost.

The repository intelligence screens remain preview integrations. Test route and response compatibility before exposing them. The public Pages guide does not embed the authenticated UI.

## GitHub Pages

The Pages workflow uploads only `site/` and deploys it through the `github-pages` environment on changes to `main`. Repository Pages settings must select GitHub Actions as the build source. No frontend or backend secrets are needed. Keep the project at `https://codedriverepeat.github.io/AzureDevopsApi/`; relative asset paths work under that repository prefix.

## Acceptance before rollout

Verify real Entra sign-in, anonymous 401, insufficient-role 403, expected audience/tenant rejection, approved work item CRUD, stale-revision 409, repository branch/file writes, documentation preview/apply failure behavior, model-provider outage behavior and persistent database restart/restore. Check audit attribution and storage. Apply one documentation file at a time where atomic multi-file writes are required; a failed batch can leave earlier commits on the branch.

Retain the [readiness review](PRODUCTION_READINESS.md), test results and target-environment evidence with the release. A published Pages guide is not proof of a production API deployment.
