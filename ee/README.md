# Aegis Enterprise module (`ee/`)

This folder holds the code for the paid editions, Aegis Professional and Aegis Enterprise. Everything outside it is
Aegis Community.

> **License:** everything in this folder is under the **Elastic License 2.0** ([LICENSE](LICENSE)), not under the
> Apache License 2.0 that covers the rest of the repository. You may read, run and modify it, but you may not offer it
> as a hosted or managed service, and you may not remove, disable or work around the license key checks. The paid
> features need a valid Aegis license.

## What is here

| Project | Contents |
|---|---|
| `src/Aegis.Enterprise` | The module the API host loads: `AddAegisEnterprise()` and `MapAegisEnterprise()`. It registers licensing, puts `LicensedEdition` in place of `CommunityEdition`, and maps `GET/PUT /v1/admin/license`. |
| `src/Aegis.Licensing` | License tokens (ES256 JWS), verification against compiled-in public keys, renewal from the license server, `LicenseFeature`, and `LicensedEdition`. The vendor's license server (a separate, private repository) also uses it, for the token format and feature names. |
| `tests/Aegis.Licensing.Tests` | Tests for all of the above. |

## How it plugs into core

- **The edition interface.** Core asks `IEdition` (in `src/Aegis.Contracts/Editions`) before anything that depends on
  the edition. Those checks are: people on the gateway, non-Community providers, policy authoring, more administrators
  and more tenants.
- **Community by default.** Core registers `CommunityEdition`, which has the Community limits.
- **The licensed edition.** This module replaces it with `LicensedEdition`. For each paid feature in the license,
  `LicensedEdition` lifts the matching Community limit. Without a usable license it behaves like Community.
- **The build switch.** `src/Aegis.Api` references `src/Aegis.Enterprise` only when this folder exists, and then
  defines `AEGIS_EE`. To build without it, use `dotnet build src/Aegis.Api -p:AegisEdition=community`, or remove the folder.

## Rules

- **Core does not depend on `ee/`.** Code in `src/` never references `ee/`; code here may reference `src/`. Core
  must build, run and pass its tests without this folder.
- **Security is never paid.** The license never weakens security. Inspection, redaction, secret blocking, policy
  enforcement, audit, key revocation and policy rollback stay in core and do not depend on the edition.
- **Paid features live here.** A new paid feature goes in this folder, behind `IEdition` or another extension point
  in core. Candidates are the features that licenses already name but that are not built yet: SAML/SCIM (`sso`),
  `siem`, `mcp_gateway`, `agent_identity`, `high_availability`, `advanced_audit` and `advanced_routing`.
