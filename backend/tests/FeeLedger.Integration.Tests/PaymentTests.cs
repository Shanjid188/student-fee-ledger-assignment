namespace FeeLedger.Integration.Tests;

[Collection("db")]
public class PaymentTests(DbFixture fx)
{
    private Api A => new(fx.Factory.CreateClient());

    [Fact]
    public async Task Payment_returns_receipt_and_updated_balance()
    {
        var (s, b) = await A.SimpleStudent(40275);
        var r = await A.Pay(s, b, 10000);
        r.S.Should().Be(201, r.Body?.ToJsonString());
        r.B["receiptNumber"]!.GetValue<string>().Should().MatchRegex("^[0-9]{3}0000001$");
        r.B["totalPaid"]!.GetValue<long>().Should().Be(10000);
        r.B["totalDue"]!.GetValue<long>().Should().Be(30275);
        var d = await A.Get($"/students/{s}");
        d.B["totalPaid"]!.GetValue<long>().Should().Be(10000);
        d.B["payments"]![0]!["status"]!.GetValue<string>().Should().Be("ACTIVE");
    }

    [Fact]
    public async Task Receipts_are_sequential_per_branch_and_each_branch_has_its_own_sequence()
    {
        var (s, b1) = await A.SimpleStudent(1000);
        var b2 = await A.NewBranch();
        var code1 = (await A.Pay(s, b1, 100)).B["receiptNumber"]!.GetValue<string>()[..3];
        var r2 = await A.Pay(s, b1, 100); var r3 = await A.Pay(s, b2, 100);    // b2 receives money for a student admitted at b1
        r2.B["receiptNumber"]!.GetValue<string>().Should().Be(code1 + "0000002");
        r3.B["receiptNumber"]!.GetValue<string>().Should().EndWith("0000001").And.NotStartWith(code1);
        r3.B["branch"]!["id"]!.GetValue<long>().Should().Be(b2);
    }

    [Fact]
    public async Task Overpayment_is_422_and_consumes_no_receipt_number()
    {
        var (s, b) = await A.SimpleStudent(1000);
        (await A.Pay(s, b, 400)).S.Should().Be(201);
        var over = await A.Pay(s, b, 601);
        over.S.Should().Be(422); over.Code.Should().Be("PAYMENT_EXCEEDS_DUE");
        over.B["detail"]!.GetValue<string>().Should().Contain("600");
        var ok = await A.Pay(s, b, 600);                                          // exactly the due is allowed
        ok.S.Should().Be(201);
        ok.B["receiptNumber"]!.GetValue<string>().Should().EndWith("0000002");    // no gap from the failed attempt
        ok.B["totalDue"]!.GetValue<long>().Should().Be(0);
        var none = await A.Pay(s, b, 1);
        none.S.Should().Be(422); none.Code.Should().Be("PAYMENT_EXCEEDS_DUE");
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE student_id = $1", s)).Should().Be(2);
        (await fx.Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id = $1", b)).Should().Be(2);
    }

    [Theory]
    [InlineData(0)] [InlineData(-5)] [InlineData(10.5)]
    public async Task Invalid_amounts_are_422(double amount)
    {
        var (s, b) = await A.SimpleStudent(1000);
        var r = await A.Post($"/students/{s}/payments", new { branchId = b, amount, method = "CASH" });
        r.S.Should().Be(422); r.Code.Should().Be("INVALID_AMOUNT");
    }

    [Fact]
    public async Task Non_numeric_amount_is_400_and_unknown_method_branch_student_are_rejected()
    {
        var (s, b) = await A.SimpleStudent(1000);
        (await A.Send(HttpMethod.Post, $"/students/{s}/payments", new { branchId = b, amount = "abc", method = "CASH" })).S.Should().Be(400);
        (await A.Pay(s, b, 10, "GOLD")).S.Should().Be(422);
        (await A.Pay(s, 99999999, 10)).Code.Should().Be("BRANCH_NOT_FOUND");
        (await A.Pay(99999999, b, 10)).S.Should().Be(404);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE student_id = $1", s)).Should().Be(0);
    }

    [Fact]
    public async Task Future_received_at_is_rejected_but_a_past_one_is_accepted()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var fut = await A.Pay(s, b, 10, receivedAt: DateTimeOffset.UtcNow.AddMinutes(5));
        fut.S.Should().Be(422); fut.Code.Should().Be("RECEIVED_AT_IN_FUTURE");
        var past = await A.Pay(s, b, 10, receivedAt: DateTimeOffset.UtcNow.AddDays(-3));
        past.S.Should().Be(201);
        past.B["receivedAt"]!.GetValue<DateTimeOffset>().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(-3), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Idempotency_key_replays_the_same_receipt_and_rejects_a_different_payload()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var key = Guid.NewGuid();
        var one = await A.Pay(s, b, 100, key: key);
        var two = await A.Pay(s, b, 100, key: key);
        one.S.Should().Be(201); two.S.Should().Be(200);
        two.Headers.GetValues("Idempotent-Replay").Should().Contain("true");
        two.B["receiptNumber"]!.GetValue<string>().Should().Be(one.B["receiptNumber"]!.GetValue<string>());
        (await A.Pay(s, b, 200, key: key)).Code.Should().Be("IDEMPOTENCY_KEY_REUSED");
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE student_id = $1", s)).Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_double_click_with_one_key_creates_one_payment()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var key = Guid.NewGuid();
        var rs = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => A.Pay(s, b, 100, key: key)));
        rs.Count(r => r.S == 201).Should().Be(1);
        rs.Count(r => r.S == 200).Should().Be(9);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE student_id = $1", s)).Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_payments_for_the_same_student_never_exceed_the_due()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var rs = await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => A.Pay(s, b, 100)));
        rs.Count(r => r.S == 201).Should().Be(10);
        rs.Where(r => r.S != 201).Should().OnlyContain(r => r.S == 422 && r.Code == "PAYMENT_EXCEEDS_DUE");
        (await fx.Db.Scalar<long>("SELECT total_paid FROM v_student_balances WHERE student_id = $1", s)).Should().Be(1000);
        (await fx.Db.Scalar<long>("SELECT total_due FROM v_student_balances WHERE student_id = $1", s)).Should().Be(0);
        var seqs = rs.Where(r => r.S == 201).Select(r => long.Parse(r.B["receiptNumber"]!.GetValue<string>()[3..])).OrderBy(x => x).ToArray();
        seqs.Should().Equal(Enumerable.Range(1, 10).Select(i => (long)i));    // gapless, no duplicates
    }

    [Fact]
    public async Task Concurrent_payments_for_different_students_in_one_branch_get_gapless_unique_receipts()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(500);
        var students = new List<long>();
        for (int i = 0; i < 20; i++) students.Add(await A.NewStudent(b, p, c));
        var rs = await Task.WhenAll(students.Select(s => A.Pay(s, b, 100)));
        rs.Should().OnlyContain(r => r.S == 201);
        rs.Select(r => long.Parse(r.B["receiptNumber"]!.GetValue<string>()[3..])).OrderBy(x => x).Should().Equal(Enumerable.Range(1, 20).Select(i => (long)i));
        (await fx.Db.Scalar<long>("SELECT count(DISTINCT receipt_number) FROM payments WHERE branch_id = $1", b)).Should().Be(20);
    }

    [Fact]
    public async Task Mixed_concurrent_load_across_students_and_branches_keeps_every_branch_gapless_and_no_student_overpaid()
    {
        var b1 = await A.NewBranch(); var b2 = await A.NewBranch(); var (p, c) = await A.NewProgram(300);
        var students = new List<long>();
        for (int i = 0; i < 6; i++) students.Add(await A.NewStudent(b1, p, c));
        var tasks = students.SelectMany(s => Enumerable.Range(0, 6).Select(k => A.Pay(s, k % 2 == 0 ? b1 : b2, 100)));   // each student can take only 3
        var rs = await Task.WhenAll(tasks);
        rs.Count(r => r.S == 201).Should().Be(18);
        foreach (var s in students) (await fx.Db.Scalar<long>("SELECT total_paid FROM v_student_balances WHERE student_id = $1", s)).Should().Be(300);
        foreach (var b in new[] { b1, b2 })
        {
            var n = await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE branch_id = $1", b);
            (await fx.Db.Scalar<long>("SELECT max(receipt_seq) FROM payments WHERE branch_id = $1", b)).Should().Be(n);
            (await fx.Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id = $1", b)).Should().Be(n);
        }
    }

    [Fact]
    public async Task Receipt_counter_rolls_back_with_a_failed_payment_transaction_in_the_database()
    {
        // lower-level proof: even a failure AFTER the counter increment (here: a unique-key clash) leaves no gap
        var (s, b) = await A.SimpleStudent(1000);
        var key = Guid.NewGuid();
        (await A.Pay(s, b, 100, key: key)).S.Should().Be(201);
        await fx.Db.ShouldFail("23505", "INSERT INTO payments (student_id, branch_id, receipt_seq, receipt_number, amount, method, received_at, idempotency_key) " +
            "SELECT student_id, branch_id, 1, receipt_number, amount, method, received_at, idempotency_key FROM payments WHERE student_id = $1", s);
        (await fx.Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id = $1", b)).Should().Be(1);
        (await A.Pay(s, b, 100)).B["receiptNumber"]!.GetValue<string>().Should().EndWith("0000002");
    }

    [Fact]
    public async Task Receipt_capacity_exhaustion_is_409_and_rolls_back()
    {
        var (s, b) = await A.SimpleStudent(1000);
        await fx.Db.Exec("UPDATE receipt_counters SET last_seq = 9999999 WHERE branch_id = $1", b);
        var r = await A.Pay(s, b, 100);
        r.S.Should().Be(409); r.Code.Should().Be("RECEIPT_CAPACITY_EXHAUSTED");
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE student_id = $1", s)).Should().Be(0);
    }
}

[Collection("db")]
public class ReversalTests(DbFixture fx)
{
    private Api A => new(fx.Factory.CreateClient());

    [Fact]
    public async Task Reversal_requires_a_reason()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var pid = (await A.Pay(s, b, 100)).Id;
        foreach (var reason in new object?[] { null, "", "   " })
        {
            var r = await A.Post($"/payments/{pid}/reversal", new { reason });
            r.S.Should().Be(422); r.Code.Should().Be("REASON_REQUIRED");
        }
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payment_reversals WHERE payment_id = $1", pid)).Should().Be(0);
    }

    [Fact]
    public async Task Reversal_keeps_the_original_payment_untouched_and_restores_the_due()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var pay = await A.Pay(s, b, 400);
        var before = await fx.Db.Scalar<string>("SELECT row_to_json(p)::text FROM payments p WHERE id = $1", pay.Id);
        var rev = await A.Post($"/payments/{pay.Id}/reversal", new { reason = " Wrong student " });
        rev.S.Should().Be(201, rev.Body?.ToJsonString());
        rev.B["reason"]!.GetValue<string>().Should().Be("Wrong student");
        rev.B["receiptNumber"]!.GetValue<string>().Should().Be(pay.B["receiptNumber"]!.GetValue<string>());
        rev.B["student"]!["totalDue"]!.GetValue<long>().Should().Be(1000);
        (await fx.Db.Scalar<string>("SELECT row_to_json(p)::text FROM payments p WHERE id = $1", pay.Id)).Should().Be(before);
        var d = await A.Get($"/students/{s}");
        d.B["totalPaid"]!.GetValue<long>().Should().Be(0);
        d.B["payments"]![0]!["status"]!.GetValue<string>().Should().Be("REVERSED");
        d.B["reversals"]!.AsArray().Should().HaveCount(1);
        // the freed amount can be paid again, and gets a NEW receipt number (the reversed one is never reused)
        (await A.Pay(s, b, 1000)).B["receiptNumber"]!.GetValue<string>().Should().EndWith("0000002");
    }

    [Fact]
    public async Task Second_reversal_is_409_and_unknown_payment_is_404()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var pid = (await A.Pay(s, b, 100)).Id;
        (await A.Post($"/payments/{pid}/reversal", new { reason = "x" })).S.Should().Be(201);
        var again = await A.Post($"/payments/{pid}/reversal", new { reason = "y" });
        again.S.Should().Be(409); again.Code.Should().Be("ALREADY_REVERSED");
        (await A.Post("/payments/99999999/reversal", new { reason = "x" })).S.Should().Be(404);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payment_reversals WHERE payment_id = $1", pid)).Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_duplicate_reversals_produce_exactly_one_reversal()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var pid = (await A.Pay(s, b, 100)).Id;
        var rs = await Task.WhenAll(Enumerable.Range(0, 15).Select(i => A.Post($"/payments/{pid}/reversal", new { reason = "dup " + i })));
        rs.Count(r => r.S == 201).Should().Be(1);
        rs.Where(r => r.S != 201).Should().OnlyContain(r => r.S == 409 && r.Code == "ALREADY_REVERSED");
        (await fx.Db.Scalar<long>("SELECT count(*) FROM payment_reversals WHERE payment_id = $1", pid)).Should().Be(1);
    }

    [Fact]
    public async Task Payment_and_reversal_racing_on_one_student_always_leave_a_consistent_ledger()
    {
        for (int round = 0; round < 5; round++)
        {
            var (s, b) = await A.SimpleStudent(1000);
            var first = await A.Pay(s, b, 1000);                                  // student fully paid
            // racers: reverse it, and try to pay 1000 again (valid only if the reversal wins the lock first)
            var rev = A.Post($"/payments/{first.Id}/reversal", new { reason = "race" });
            var pays = Enumerable.Range(0, 3).Select(_ => A.Pay(s, b, 1000)).ToArray();
            await Task.WhenAll(pays.Append(rev));
            var paid = await fx.Db.Scalar<long>("SELECT total_paid FROM v_student_balances WHERE student_id = $1", s);
            var due = await fx.Db.Scalar<long>("SELECT total_due FROM v_student_balances WHERE student_id = $1", s);
            paid.Should().BeInRange(0, 1000); due.Should().BeInRange(0, 1000); (paid + due).Should().Be(1000);
            (await rev).S.Should().Be(201);
            // lock order decides: payments that ran before the reversal saw due=0 (422); after it, at most one 1000 fits
            var ok = pays.Count(p => p.Result.S == 201);
            ok.Should().BeLessThanOrEqualTo(1);
            pays.Where(p => p.Result.S != 201).Should().OnlyContain(p => p.Result.S == 422 && p.Result.Code == "PAYMENT_EXCEEDS_DUE");
            paid.Should().Be(ok * 1000L);
            var n = await fx.Db.Scalar<long>("SELECT count(*) FROM payments WHERE branch_id = $1", b);
            (await fx.Db.Scalar<long>("SELECT max(receipt_seq) FROM payments WHERE branch_id = $1", b)).Should().Be(n);
        }
    }
}
