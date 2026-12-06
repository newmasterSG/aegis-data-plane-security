/**
 * The bundled gateway policy (policies/aegis/gateway.rego), used as demo policy content. Keep in sync by hand;
 * it is only sample data for the mock API.
 */
export const BUNDLED_POLICY_REGO = `# Aegis gateway policy: decides allow / block / redact for every prompt (direction "request") and every
# model answer (direction "response").
#
# Input (built by Aegis.Policy.OpaPolicyEngine; never contains prompt text or sensitive values):
#   {
#     "direction": "request" | "response",
#     "caller":   {"tenant_id": "...", "tenant": "dev", "principal_type": "api_key" | "user", "subject": "...",
#                  "api_key_id": "..." | null, "roles": ["aegis-user"], "permissions": ["chat:invoke"]},
#     "route":    {"model": "chat-default", "provider": "ollama", "provider_model": "llama3.2:1b"},
#     "findings": [{"type": "EMAIL_ADDRESS", "category": "pii", "count": 2, "max_score": 1.0}]
#   }
#
# Output (rule "decision"):
#   {"action": "allow" | "block" | "redact", "reasons": [...], "redact": ["EMAIL_ADDRESS", ...]}
#
# "redact" on a request = reversible pseudonymization (the model sees <EMAIL_ADDRESS_1>, the caller gets the real
# value back). On a response = one-way [REDACTED:TYPE].
#
# "permissions" are already RBAC-expanded by Aegis (API key scopes, or Keycloak roles mapped via Aegis:Rbac:Roles).
# Versioning: Aegis stores this policy in PostgreSQL, publishes the active version to OPA and appends
# "policy_version := N". Do not define policy_version here. This file is only the bootstrap (version 1).
package aegis.gateway

# PII so sensitive that it must never leave the company, not even pseudonymized.
restricted_pii := {
	"CREDIT_CARD",
	"US_SSN",
	"US_ITIN",
	"US_BANK_NUMBER",
	"US_PASSPORT",
	"US_DRIVER_LICENSE",
	"UK_NHS",
	"CRYPTO",
}

# Permission that lets a caller send ordinary (non-restricted) PII to models unmodified, e.g. an approved HR
# assistant running on an on-prem model.
pii_passthrough_permission := "pii:allow"

default decision := {"action": "allow", "reasons": [], "redact": []}

decision := {"action": "block", "reasons": sort(block_reasons), "redact": []} if {
	count(block_reasons) > 0
} else := {"action": "redact", "reasons": sort(redact_reasons), "redact": sort(redact_types)} if {
	count(redact_types) > 0
}

# --- block ---------------------------------------------------------------------------------------------------

block_reasons contains "caller lacks permission chat:invoke" if {
	not "chat:invoke" in input.caller.permissions
}

block_reasons contains sprintf("secret detected: %s", [f.type]) if {
	some f in input.findings
	f.category == "secret"
}

# Requests only: an answer that discusses or quotes an injection is not itself an attack on the model. Aegis does
# not report findings from system messages here, because the integrating app writes those.
block_reasons contains sprintf("prompt injection detected: %s", [f.type]) if {
	input.direction == "request"
	some f in input.findings
	f.category == "prompt_injection"
}

block_reasons contains sprintf("restricted PII detected: %s", [f.type]) if {
	some f in input.findings
	f.category == "pii"
	f.type in restricted_pii
}

# --- redact (pseudonymize) -----------------------------------------------------------------------------------

redact_types contains f.type if {
	some f in input.findings
	f.category == "pii"
	not f.type in restricted_pii
	not pii_passthrough
}

redact_reasons contains sprintf("PII %s: %s", [verb, t]) if {
	some t in redact_types
	verb := {"request": "pseudonymized", "response": "redacted"}[input.direction]
}

pii_passthrough if pii_passthrough_permission in input.caller.permissions
`;
