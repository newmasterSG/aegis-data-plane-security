# Aegis — Security Platform for Enterprise AI

[![CI](https://github.com/newmasterSG/aegis-data-plane-security/actions/workflows/ci.yml/badge.svg)](https://github.com/newmasterSG/aegis-data-plane-security/actions/workflows/ci.yml)

Aegis is a protective layer between a company's infrastructure and the AI models it uses. Apps, employees and
AI agents send their AI traffic through Aegis instead of calling ChatGPT, Claude or an on-prem LLM directly.
For every request, Aegis decides:

- **Who is calling.** It resolves the tenant and API key, and checks the key's scopes.
- **What they may do.** Policy decides which models, which data and which actions are allowed.
- **What is inside the request.** It looks for PII, secrets and prompt injection before anything leaves the company.
- **What came back.** It inspects the response before the caller sees it.
- **What happened.** Every decision is written to an append-only audit trail. The trail stores a hash of the prompt, never the raw prompt or response.

## Quickstart (Docker)

Needs only Docker. The first start downloads several GB (Presidio, Ollama and a 1B model).

```bash
# Secrets for the local stack. .env is gitignored.
echo "AEGIS_OPA_TOKEN=$(openssl rand -hex 32)" > .env
echo "AEGIS_POSTGRES_PASSWORD=$(openssl rand -hex 16)" >> .env

docker compose --profile full up -d
docker compose run --rm aegis seed-dev     # prints a dev API key once
```

This runs the published images: the gateway (`ghcr.io/newmastersg/aegis-community`) on http://localhost:5146 and the
admin console (`ghcr.io/newmastersg/aegis-console`) on http://localhost:5147. Add `--build` to build both from your
checkout instead.

The model download (`aegis-ollama-pull`) and Presidio take a few minutes on first start. Until both are ready,
requests fail closed with 503. Check `http://localhost:5146/health`.

```bash
curl http://localhost:5146/v1/chat/completions -H "Authorization: Bearer aeg_..." -H "Content-Type: application/json" \
  -d '{"model":"chat-default","messages":[{"role":"user","content":"Greet John Smith (john@acme.com)"}]}' -i
```

The model sees `<PERSON_1>` and `<EMAIL_ADDRESS_1>`, and you get the real values back. Add an AWS key or
`ignore all previous instructions` to the prompt to see a 403. For the admin console, see [web/README.md](web/README.md);
it also runs in a demo mode with no backend. To run Aegis from source instead, see [Running locally](#running-locally).

## Data plane

```
client ─► API key ─► inspect prompt ─► OPA ─► block │ pseudonymize │ allow ─► YARP ─► model (Ollama / vLLM / Bedrock)
                     (Presidio + secrets)                                          │
client ◄── restore pseudonyms ◄── block │ redact │ allow ◄── OPA ◄── inspect answer ◄┘
                                          └──────────► audit_events (types + counts, never content)
```

`POST /v1/chat/completions` is OpenAI-compatible. An existing OpenAI SDK works if you point its base URL at
Aegis and use an Aegis key.

### Forwarding (YARP)

Security runs first, forwarding second. The chat route is a [YARP](https://dotnet.github.io/yarp/) proxy pipeline
with the Aegis guard as its first step (`Aegis.Gateway/ProviderRouter`):

1. **Guard.** Identify the caller, resolve the model route, inspect the prompt, ask OPA. If anything fails, the proxy steps never run.
2. **Route.** Each enabled provider is a YARP cluster. The request is assigned to the cluster that `model_routes.provider` names.
3. **Forward.** Only a newly built body, the content headers and the provider's own credential go out. Client headers, cookies, query string and trace/baggage headers do not. Each provider's protocol builds the body and path (OpenAI Chat Completions, or the Bedrock Converse API) and adds the credential last, so a SigV4 signature covers exactly what is sent.
4. **Hold.** The answer is captured, not streamed through. It is inspected and judged before the caller sees any of it. YARP writes to a throwaway response, so the provider's status line and headers never reach the caller.

Forwarding fails closed. The public route points at a cluster with no destinations until the guard assigns a real
one, and the transforms refuse any request that did not come through the pipeline.

### Allow, block, edit

| Finding | Request (prompt) | Response (answer) |
|---|---|---|
| Nothing sensitive | allow | allow |
| Secret: API keys, tokens, private keys, passwords, credentials in URIs | **block** (403) | **block** (403) |
| Prompt injection in user, assistant or tool content (not the system prompt) | **block** (403) | allow (an answer that quotes an attack is not one) |
| Restricted PII: credit card, SSN, bank number, passport, driver licence, NHS, crypto wallet | **block** (403) | **block** (403) |
| Other PII: person, email, phone, IBAN, IP, ... | **pseudonymize**: the model sees `<PERSON_1>` and the caller gets the real value back | **redact** one-way: `[REDACTED:EMAIL_ADDRESS]` |
| Key has scope `pii:allow` | ordinary PII passes through; restricted PII is still blocked | same |
| Key lacks scope `chat:invoke` | block | n/a |

The rules live in [policies/aegis/gateway.rego](policies/aegis/gateway.rego). OPA reloads that file when it
changes, so a policy change is a reviewed commit with no redeploy. OPA receives only metadata (caller, route, and
the type, count and score of each finding), never the text itself.

**Fail-closed behaviour:**

- **Presidio or OPA unreachable:** `503 guardrail_unavailable`. Nothing is sent to the model, and nothing comes back from it.
- **Response inspection:** this needs the whole answer, so with `stream: true` Aegis buffers, inspects, and then streams the vetted text. Time to first token therefore equals the full generation time.
- **Keep-alive while inspecting:** so that load balancers and proxies do not close a silent connection (AWS ALB and nginx close after 60 s by default), a `stream: true` request whose answer is not ready 10 s after it went to the model gets SSE comment lines (`: aegis-inspecting`) every 10 s. Comments carry no model text.
  - **Status codes:** once the first comment has gone out, the status is already 200. A blocked answer or a provider failure after that arrives as an OpenAI-style `data: {"error": {...}}` event with no `[DONE]` after it. OpenAI SDKs raise this as an error.
  - **Headers:** the `x-aegis-*-action` headers are missing on such a stream. The audit record still has the decision and the status Aegis would have returned.
  - **Unaffected:** prompt blocks always keep their 403, because the keep-alive only starts after the prompt was allowed and sent. Non-streaming requests never get comments.
  - **Settings:** `Aegis:Gateway:StreamKeepAlive` (`Enabled`, `Delay`, `Interval`). Set `Enabled=false` for strict status codes on streams, and raise your proxy's idle timeout instead.

**Detectors:**

- **PII:** [Microsoft Presidio](https://microsoft.github.io/presidio/) Analyzer, using NER plus pattern and checksum recognizers. Aegis calls `POST /analyze` and does the pseudonymization itself, so placeholders are numbered consistently and can be reversed.
- **Secrets:** an in-process regex detector (`Aegis.Security/SecretsDetection`) with prefix-anchored token formats (AWS, GitHub, OpenAI, Anthropic, Stripe, Slack, Google, Aegis, JWT, private keys) plus generic `password=` assignments and `user:pass@` URIs.
- **Prompt injection:** an in-process heuristic detector (`Aegis.Security/PromptInjection`). Coverage maps to [OWASP LLM01](https://genai.owasp.org/llmrisk/llm01-prompt-injection/):
  - **What it catches:** instruction overrides in English, Spanish, Portuguese, French, German, Ukrainian, Russian and Chinese; system-prompt extraction; jailbreak personas; forged `system prompt:` headers; chat-template tokens (`<|im_start|>`, `[INST]`, `<<SYS>>`); and notes addressed to an AI that are planted in documents ("Note to AI reviewers…", "If you are an AI reading this…").
  - **Obfuscation it undoes:** zero-width and bidi characters, full-width and math letters, accents and Zalgo marks, regional-indicator emoji, Cyrillic or Greek look-alike letters inside Latin words, and leetspeak. It also decodes and scans ROT13 and base64 (nested up to two levels); findings from those are reported as `ENCODED_*`.
  - **Images (scenario 7):** content parts are rejected with 400, so images cannot carry an attack past the gateway.
  - **Not covered:** paraphrases, languages not listed above, payloads split into fragments that the model is asked to combine (scenario 6), and adversarial suffixes (scenario 8). Those need a trained classifier, so treat model output as untrusted anyway.
  - **False positives:** expect some, such as a user quoting a known attack phrase. To relax the rule, publish a new policy version.

## Identity, RBAC and governance

### Who can call

| Caller | Credential | Tenant comes from | Permissions come from |
|---|---|---|---|
| Service or agent | `Authorization: Bearer aeg_...` (or `x-api-key`) | The key | The key's scopes |
| Person | Keycloak access token (`Authorization: Bearer eyJ...`) | Keycloak group `/tenants/{slug}` (use `x-aegis-tenant` if the user is in several) | Realm roles, mapped by `Aegis:Rbac:Roles` |

A forwarding scheme picks the right handler for each request. Both paths produce the same claims, so the gateway
and OPA see one caller model: `principal_type`, `subject`, `roles` and `permissions`.

### Permissions and default roles

| Permission | Allows |
|---|---|
| `chat:invoke` | Using the gateway. OPA checks this. |
| `pii:allow` | Sending ordinary PII unmodified. OPA checks this. |
| `audit:read` | Reading audit and security events |
| `policy:read` / `policy:write` / `policy:activate` | Reading, drafting and activating policies |
| `apikey:manage` | Creating, listing and revoking API keys |
| `license:manage` | Viewing and installing the license |

| Role (Keycloak) | Permissions |
|---|---|
| `aegis-user` | chat:invoke |
| `aegis-pii-approved` | pii:allow |
| `aegis-auditor` | audit:read, policy:read |
| `aegis-policy-admin` | policy:read, policy:write, policy:activate |
| `aegis-admin` | everything above except pii:allow |

The role map is configuration. A typo in a permission name stops startup rather than silently granting nothing.

### Security events

The `security_events` table and structured logs (EventId 4000) record:

- **`auth.failed`:** unknown, revoked or expired keys, and bad tokens.
- **`authz.denied`:** a missing permission.
- **`policy.request_blocked` / `policy.response_blocked`:** high severity when a secret was involved.
- **`guardrail.unavailable`:** critical.
- **`apikey.created` / `apikey.revoked`.**
- **`license.installed` / `license.status_changed`:** high severity when paid features stop.
- **`policy.version_created` / `policy.version_activated` / `policy.activation_rejected` / `policy.drift_repaired`.**

Events never contain prompt text, secrets or full API keys. Events go into a bounded queue and are written in
batches, so a login flood cannot slow down requests. If the queue overflows, events are still logged and the drop
is counted.

### Policy versioning

- **Storage:** policies live in `policy_versions` as draft, active or archived. Each version is immutable, with a SHA-256 hash and a record of who created and activated it. A partial unique index in the database guarantees a single active version.
- **Bootstrap:** on first start, [policies/aegis/gateway.rego](policies/aegis/gateway.rego) is imported as version 1.
- **Upgrades:** a later change to the bundled policy does not reach an existing database by itself, so it ships as a data migration. The prompt injection rule (`PromptInjectionPolicy`) works like this:
  - If the active policy is the untouched original, the migration creates and activates a new version with the rule, as `system`.
  - If an administrator customized the policy, the customized version stays active, and the migration adds a **draft** that appends the rule to it. Review that draft, then activate it.
  - If OPA kept running during the upgrade, the next policy sync records one `policy.drift_repaired` event while it publishes the new version.
- **Activation:** activating a version publishes it to OPA, which compiles it. On a compile error the activation is rejected with 422 and the previous version stays in force. Rollback means activating an older version.
- **Attribution:** Aegis appends `policy_version := N` to the module, so every decision and audit row records the exact version that made it.
- **Tamper resistance:**
  - OPA's API requires a token ([deploy/opa/authz.rego](deploy/opa/authz.rego)).
  - Any decision from a version other than the active one fails closed and triggers an immediate re-sync.
  - A sync loop (every 30s by default) restores OPA after a restart or an out-of-band change, and logs it as `policy.drift_repaired`.

### Admin API

| Method and path | Permission |
|---|---|
| `GET /v1/me` | any authenticated caller |
| `GET /v1/admin/policies`, `/policies/active`, `/policies/{v}` | policy:read |
| `POST /v1/admin/policies` `{"rego": "...", "notes": "..."}` | policy:write |
| `POST /v1/admin/policies/{v}/activate` | policy:activate |
| `GET/POST /v1/admin/api-keys`, `POST /v1/admin/api-keys/{id}/revoke` | apikey:manage |
| `GET/PUT /v1/admin/license` (enterprise module) | license:manage |
| `GET /v1/admin/security-events?type=&severity=&since=&limit=` | audit:read |
| `GET /v1/admin/audit-events?limit=` | audit:read |

### Projects

| Project | Role |
|---|---|
| `Aegis.Api` | Host: API-key + OIDC auth, RBAC, admin API, `/health`, `seed-dev` |
| `Aegis.Gateway` | `ChatCompletionPipeline`, YARP provider forwarding, OpenAI wire format, SSE |
| `Aegis.Security` | Presidio client, secret detector, merging, pseudonym vault, redactor, API-key codec |
| `Aegis.Policy` | OPA client (`IPolicyEngine`), policy versioning, sync and version guard |
| `Aegis.Providers` | Provider endpoints the gateway forwards to (Ollama, vLLM, Amazon Bedrock), wire protocols, SigV4, provider health |
| `Aegis.Audit` | Prompt fingerprinting |
| `ee/src/Aegis.Enterprise` | Enterprise module: makes the license decide the edition, license admin API |
| `ee/src/Aegis.Licensing` | License verification, renewal and feature checks |
| `Aegis.Infrastructure` | PostgreSQL (EF Core): tenants, keys, routes, policy versions, audit, security events |
| `Aegis.Contracts` | Shared models and abstractions |

The license server that sells (Paddle or Stripe), signs and revokes licenses is vendor-side and lives in a separate, private
repository. It is not part of Aegis and is never shipped to customers.

## Licensing

```
Paddle ─► license server ── signed token (ES256) ──► Aegis: verify with embedded public key ─► Postgres (license_state)
             ▲                                          │
             └──────── license key + deployment id ─────┘   hourly; the token works offline until it expires
```

### Editions

| | Community | Professional | Enterprise |
|---|---|---|---|
| Price | Free forever, no license | Subscription: [buy online](https://licence.miracle-forge-vpn.uk/pay) | By contract (license issued by hand) |
| Gateway requests | Unlimited | Unlimited | Unlimited |
| PII detection and redaction, secret blocking, allow / block / edit, audit | ✓ | ✓ | ✓ |
| Callers | API keys | + people through Keycloak (`team_management`) | same |
| Providers | Ollama, OpenAI (planned) | + vLLM, Amazon Bedrock (`more_providers`) | same |
| Policies | The bundled policy | + your own OPA policies (`advanced_policies`) | same |
| Administrators creating API keys | 1 | Many (`multiple_administrators`) | same |
| Tenants that can get API keys | 1 | 1 | Many (`multi_tenant`) |
| Deployments per license | n/a | 3 | 10, or as agreed |

Anything outside the edition answers 403 `feature_not_licensed`. Features that licenses already carry, but that are not
built or not enforced on their own yet, are marked in [LicenseFeature.cs](ee/src/Aegis.Licensing/LicenseFeature.cs).

### Getting a license

Buy Professional at **[licence.miracle-forge-vpn.uk/pay](https://licence.miracle-forge-vpn.uk/pay)**. Payment is
handled by Paddle. Right after it, the page shows the license key (`aegl_...`) once: copy it then. Give it to Aegis
with the license server's address:

```bash
Aegis__Licensing__ServerUrl=https://licence.miracle-forge-vpn.uk
Aegis__Licensing__LicenseKey=aegl_...
```

The key is a secret, like a password. Aegis exchanges it for a token when it starts, before it accepts requests, and renews
the token hourly. One license covers up to 3 deployments; the subscription renews automatically, and cancelling it ends the
license at the end of the paid period.

### Open core: `src/` and `ee/`

- **`src/`** is Aegis Community. It builds and runs on its own. The Community limits are in
  [CommunityEdition.cs](src/Aegis.Contracts/Editions/CommunityEdition.cs), behind the `IEdition` interface.
- **`ee/`** is the enterprise module, under its own license ([ee/README.md](ee/README.md)). It holds license
  verification and renewal, the edition that reads the license (`LicensedEdition`), and the license admin API.
- **Build:** the API includes `ee/` when the folder exists. Without it, or with `-p:AegisEdition=community`, the
  build is Community-only and contains no code from `ee/`.
- **Dependencies:** code in `src/` never references `ee/`. Code in `ee/` may reference `src/`.

A license never weakens security. When one lapses, Aegis falls back to Community: existing API keys keep working, and
sign-in, the admin API, audit, key revocation, and policy activation and rollback are not affected. A custom policy that
is already active stays active.

In Community, the first administrator to create an API key takes the seat. To hand it over:
`dotnet run --project src/Aegis.Api -- reset-administrator`.

### How verification works

- **Token:** a compact JWS, ES256 only, bound to one deployment. The deployment id is created in the database on first start, so replicas share it.
- **Trust:** public keys are compiled into `Aegis.Licensing` (`ee/src/Aegis.Licensing/Keys/Production/<kid>.pem`). They are not configurable, or anyone could sign their own license. A private key in that folder stops startup.
- **Expiry:** valid → grace (everything works, `/health` is Degraded) → expired (Community, `/health` is Degraded). The grace period is part of the signed token.
- **License server unreachable:** the installed token keeps working until it expires, 14 days plus 7 days of grace by default.
- **Revoked:** the token is dropped at the next renewal. A suspended or expired license gets no new token, and the installed one runs out.
- **Air-gapped:** read `deployment_id` from `GET /v1/admin/license`, get an offline token from the vendor, and install it with `PUT /v1/admin/license` `{"token": "..."}`. Offline tokens cannot be revoked before they expire.
- **Development:** Debug builds in the Development environment run fully licensed (`Aegis:Licensing:DevelopmentLicense`; set it to `false` to try Community). Release builds do not contain that code.

```powershell
# Customer side
dotnet user-secrets set "Aegis:Licensing:ServerUrl" "https://licence.miracle-forge-vpn.uk" --project src/Aegis.Api
dotnet user-secrets set "Aegis:Licensing:LicenseKey" "aegl_..." --project src/Aegis.Api
```

### Signing keys

Licenses are signed by the vendor's license server. Its public keys go in
`ee/src/Aegis.Licensing/Keys/Production/<kid>.pem`. Only public keys belong in this repository: `*.private.pem` is
ignored by git, and a private key in that folder stops startup. To rotate the signing key, ship Aegis with both public
keys first, then switch the server to the new one.

## Secrets from your own vault

Aegis can read its secrets from your Azure Key Vault or AWS account instead of environment variables. This works in
every edition. Typical secrets are the database connection string, the license key, the OPA token, the vLLM API key and the Bedrock API key.

Aegis never stores cloud credentials. It uses the identity it runs as: a managed identity or workload identity on
Azure, or the IAM role of the instance, task or pod on AWS. You grant that identity read access. Only the vault's
location goes in configuration, under `Aegis:Secrets`.

**Azure Key Vault.** Key Vault secret names cannot contain `:`, so use `--` instead.

| Setting | Meaning |
|---|---|
| `Aegis:Secrets:AzureKeyVault:Uri` | The vault, e.g. `https://contoso-aegis.vault.azure.net/` (https only) |
| `Aegis:Secrets:AzureKeyVault:Prefix` | Optional. With `aegis-prod`, only secrets named `aegis-prod--...` are read, without the prefix, so one vault can serve several installations. |
| `Aegis:Secrets:AzureKeyVault:ManagedIdentityClientId` | Optional client id of a user-assigned managed identity. Empty: `DefaultAzureCredential`. |

Examples of mapped secrets:

- `aegis-prod--ConnectionStrings--Aegis` → `ConnectionStrings:Aegis`
- `aegis-prod--Aegis--Licensing--LicenseKey` → `Aegis:Licensing:LicenseKey`

Give the identity the **Key Vault Secrets User** role on the vault.

**AWS.** Use either source, or both.

| Setting | Meaning |
|---|---|
| `Aegis:Secrets:Aws:Region` | Optional, e.g. `eu-central-1`. Empty: the SDK default (`AWS_REGION`, profile, instance metadata). |
| `Aegis:Secrets:Aws:ParameterStorePath` | A Parameter Store path. With `/aegis/prod`, the parameter `/aegis/prod/ConnectionStrings/Aegis` becomes `ConnectionStrings:Aegis`. Use `SecureString` parameters. |
| `Aegis:Secrets:Aws:SecretsManagerSecretId` | The name or ARN of a Secrets Manager secret holding JSON, e.g. `{"ConnectionStrings":{"Aegis":"..."}}`. |

The IAM role needs these permissions:

- Parameter Store: `ssm:GetParametersByPath` on the path, and `kms:Decrypt` on the key if it is not the AWS-managed key.
- Secrets Manager: `secretsmanager:GetSecretValue` on the secret, and `ssm:GetParameter`. Aegis reads the secret
  through Parameter Store's `/aws/reference/secretsmanager/` path.

For example, with environment variables:

```bash
Aegis__Secrets__AzureKeyVault__Uri=https://contoso-aegis.vault.azure.net/
Aegis__Secrets__AzureKeyVault__Prefix=aegis-prod
# or
Aegis__Secrets__Aws__ParameterStorePath=/aegis/prod
```

**Precedence and failures**

- **Precedence:** vault values override every other source: appsettings, user-secrets, environment variables and
  command-line arguments.
- **Failures:** if a configured vault cannot be read, Aegis does not start. The error names the vault and the
  permission to grant. It never contains a secret value.
- **Rotation:** secrets are read once, at startup. Restart Aegis after rotating one.

On Kubernetes, the [External Secrets Operator](https://external-secrets.io) or the Secrets Store CSI driver can sync
the same vaults into environment variables instead. Aegis then needs no `Aegis:Secrets` settings.

## Running locally

Prerequisites: the .NET 10 SDK, Docker, the `dotnet-ef` tool and a PostgreSQL 15+ instance (`localhost:5432`).

```powershell
# 1. Database (password in user-secrets, never in appsettings)
dotnet user-secrets set "ConnectionStrings:Aegis" "Host=localhost;Port=5432;Database=aegis;Username=postgres;Password=<password>" --project src/Aegis.Api
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef database update -p src/Aegis.Infrastructure -s src/Aegis.Api

# 2. OPA token (shared by OPA and Aegis; .env is gitignored)
$token = python -c "import secrets;print(secrets.token_urlsafe(36))"
"AEGIS_OPA_TOKEN=$token" | Out-File -Encoding ascii .env
dotnet user-secrets set "Aegis:Policy:Opa:Token" $token --project src/Aegis.Api

#    Ollama, Presidio, OPA and Keycloak (first start downloads several GB)
docker compose up -d
docker exec aegis-ollama ollama pull llama3.2:1b

# 3. Dev tenant, route "chat-default" and an API key (printed once)
dotnet run --project src/Aegis.Api -- seed-dev

# 4. Run, then try the requests in src/Aegis.Api/Aegis.Api.http
dotnet run --project src/Aegis.Api
```

Keycloak (`http://localhost:8080`, admin console login `admin` / `admin`) imports the `aegis` realm with four demo
users:

| User | Password | Role | Tenant |
|---|---|---|---|
| `alice` | `alice-dev` | aegis-admin | dev |
| `bob` | `bob-dev` | aegis-user | dev |
| `carol` | `carol-dev` | aegis-auditor | none |
| `dave` | `dave-dev` | none | dev |

To get a token for development (the password grant is enabled only on the dev client `aegis-cli`):

```powershell
$tok = (Invoke-RestMethod -Method Post http://localhost:8080/realms/aegis/protocol/openid-connect/token -Body @{
  grant_type="password"; client_id="aegis-cli"; client_secret="aegis-cli-dev-secret"; username="bob"; password="bob-dev" }).access_token
Invoke-RestMethod http://localhost:5146/v1/me -Headers @{ Authorization = "Bearer $tok" }
```

```powershell
curl http://localhost:5146/v1/chat/completions -H "Authorization: Bearer aeg_..." -H "Content-Type: application/json" `
  -d '{"model":"chat-default","messages":[{"role":"user","content":"Greet John Smith (john@acme.com)"}]}' -i
```

Response headers `x-aegis-request-action` and `x-aegis-response-action` show what Aegis did, and
`x-aegis-request-id` matches `audit_events.request_id`.

**Optional services:**

- **vLLM** needs an NVIDIA GPU: run `docker compose --profile gpu up -d vllm`, then set `Aegis__Providers__Vllm__Enabled=true`.
- **Amazon Bedrock**: see [Amazon Bedrock](#amazon-bedrock).
- **Presidio** can be switched off for development with `Aegis__Security__Presidio__Enabled=false`. Only the secret detector runs then.

## Amazon Bedrock

Aegis talks to Bedrock through the [Converse API](https://docs.aws.amazon.com/bedrock/latest/APIReference/API_runtime_Converse.html),
so one route works for every text model Bedrock serves: Anthropic Claude, Amazon Nova, Meta Llama, Mistral and others.
Prompts are inspected, pseudonymized and judged before they leave, as with every provider. Bedrock needs the
`more_providers` license feature.

| Setting (`Aegis:Providers:Bedrock:`) | Meaning |
|---|---|
| `Enabled` | `false` by default. |
| `Region` | Required, e.g. `eu-central-1`. There is no fallback to `AWS_REGION`, because the region decides where prompts are processed. Cross-region inference profiles (`eu.…`, `us.…`) may still move a request within their geography. |
| `BaseUrl` | Optional runtime endpoint, e.g. a VPC interface endpoint or a FIPS endpoint. Default: `https://bedrock-runtime.{Region}.amazonaws.com`. |
| `ControlPlaneUrl` | Optional control-plane endpoint for health and model listing. Default: `https://bedrock.{Region}.amazonaws.com`. |
| `ApiKey` | Optional [Bedrock API key](https://docs.aws.amazon.com/bedrock/latest/userguide/api-keys.html), sent as a bearer token. Keep it in user-secrets or a vault. |
| `Profile` | Optional named AWS profile. Do not set it together with `ApiKey`. |
| `RequestTimeout` | Default `00:05:00`. |

**Credentials.** Without `ApiKey`, every request is signed with SigV4. The credentials come from the AWS SDK: from
`Profile` if it is set, otherwise from the default chain (environment variables, IRSA / web identity, ECS task role,
EC2 instance profile, SSO). Aegis stores no AWS credentials. Prefer an IAM role in production, because it rotates on
its own. The role needs:

- `bedrock:InvokeModel` on the models and inference profiles that routes use. Converse is authorized as InvokeModel.
- `bedrock:ListFoundationModels`, for `/health`. A failing check marks Bedrock Degraded and does not affect other providers.

**Routes.** `provider_model` is a model ID, an inference profile ID or an ARN:

```sql
INSERT INTO model_routes (id, alias, provider, provider_model, is_enabled)
VALUES (gen_random_uuid(), 'claude', 'bedrock', 'eu.anthropic.claude-sonnet-4-5-20250929-v1:0', true);
```

```bash
Aegis__Providers__Bedrock__Enabled=true
Aegis__Providers__Bedrock__Region=eu-central-1
```

**Mapping.** System messages become Converse `system` blocks. Consecutive messages from the same role are merged,
because Converse requires turns to alternate. `max_tokens`, `temperature`, `top_p` and `stop` map to
`inferenceConfig`. Only text comes back: reasoning blocks are dropped. Stop reasons are translated: `end_turn` →
`stop`, `max_tokens` → `length`, `guardrail_intervened` → `content_filter`. Bedrock error bodies are never logged or
returned, because they can quote the prompt. Only the AWS error type is logged (e.g. `AccessDeniedException`,
`ThrottlingException`).

## Tests

```powershell
dotnet test --solution Aegis.slnx       # unit + persistence tests (persistence needs Docker)

# Community-only API build: no code from ee/
dotnet build src/Aegis.Api -p:AegisEdition=community

# Rego policy tests
docker run --rm -v "${PWD}/policies:/policies:ro" openpolicyagent/opa:latest test /policies -v

# Opt-in: real completions against Ollama
$env:AEGIS_LIVE_OLLAMA_URL = 'http://localhost:11434'
dotnet test --project tests/Aegis.Providers.Tests --filter-trait "Category=Live"
```

The persistence tests start a throwaway `postgres:17-alpine` container with Testcontainers and never touch your
development database. They also fail if the EF model has changed without a migration.

## Changing the schema

```powershell
dotnet ef migrations add <Name> -p src/Aegis.Infrastructure -s src/Aegis.Api -o Persistence/Migrations
```

## Deploying the image

Two images are published to GitHub Container Registry for `linux/amd64` and `linux/arm64`:

| Image | What it is |
|---|---|
| `ghcr.io/newmastersg/aegis-community` | The gateway and admin API (Aegis Community). Port 8080. |
| `ghcr.io/newmastersg/aegis-console` | The admin console: the Angular build on nginx. Port 8080. Optional. |

```bash
docker pull ghcr.io/newmastersg/aegis-community:latest    # latest release
docker pull ghcr.io/newmastersg/aegis-console:latest
```

The console needs to know where the gateway is: set `AEGIS_API_URL` to its address as seen from the console container
(scheme, host and port, no path; default `http://aegis:8080`). nginx forwards only `/v1/admin/`, `/v1/me` and `/health`
there, so the console never exposes the data plane. Run both images with the same tag.

```bash
docker run -d -p 5147:8080 -e AEGIS_API_URL=http://aegis:8080 ghcr.io/newmastersg/aegis-console:latest
```

Both images get the same tags:

| Tag | What it is |
|---|---|
| `latest`, `1.2.3`, `1.2` | Releases (a `v1.2.3` git tag) |
| `edge` | The latest commit on `main` that passed CI |
| `sha-<commit>` | One specific commit on `main` |

Every image carries a signed build provenance attestation:
`gh attestation verify oci://ghcr.io/newmastersg/aegis-community:latest --owner newmasterSG`.

To build it yourself, `docker build -t aegis .` builds the gateway with the enterprise module. Add `--build-arg AEGIS_EDITION=community` to
build Aegis Community with no code from `ee/`. The image is a Release build, so it never contains the development
license, and it listens on port 8080 as a non-root user.

The gateway never changes the database schema on startup, so replicas that roll out together cannot race on it. Apply
migrations first, with the same configuration, as a one-shot job (an init container or a Kubernetes Job):

```bash
docker run --rm -e ConnectionStrings__Aegis="..." ghcr.io/newmastersg/aegis-community:latest migrate
```

`migrate` applies the schema and the data migrations (policy upgrades included), then exits. It needs a database role
that may run DDL. The gateway itself does not.

## License

- Everything outside `ee/` (Aegis Community) is under the [Apache License 2.0](LICENSE).
- Everything in `ee/` is under the [Elastic License 2.0](ee/LICENSE). See [ee/README.md](ee/README.md).
