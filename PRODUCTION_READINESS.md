# Production readiness review

Reviewed 2026-12-27. **Verdict: preview candidate; production rollout requires target-environment acceptance.** The public GitHub Pages guide can be published independently of a backend deployment.

## Scope and evidence

Reviewed the API startup, authentication and role policies, Azure DevOps connection factory, reachable work item and repository operations, documentation writes, chat persistence, rate limiting, React authentication/API configuration, dependency graph and GitHub workflows. Changes cover the shared services, callers, test fixtures, configuration, documentation and Pages deployment. Local checks use mocked remote services and a real in-memory SQLite database; they do not establish live Azure compatibility.

The application now targets .NET 10 LTS. .NET 8 reached end of support on 2026-11-10; see [Microsoft's support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). Backend hosts and developer machines need .NET 10. UI builds require Node.js 22.12 or later.

## Findings addressed

| Priority | Finding | Remediation and verification |
| --- | --- | --- |
| High | Development disabled authorization while using a privileged backend identity. Entra mode fell back to a dummy PAT. | Authentication is required in every environment. Explicit Entra/PAT modes fail closed. Tests cover anonymous 401, read-only 403 and missing credential behavior. |
| High | CI targeted `master`, omitted the test project, and the test project did not compile. | CI targets `main`; the solution includes the repaired test project. Remote dependencies are replaced in integration tests. |
| High | Unsupported runtime and vulnerable direct/transitive dependencies. | Migrated to .NET/EF Core 10.0.16 and stable Semantic Kernel 1.71.0 with the Azure OpenAI connector. Updated identity, SQLite, YAML, JSON/cryptography and npm dependencies; audited direct and transitive packages. Advisory findings indicate package exposure, not proof that each issue was reachable in this app. |
| High | Secret scan was nonblocking and its custom allowlist patterns could exempt real secrets. | Use the standard Gitleaks rules and fail the workflow on findings; remove the nonblocking vulnerability-scan flag. Branch protection still determines whether checks block merges. |
| High | EF model failed at startup on proposal metadata; chat proposals referenced a nonexistent audit run. | Map metadata through its JSON column, register the missing proposal service, create an actual audit run and persist proposals/decisions in a database transaction. SQLite regression test verifies metadata and foreign keys. |
| High | Revision checking read before writing, allowing races and losing conflict status. | Prepend an atomic `/rev` patch test; preserve 409 through the service and exception handler. SDK mock verifies the emitted patch. Live stale-revision acceptance remains required. |
| High | Structured WIQL interpolated untrusted filter strings. | Reject quote/control characters at a shared boundary; format numeric filters invariantly. Regression tests cover query-syntax injection input. Quoted values are deliberately unsupported pending Azure parser tests. |
| High | Controllers returned upstream exception text; AI errors could become generated document contents; documentation writes swallowed failures. | Keep internal errors in logs, propagate AI failures, return failed writes as 502 with already-written files and record failed audit events. Tests verify no false success and no upstream-message disclosure for failed writes. |
| High | Repository mutations could be retried after ambiguous failures. | Remove outer retry/timeout policies from branch/file mutations; read policies remain. Writes retain their validation and error handling. Inspect remote state before manually retrying ambiguous failures. |
| Medium | Audit capture and role-based throttling ran before authentication; counters collided across workloads and never expired. | Order middleware after authentication, separate workload partitions and bound/expire counters. Regression test verifies independent AI throttling. Enforce body-size limits using the server feature when available. |
| Medium | Ordinary work item create/type operations threw `NotImplementedException`; iteration reads returned repository names. | Implement create/type operations using the configured shared service; read iterations from the classification tree. Tests verify create fields and iteration paths. |
| Medium | Work item detail fetches could exceed Azure DevOps' batch size. | Split the shared fetch into batches of 200 and use it from the filter path. Test verifies 401 IDs produce 200/200/1 batches. |
| Medium | Relation URLs used a hostname as an organization identifier. | Build URLs from the client's full base URL and delegate relation creation to the shared service. |
| Medium | File content was not requested from the repository SDK; chat passed content to `StreamReader` as a local path. | Request content explicitly and read the returned content string directly. Live repository-content verification remains required. |
| Medium | UI called MSAL before initialization, rendered hooks without a provider when unconfigured, retried sign-in after resolution, and defaulted production calls to localhost. | Initialize MSAL first, show configuration state, stop repeated sign-in, use the configured/current API origin, preserve the base path for redirects and fail token-acquisition errors. Production build and ESLint pass. |
| Medium | A local database was committed and packaged with source. | Remove the tracked database from the current tree and ignore local databases, secrets and build outputs. This does not rewrite Git history. |
| Medium | PAT inventory pretended a request-scoped memory list was persistent; identity-specific operations were unimplemented. | Return explicit HTTP 501 for unsupported service-identity operations and document the limitation. No delegated PAT lifecycle feature was added. |

## Validation

- Backend: `dotnet test ADOApi.sln` on .NET 10, including HTTP authorization tests, SDK mocks and real SQLite persistence/foreign-key checks.
- Frontend: locked dependency installation, `npm run lint`, `npm run build`, and `npm audit --audit-level=moderate` pass. The production bundle still has a size warning; no runtime performance claim is made.
- NuGet: `dotnet list ADOApi/ADOApi.csproj package --vulnerable --include-transitive` reports no known vulnerable packages from the current feeds. Rerun at release time.
- Site: headless Chromium at 1440×1000 and 390×844; no page errors, missing internal anchors or horizontal document overflow. Desktop/mobile screenshots reviewed. Site uses relative assets, no JavaScript, no external fonts and no credentials.
- Delivery: Pages and build/security workflows run from `main`; inspect their hosted results for the published commit. Only `site/` is uploaded to Pages.

Ollama now honors `Ollama:BaseUrl`, disposes HTTP resources and preserves caller cancellation; a fake HTTP handler verifies the configured endpoint. Gitleaks uses one exact fingerprint exclusion for a verified SHA-512 package hash in the historical CycloneDX SBOM.

## Production release gates

| Gate | Required owner/evidence |
| --- | --- |
| Identity and resource boundaries | Deployment owner: real Entra sign-in, tenant/audience rejection, role assignments and least-privilege Azure DevOps project permissions. API roles share the configured service identity's resource access; no per-user Azure DevOps ACL mapping is implemented. |
| Azure API acceptance | Application owner: create/query/update/delete in a disposable project, stale-revision 409, iteration hierarchy, relation URLs, repository branch/file operations and upstream error mapping. SDK mocks do not validate the live service. |
| Model and UI acceptance | Application owner: Azure OpenAI and/or Ollama requests, provider outage behavior, data disclosure approval, actual browser sign-in and UI/API response contracts. Repository intelligence screens are preview integrations and must be qualified before exposure. |
| Database lifecycle | Deployment owner: migration strategy for existing schemas, SQL Server provider validation if used, persistent storage, restart behavior, backup and restore. `EnsureCreated` only initializes new databases; it does not migrate deployed schemas. |
| Ingress and operations | Deployment owner: HTTPS, allowed hosts, trusted proxy settings, explicit CORS where needed, shared rate limits, network restrictions, request-size limits, protected audit-log sink, monitoring and rollback. Local bounded caches can evict counters and do not coordinate replicas. |
| Partial writes and model safety | Application owner: documentation applies are sequential commits; inspect `filesWritten` and the remote branch after failure. Review all AI output. Prompt cleanup is not a prompt-injection security boundary. |
| Release evidence | Release owner: require successful CI/security checks through branch protection and retain target-environment acceptance results. Existing nullable/async warnings and old SDK compatibility assumptions remain technical debt. No load, penetration or accessibility-conformance audit was performed. |

No Azure organization, tenant, production backend, database migration or model-provider infrastructure was provisioned by this review. Publishing the guide does not mean the API is production certified.

Local backend result: **35 passed, 0 failed, 0 skipped**. Frontend and NuGet audits reported **zero known vulnerabilities** at review time. See hosted workflow results for independent CI evidence.
