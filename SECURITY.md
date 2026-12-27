# Security

Report suspected vulnerabilities privately through the repository's GitHub security reporting facilities if enabled. Do not post credentials or sensitive organization data in public issues.

## Identity and authorization

Entra JWT authentication and role policies apply in every environment. `ADO.ReadOnly` permits reads; `ADO.Contributor` includes reads and writes; `ADO.Admin` includes both and administrative operations. The API uses one configured Azure DevOps service identity. Its accessible resources are shared with API callers according to those API roles, rather than the caller's individual Azure DevOps permissions. Deploy only to a trusted tenant and grant the service identity the minimum organization/project permissions required.

Explicit Entra mode fails if credentials are absent; it never silently falls back to a PAT. Explicit PAT mode requires a configured PAT. PAT lifecycle and identity-specific recent activity operations are unavailable (HTTP 501).

Keep development listeners private. Configure HTTPS and a trusted ingress for production. Set allowed hosts and proxy trust explicitly for the deployment. Do not blindly trust forwarded client-IP headers.

## Secrets and data

Use backend user secrets for development, or environment variables and Azure Key Vault for deployment. Vault loading fails closed when a configured vault cannot be accessed. Never put secrets in frontend `VITE_*` values, which are public build-time configuration. Local `.env` files and database files are ignored by Git.

Repository contents and work item data may be sent to the chosen model provider. Obtain the appropriate data approval before enabling Azure OpenAI; constrain local Ollama network access. Restrict database and audit-log access, retention and backups. Audit records are structured application logs; configure an appropriately protected log sink for production.

## Untrusted inputs and model output

Structured WIQL filters reject quotes and control characters. Treat raw WIQL as an explicit read capability of authenticated callers. All operations run with the service identity's Azure DevOps permissions.

Text sanitization, system prompts and JSON formatting reduce some failure modes but do not prevent prompt injection. Treat repository and work item content as untrusted input, and model responses as untrusted output. Review documentation and work item proposals before applying them. Keep write and administrative permissions separate from read access.

## Abuse prevention and release checks

Process-local rate limits partition by user, IP and workload. The counter cache is bounded and expires entries; eviction and multiple replicas mean ingress rate limiting is still required. Request body limits apply through the server feature when available; enforce equivalent limits at the ingress. Throttling is not a substitute for authentication or network controls.

CI runs blocking Gitleaks and dependency scans. Branch protection must require the relevant checks to block merges. Dependency advisories change over time; rerun audits for every release. See [PRODUCTION_READINESS.md](PRODUCTION_READINESS.md) for evidence and outstanding release gates.
