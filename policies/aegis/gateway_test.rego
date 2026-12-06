# Run: docker run --rm -v "${PWD}/policies:/policies:ro" openpolicyagent/opa:latest test /policies -v
package aegis.gateway_test

import data.aegis.gateway

caller := {
	"tenant_id": "t1", "tenant": "dev", "principal_type": "api_key", "subject": "k1",
	"api_key_id": "k1", "roles": [], "permissions": ["chat:invoke"],
}

route := {"model": "chat-default", "provider": "ollama", "provider_model": "llama3.2:1b"}

req(findings) := {"direction": "request", "caller": caller, "route": route, "findings": findings}

test_clean_request_is_allowed if {
	gateway.decision == {"action": "allow", "reasons": [], "redact": []} with input as req([])
}

test_secret_blocks if {
	d := gateway.decision with input as req([{"type": "AWS_ACCESS_KEY_ID", "category": "secret", "count": 1, "max_score": 0.95}])
	d.action == "block"
	d.reasons == ["secret detected: AWS_ACCESS_KEY_ID"]
}

test_prompt_injection_blocks_request if {
	d := gateway.decision with input as req([{"type": "INSTRUCTION_OVERRIDE", "category": "prompt_injection", "count": 1, "max_score": 0.9}])
	d.action == "block"
	d.reasons == ["prompt injection detected: INSTRUCTION_OVERRIDE"]
}

test_prompt_injection_in_response_is_allowed if {
	d := gateway.decision with input as object.union(req([{"type": "INSTRUCTION_OVERRIDE", "category": "prompt_injection", "count": 1, "max_score": 0.9}]), {"direction": "response"})
	d.action == "allow"
}

test_restricted_pii_blocks if {
	d := gateway.decision with input as req([{"type": "CREDIT_CARD", "category": "pii", "count": 1, "max_score": 1.0}])
	d.action == "block"
}

test_ordinary_pii_is_pseudonymized if {
	d := gateway.decision with input as req([
		{"type": "PERSON", "category": "pii", "count": 1, "max_score": 0.85},
		{"type": "EMAIL_ADDRESS", "category": "pii", "count": 2, "max_score": 1.0},
	])
	d.action == "redact"
	d.redact == ["EMAIL_ADDRESS", "PERSON"]
	d.reasons == ["PII pseudonymized: EMAIL_ADDRESS", "PII pseudonymized: PERSON"]
}

test_block_wins_over_redact if {
	d := gateway.decision with input as req([
		{"type": "PERSON", "category": "pii", "count": 1, "max_score": 0.85},
		{"type": "GITHUB_TOKEN", "category": "secret", "count": 1, "max_score": 0.99},
	])
	d.action == "block"
	d.redact == []
}

test_passthrough_permission_allows_ordinary_pii if {
	c := object.union(caller, {"permissions": ["chat:invoke", "pii:allow"]})
	d := gateway.decision with input as object.union(req([{"type": "PERSON", "category": "pii", "count": 1, "max_score": 0.85}]), {"caller": c})
	d.action == "allow"
}

test_passthrough_permission_still_blocks_restricted_pii if {
	c := object.union(caller, {"permissions": ["chat:invoke", "pii:allow"]})
	d := gateway.decision with input as object.union(req([{"type": "US_SSN", "category": "pii", "count": 1, "max_score": 0.85}]), {"caller": c})
	d.action == "block"
}

test_missing_invoke_permission_blocks if {
	c := object.union(caller, {"permissions": []})
	d := gateway.decision with input as object.union(req([]), {"caller": c})
	d.action == "block"
	d.reasons == ["caller lacks permission chat:invoke"]
}

test_response_pii_is_redacted if {
	d := gateway.decision with input as object.union(req([{"type": "PHONE_NUMBER", "category": "pii", "count": 1, "max_score": 0.75}]), {"direction": "response"})
	d.action == "redact"
	d.reasons == ["PII redacted: PHONE_NUMBER"]
}
