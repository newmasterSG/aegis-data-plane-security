# OPA's own API authorization (loaded by OPA at startup with --authorization=basic).
# Only Aegis, presenting AEGIS_OPA_TOKEN as a bearer token, may query decisions or read/replace policies.
# Without this, anything that can reach port 8181 could swap the gateway policy for "allow everything".
package system.authz

default allow := false

# Liveness probes stay anonymous.
allow if input.path == ["health"]

allow if {
	token := opa.runtime().env.AEGIS_OPA_TOKEN
	count(token) >= 32
	input.identity == token
}
