using Npgsql;

namespace FeeLedger.Integration.Tests;

/// <summary>Verifies, against real PostgreSQL, that the migrations produce the schema and integrity rules the design requires.</summary>
[Collection("db")]
public class SchemaIntegrityTests(DbFixture fx)
{
    private NpgsqlDataSource Db => fx.Db;

    [Fact]
    public async Task Migrations_create_all_tables_view_and_seed_the_singleton_allocator()
    {
        var tables = new[] { "branches", "branch_code_allocator", "receipt_counters", "programs", "courses", "course_fee_history",
                             "students", "student_courses", "payments", "payment_reversals" };
        foreach (var t in tables)
            (await Db.Scalar<bool>("SELECT to_regclass($1) IS NOT NULL", "public." + t)).Should().BeTrue($"table {t} must exist");
        (await Db.Scalar<bool>("SELECT to_regclass('public.v_student_balances') IS NOT NULL")).Should().BeTrue();
        (await Db.Scalar<int>("SELECT count(*) FROM branch_code_allocator")).Should().Be(1);
        (await Db.Scalar<int>("SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(2);
    }

    [Fact]
    public async Task No_postgres_sequence_is_used_for_receipts()
    {
        // identity columns own sequences for surrogate ids only; nothing receipt-related may be a sequence
        var names = new List<string>();
        await using var cmd = Db.CreateCommand("SELECT sequencename FROM pg_sequences WHERE schemaname='public'");
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) names.Add(r.GetString(0));
        names.Should().NotContain(n => n.Contains("receipt"));
        (await Db.Scalar<bool>("SELECT bool_and(column_default IS NULL) FROM information_schema.columns WHERE table_name='payments' AND column_name IN ('receipt_number','receipt_seq')"))
            .Should().BeTrue("receipt columns have no DB-generated default (no nextval)");
    }

    // ---------- receipts ----------
    [Fact]
    public async Task Receipt_numbers_are_branch_prefixed_and_sequential_per_branch()
    {
        var b1 = await Db.Branch(); var b2 = await Db.Branch();
        var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b1, pid, courses, new[] { 1000L });
        var p1 = await Db.Payment(s, b1, 100); var p2 = await Db.Payment(s, b1, 100); var p3 = await Db.Payment(s, b2, 100);
        var code1 = (await Db.Scalar<string>("SELECT code FROM branches WHERE id=$1", b1)).Trim();
        var code2 = (await Db.Scalar<string>("SELECT code FROM branches WHERE id=$1", b2)).Trim();
        p1.receipt.Should().Be(code1 + "0000001");
        p2.receipt.Should().Be(code1 + "0000002");
        p3.receipt.Should().Be(code2 + "0000001");           // other branch starts at 1 with its own prefix
        p1.receipt.Length.Should().Be(10);
    }

    [Fact]
    public async Task Rolled_back_payment_does_not_consume_a_receipt_number()
    {
        var b = await Db.Branch();
        var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b, pid, courses, new[] { 1000L });
        await Db.Payment(s, b, 100);                                     // seq 1

        await using (var conn = await Db.OpenConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await using var inc = new NpgsqlCommand("UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id=@b RETURNING last_seq", conn, tx);
            inc.Parameters.AddWithValue("b", b);
            ((long)(await inc.ExecuteScalarAsync())!).Should().Be(2);    // would-be number 2 ...
            await tx.RollbackAsync();                                    // ... payment failed -> rollback
        }
        (await Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id=$1", b)).Should().Be(1);
        var next = await Db.Payment(s, b, 100);
        next.receipt.Should().EndWith("0000002");                        // no gap
    }

    [Fact]
    public async Task Concurrent_counter_increments_on_one_branch_are_gapless_and_unique()
    {
        var b = await Db.Branch();
        var (pid, courses) = await Db.Program(100000);
        var students = new List<long>();
        for (int i = 0; i < 10; i++) students.Add(await Db.Student(b, pid, courses, new[] { 100000L }));

        var tasks = Enumerable.Range(0, 100).Select(i => Task.Run(() => Db.Payment(students[i % 10], b, 10))).ToArray();
        var results = await Task.WhenAll(tasks);

        results.Select(r => r.receipt).Distinct().Should().HaveCount(100);
        var seqs = new List<long>();
        await using (var cmd = Db.CreateCommand("SELECT receipt_seq FROM payments WHERE branch_id=$1 ORDER BY receipt_seq") )
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = b });
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) seqs.Add(r.GetInt64(0));
        }
        seqs.Should().Equal(Enumerable.Range(1, 100).Select(i => (long)i));      // exactly 1..100
        (await Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id=$1", b)).Should().Be(100);
    }

    [Fact]
    public async Task Counter_cannot_exceed_seven_digits()
    {
        var b = await Db.Branch();
        await Db.Exec("UPDATE receipt_counters SET last_seq = 9999999 WHERE branch_id=$1", b);
        await Db.ShouldFail("23514", "UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id=$1", b);
        (await Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id=$1", b)).Should().Be(9999999);
    }

    [Fact]
    public async Task Receipt_uniqueness_and_format_constraints()
    {
        var b = await Db.Branch();
        var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b, pid, courses, new[] { 1000L });
        var (_, receipt) = await Db.Payment(s, b, 100);
        const string ins = "INSERT INTO payments (student_id, branch_id, receipt_seq, receipt_number, amount, method, received_at) VALUES ($1,$2,$3,$4,$5,$6,now())";
        await Db.ShouldFail("23505", ins, s, b, 1L, receipt, 10L, "CASH");                         // duplicate receipt_number (and seq)
        var code = receipt[..3];
        // (a duplicate (branch, seq) necessarily repeats the receipt number too - the CHECK ties them together - so UNIQUE(receipt_number) above already covers it)
        await Db.ShouldFail("23514", ins, s, b, 5L, code + "0000006", 10L, "CASH");                // number does not match seq
        await Db.ShouldFail("23514", ins, s, b, 6L, code + "000006", 10L, "CASH");                 // 9 digits
        await Db.ShouldFail("23514", ins, s, b, 7L, code + "00000A7", 10L, "CASH");               // non-digit
        await Db.ShouldFail("23514", ins, s, b, 8L, code + "0000008", 0L, "CASH");                // amount must be > 0
        await Db.ShouldFail("23514", ins, s, b, 9L, code + "0000009", 10L, "CHEQUE");              // unknown method
    }

    // ---------- admission snapshot ----------
    [Fact]
    public async Task Student_without_snapshot_lines_is_rejected_at_commit()
    {
        var b = await Db.Branch(); var (pid, _) = await Db.Program(1000);
        await Db.ShouldFail("23514",
            "INSERT INTO students (name, mobile, branch_id, program_id, discount_percent, total_fee, discount_amount, total_payable) VALUES ('X','01712345678',$1,$2,0,1000,0,1000)", b, pid);
    }

    [Fact]
    public async Task Student_totals_must_equal_sum_of_snapshot_lines()
    {
        var b = await Db.Branch(); var (pid, courses) = await Db.Program(1000, 2000);
        var act = () => Db.Student(b, pid, courses, new[] { 1000L, 2000L }, discount: 300, lineDiscounts: new[] { 100L, 100L }); // lines sum 200, student says 300
        var ex = await Assert.ThrowsAnyAsync<PostgresException>(act);
        ex.SqlState.Should().Be("23514");
        // and the consistent version is accepted
        (await Db.Student(b, pid, courses, new[] { 1000L, 2000L }, discount: 300, lineDiscounts: new[] { 100L, 200L })).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Snapshot_line_must_reference_a_course_of_the_students_program()
    {
        var b = await Db.Branch();
        var (p1, c1) = await Db.Program(1000); var (_, c2) = await Db.Program(500);
        var act = () => Db.Student(b, p1, new[] { c1[0], c2[0] }, new[] { 1000L, 500L });   // second course belongs to another program
        (await Assert.ThrowsAnyAsync<PostgresException>(act)).SqlState.Should().Be("23503");
    }

    [Fact]
    public async Task Payable_arithmetic_and_discount_percent_constraints()
    {
        var b = await Db.Branch(); var (pid, _) = await Db.Program(1000);
        const string ins = "INSERT INTO students (name, mobile, branch_id, program_id, discount_percent, total_fee, discount_amount, total_payable) VALUES ('X','01712345678',$1,$2,$3,1000,$4,$5)";
        await Db.ShouldFail("23514", ins, b, pid, 0m, 100L, 950L);        // payable != fee - discount
        await Db.ShouldFail("23514", ins, b, pid, 100.01m, 0L, 1000L);    // percent > 100
        await Db.ShouldFail("23514", ins, b, pid, -1m, 0L, 1000L);        // negative percent
    }

    [Fact]
    public async Task Names_are_case_insensitively_unique_for_branches_programs_and_courses()
    {
        var n = Sql.Unique("Mirpur");
        await Db.Exec("INSERT INTO branches (code, name) VALUES ('998', $1)", n.ToLowerInvariant());
        await Db.ShouldFail("23505", "INSERT INTO branches (code, name) VALUES ('997', $1)", n.ToUpperInvariant());
        var pn = Sql.Unique("Prog");
        var pid = await Db.Scalar<long>("INSERT INTO programs (name) VALUES ($1) RETURNING id", pn);
        await Db.ShouldFail("23505", "INSERT INTO programs (name) VALUES ($1)", pn.ToUpperInvariant());
        await Db.Exec("INSERT INTO courses (program_id, name, fee) VALUES ($1,'Frontend',100)", pid);
        await Db.ShouldFail("23505", "INSERT INTO courses (program_id, name, fee) VALUES ($1,'FRONTEND',100)", pid);
        await Db.ShouldFail("23514", "INSERT INTO courses (program_id, name, fee) VALUES ($1,'Zero',0)", pid);
        await Db.ShouldFail("23514", "INSERT INTO courses (program_id, name, fee) VALUES ($1,'Huge',10000001)", pid);
    }

    [Fact]
    public async Task Branch_code_000_and_non_digits_are_rejected()
    {
        await Db.ShouldFail("23514", "INSERT INTO branches (code, name) VALUES ('000', $1)", Sql.Unique("B"));
        await Db.ShouldFail("23514", "INSERT INTO branches (code, name) VALUES ('1a2', $1)", Sql.Unique("B"));
    }

    // ---------- reversals ----------
    [Fact]
    public async Task A_payment_can_be_reversed_only_once_and_reversal_must_match_the_payment()
    {
        var b = await Db.Branch(); var b2 = await Db.Branch();
        var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b, pid, courses, new[] { 1000L });
        var (pay, _) = await Db.Payment(s, b, 400);
        const string rev = "INSERT INTO payment_reversals (payment_id, branch_id, amount, reason, reversed_at) VALUES ($1,$2,$3,$4,now())";

        await Db.ShouldFail("23503", rev, pay, b, 399L, "wrong amount");        // amount must equal original (composite FK)
        await Db.ShouldFail("23503", rev, pay, b2, 400L, "wrong branch");       // branch must be original payment's branch
        await Db.ShouldFail("23514", rev, pay, b, 400L, "   ");                  // reason mandatory (blank)
        await Db.Exec(rev, pay, b, 400L, "entered twice");                       // first reversal OK
        await Db.ShouldFail("23505", rev, pay, b, 400L, "second attempt");       // second reversal -> unique violation (=> HTTP 409)
    }

    [Fact]
    public async Task Balances_view_excludes_reversed_payments()
    {
        var b = await Db.Branch(); var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b, pid, courses, new[] { 1000L }, discount: 100);       // payable 900
        var (p1, _) = await Db.Payment(s, b, 300); await Db.Payment(s, b, 200);
        async Task<(long paid, long due)> Bal()
        {
            await using var c = Db.CreateCommand("SELECT total_paid, total_due FROM v_student_balances WHERE student_id=$1");
            c.Parameters.Add(new NpgsqlParameter { Value = s });
            await using var r = await c.ExecuteReaderAsync(); await r.ReadAsync(); return (r.GetInt64(0), r.GetInt64(1));
        }
        (await Bal()).Should().Be((500, 400));
        await Db.Exec("INSERT INTO payment_reversals (payment_id, branch_id, amount, reason, reversed_at) VALUES ($1,$2,300,'x',now())", p1, b);
        (await Bal()).Should().Be((200, 700));
    }

    // ---------- immutability ----------
    [Fact]
    public async Task Financial_history_tables_are_append_only()
    {
        var b = await Db.Branch(); var (pid, courses) = await Db.Program(1000);
        var s = await Db.Student(b, pid, courses, new[] { 1000L });
        var (pay, _) = await Db.Payment(s, b, 100);
        await Db.Exec("INSERT INTO payment_reversals (payment_id, branch_id, amount, reason, reversed_at) VALUES ($1,$2,100,'r',now())", pay, b);

        await Db.ShouldFail("P0001", "UPDATE payments SET amount = 1 WHERE id=$1", pay);
        await Db.ShouldFail("P0001", "DELETE FROM payments WHERE id=$1", pay);
        await Db.ShouldFail("P0001", "UPDATE payment_reversals SET reason = 'edited' WHERE payment_id=$1", pay);
        await Db.ShouldFail("P0001", "DELETE FROM payment_reversals WHERE payment_id=$1", pay);
        await Db.ShouldFail("P0001", "UPDATE students SET total_payable = 1 WHERE id=$1", s);
        await Db.ShouldFail("P0001", "DELETE FROM students WHERE id=$1", s);
        await Db.ShouldFail("P0001", "UPDATE student_courses SET fee_amount = 1 WHERE student_id=$1", s);
        await Db.ShouldFail("P0001", "DELETE FROM student_courses WHERE student_id=$1", s);
        await Db.ShouldFail("P0001", "TRUNCATE payments CASCADE");
        await Db.ShouldFail("P0001", "TRUNCATE payment_reversals");
    }

    [Fact]
    public async Task Changing_a_course_fee_never_touches_an_existing_students_snapshot()
    {
        var b = await Db.Branch(); var (pid, courses) = await Db.Program(15000);
        var s = await Db.Student(b, pid, courses, new[] { 15000L }, discount: 1500);
        await Db.Exec("UPDATE courses SET fee = 99999, updated_at = now() WHERE id=$1", courses[0]);   // courses stay editable (price list)
        (await Db.Scalar<long>("SELECT fee_amount FROM student_courses WHERE student_id=$1", s)).Should().Be(15000);
        (await Db.Scalar<long>("SELECT total_payable FROM students WHERE id=$1", s)).Should().Be(13500);
        (await Db.Scalar<long>("SELECT total_due FROM v_student_balances WHERE student_id=$1", s)).Should().Be(13500);
    }
}
