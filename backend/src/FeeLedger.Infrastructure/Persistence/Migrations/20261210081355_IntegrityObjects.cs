using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FeeLedger.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database objects EF cannot model: case-insensitive uniqueness, search indexes, append-only (immutability)
    /// triggers, the deferred admission-totals consistency trigger and the derived balances view.
    /// See docs/DATABASE_DESIGN.md §3.
    /// </summary>
    public partial class IntegrityObjects : Migration
    {
        private static readonly string[] AppendOnlyTables =
            { "payments", "payment_reversals", "students", "student_courses", "course_fee_history" };

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- case-insensitive uniqueness (A-15)
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_branches_name_ci ON branches (lower(name));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_programs_name_ci ON programs (lower(name));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_courses_program_name_ci ON courses (program_id, lower(name));");

            // ---- student search (prefix btree; '%q%' search falls back to scan, fine at this scale)
            migrationBuilder.Sql("CREATE INDEX ix_students_mobile_prefix ON students (mobile text_pattern_ops);");
            migrationBuilder.Sql("CREATE INDEX ix_students_name_ci_prefix ON students (lower(name) text_pattern_ops);");

            // ---- immutability: payments, reversals, students, snapshot lines, fee history are append-only
            migrationBuilder.Sql("""
                CREATE FUNCTION forbid_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION '% on % is not allowed: this table is an append-only financial record', TG_OP, TG_TABLE_NAME
                    USING ERRCODE = 'P0001';
                END $$;
                """);
            foreach (var t in AppendOnlyTables)
            {
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_update_delete BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION forbid_mutation();");
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_truncate BEFORE TRUNCATE ON {t} FOR EACH STATEMENT EXECUTE FUNCTION forbid_mutation();");
            }

            // ---- cross-row invariant: students totals == sum of snapshot lines (checked at COMMIT)
            migrationBuilder.Sql("""
                CREATE FUNCTION check_student_totals() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE sid bigint; s students%ROWTYPE; n bigint; f bigint; d bigint; p bigint;
                BEGIN
                  IF TG_TABLE_NAME = 'students' THEN sid := NEW.id; ELSE sid := NEW.student_id; END IF;
                  SELECT * INTO s FROM students WHERE id = sid;
                  SELECT count(*), COALESCE(sum(fee_amount),0), COALESCE(sum(discount_amount),0), COALESCE(sum(payable_amount),0)
                    INTO n, f, d, p FROM student_courses WHERE student_id = sid;
                  IF n = 0 OR f <> s.total_fee OR d <> s.discount_amount OR p <> s.total_payable THEN
                    RAISE EXCEPTION 'Student % fee snapshot is inconsistent (lines: n=%, fee=%, discount=%, payable=%; student: fee=%, discount=%, payable=%)',
                      sid, n, f, d, p, s.total_fee, s.discount_amount, s.total_payable USING ERRCODE = '23514';
                  END IF;
                  RETURN NULL;
                END $$;
                """);
            migrationBuilder.Sql("CREATE CONSTRAINT TRIGGER ctrg_students_totals AFTER INSERT ON students DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_student_totals();");
            migrationBuilder.Sql("CREATE CONSTRAINT TRIGGER ctrg_student_courses_totals AFTER INSERT ON student_courses DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_student_totals();");

            // ---- derived balances (no stored running totals): paid = sum of payments that have no reversal
            migrationBuilder.Sql("""
                CREATE VIEW v_student_balances AS
                SELECT s.id AS student_id,
                       s.total_payable,
                       COALESCE(SUM(p.amount) FILTER (WHERE r.id IS NULL), 0)::bigint AS total_paid,
                       (s.total_payable - COALESCE(SUM(p.amount) FILTER (WHERE r.id IS NULL), 0))::bigint AS total_due
                FROM students s
                LEFT JOIN payments p ON p.student_id = s.id
                LEFT JOIN payment_reversals r ON r.payment_id = p.id
                GROUP BY s.id, s.total_payable;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_student_balances;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS ctrg_student_courses_totals ON student_courses;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS ctrg_students_totals ON students;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS check_student_totals();");
            foreach (var t in AppendOnlyTables)
            {
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS trg_{t}_no_truncate ON {t};");
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS trg_{t}_no_update_delete ON {t};");
            }
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS forbid_mutation();");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_students_name_ci_prefix;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_students_mobile_prefix;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_courses_program_name_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_programs_name_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_branches_name_ci;");
        }
    }
}
