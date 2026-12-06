using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aegis.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Data migration: adds the prompt injection block rule to deployments that were bootstrapped before it existed.
    /// <list type="bullet">
    /// <item>No active policy (fresh database): nothing to do; the bootstrap imports the new bundled policy.</item>
    /// <item>Active policy is the untouched original bundle: a new version with the rule is created and activated,
    /// as the system. The result is byte-for-byte the current <c>policies/aegis/gateway.rego</c>. The policy sync
    /// loop publishes it to OPA on the next start.</item>
    /// <item>Active policy was customized: Aegis cannot merge someone else's policy safely, so the rule is appended
    /// to a copy that is stored as a <b>draft</b> for an administrator to review and activate. OPA validates it then;
    /// until then, the customized policy keeps being enforced unchanged.</item>
    /// <item>Active policy already judges <c>prompt_injection</c>: nothing to do.</item>
    /// </list>
    /// </summary>
    public partial class PromptInjectionPolicy : Migration
    {
        /// <summary>SHA-256 of the policy bundled with the first release, as stored by the bootstrap (LF line ends).</summary>
        internal const string OriginalBundleSha256 = "0412fc7795d76b1a225a2f66aa6c44ddce27a39c0d65caaaa8c5269f202a8a09";

        internal const string ActivatedNotes = "Migration PromptInjectionPolicy: bundled policy upgraded to block prompt injection";

        internal const string DraftNotes =
            "Migration PromptInjectionPolicy: your active policy plus the prompt injection block rule. Review and activate.";

        /// <summary>In the bundled policy the rule sits right before this line.</summary>
        private const string Anchor = "block_reasons contains sprintf(\"restricted PII detected: %s\", [f.type]) if {";

        private const string Rule =
            "# Requests only: an answer that discusses or quotes an injection is not itself an attack on the model. Aegis does\n"
            + "# not report findings from system messages here, because the integrating app writes those.\n"
            + "block_reasons contains sprintf(\"prompt injection detected: %s\", [f.type]) if {\n"
            + "\tinput.direction == \"request\"\n"
            + "\tsome f in input.findings\n"
            + "\tf.category == \"prompt_injection\"\n"
            + "}\n";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($$"""
                DO $migration$
                DECLARE
                    active_row policy_versions%ROWTYPE;
                    new_rego text;
                    next_version integer;
                BEGIN
                    SELECT * INTO active_row FROM policy_versions WHERE status = 'Active';
                    IF NOT FOUND OR active_row.rego LIKE '%prompt_injection%' THEN
                        RETURN;
                    END IF;

                    SELECT max(version) + 1 INTO next_version FROM policy_versions;

                    IF active_row.sha256 = decode('{{OriginalBundleSha256}}', 'hex') THEN
                        new_rego := replace(active_row.rego, $anchor${{Anchor}}$anchor$,
                            $rule${{Rule}}$rule$ || E'\n' || $anchor${{Anchor}}$anchor$);

                        -- Archive first: the partial unique index allows only one active row at any instant.
                        UPDATE policy_versions SET status = 'Archived' WHERE id = active_row.id;
                        INSERT INTO policy_versions (id, version, rego, sha256, status, notes, created_by, activated_by, activated_at)
                        VALUES (gen_random_uuid(), next_version, new_rego, sha256(convert_to(new_rego, 'UTF8')), 'Active',
                            '{{ActivatedNotes}}', 'system', 'system', now());
                    ELSE
                        new_rego := rtrim(active_row.rego, E'\n') || E'\n\n' || $rule${{Rule}}$rule$;
                        INSERT INTO policy_versions (id, version, rego, sha256, status, notes, created_by)
                        VALUES (gen_random_uuid(), next_version, new_rego, sha256(convert_to(new_rego, 'UTF8')), 'Draft',
                            '{{DraftNotes}}', 'system');
                    END IF;
                END
                $migration$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only undoes what is still as this migration left it: a version an administrator has since replaced, or a
            // draft they activated, stays.
            migrationBuilder.Sql($$"""
                DO $migration$
                BEGIN
                    IF EXISTS (SELECT 1 FROM policy_versions WHERE notes = '{{ActivatedNotes}}' AND status = 'Active') THEN
                        DELETE FROM policy_versions WHERE notes = '{{ActivatedNotes}}';
                        UPDATE policy_versions SET status = 'Active'
                        WHERE version = (SELECT max(version) FROM policy_versions
                                         WHERE sha256 = decode('{{OriginalBundleSha256}}', 'hex') AND status = 'Archived');
                    END IF;

                    DELETE FROM policy_versions WHERE notes = '{{DraftNotes}}' AND status = 'Draft';
                END
                $migration$;
                """);
        }
    }
}
