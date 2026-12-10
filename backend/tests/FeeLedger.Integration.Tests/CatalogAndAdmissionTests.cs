namespace FeeLedger.Integration.Tests;

[Collection("db")]
public class CatalogTests(DbFixture fx)
{
    private Api A => new(fx.Factory.CreateClient());

    [Fact]
    public async Task Branch_is_created_with_unique_sequential_codes_and_a_receipt_counter()
    {
        var r1 = await A.Post("/branches", new { name = Sql.Unique("Dhaka") });
        var r2 = await A.Post("/branches", new { name = Sql.Unique("Dhaka") });
        r1.S.Should().Be(201); r2.S.Should().Be(201);
        r1.B["code"]!.GetValue<string>().Should().MatchRegex("^[0-9]{3}$");
        int.Parse(r2.B["code"]!.GetValue<string>()).Should().Be(int.Parse(r1.B["code"]!.GetValue<string>()) + 1);
        (await fx.Db.Scalar<long>("SELECT last_seq FROM receipt_counters WHERE branch_id = $1", r1.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Duplicate_branch_name_is_409_case_insensitively_and_does_not_burn_a_code()
    {
        var name = Sql.Unique("Mirpur");
        var first = await A.Post("/branches", new { name });
        var dup = await A.Post("/branches", new { name = "  " + name.ToUpperInvariant() + " " });
        dup.S.Should().Be(409); dup.Code.Should().Be("DUPLICATE_NAME");
        var next = await A.Post("/branches", new { name = Sql.Unique("Next") });
        int.Parse(next.B["code"]!.GetValue<string>()).Should().Be(int.Parse(first.B["code"]!.GetValue<string>()) + 1);
    }

    [Theory]
    [InlineData("")] [InlineData("   ")] [InlineData(null)]
    public async Task Blank_branch_name_is_422(string? name)
    {
        var r = await A.Post("/branches", new { name });
        r.S.Should().Be(422); r.Code.Should().Be("VALIDATION_ERROR");
    }

    [Fact]
    public async Task Branch_name_over_150_chars_is_422_and_malformed_json_is_400()
    {
        (await A.Post("/branches", new { name = new string('x', 151) })).S.Should().Be(422);
        var bad = await fx.Factory.CreateClient().PostAsync("/branches", new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        ((int)bad.StatusCode).Should().Be(400);
    }

    [Fact]
    public async Task Branch_list_contains_created_branch_with_exact_fields()
    {
        var name = Sql.Unique("Listed");
        var id = (await A.Post("/branches", new { name })).Id;
        var list = await A.Get("/branches");
        list.S.Should().Be(200);
        list.B.AsArray().Should().Contain(n => n!["id"]!.GetValue<long>() == id && n["name"]!.GetValue<string>() == name);
    }

    [Fact]
    public async Task Program_is_created_with_courses_and_listed_with_current_fees()
    {
        var (pid, cids) = await A.NewProgram(15000, 20000, 10000);
        cids.Should().HaveCount(3);
        var list = await A.Get("/programs");
        var p = list.B.AsArray().Single(x => x!["id"]!.GetValue<long>() == pid)!;
        p["courses"]!.AsArray().Select(c => c!["fee"]!.GetValue<long>()).Should().Equal(15000, 20000, 10000);
    }

    [Fact]
    public async Task Program_validation_rules()
    {
        (await A.Post("/programs", new { name = "P", courses = Array.Empty<object>() })).S.Should().Be(422);
        (await A.Post("/programs", new { name = "", courses = new[] { new { name = "a", fee = 1 } } })).S.Should().Be(422);
        (await A.Post("/programs", new { name = Sql.Unique("P"), courses = new[] { new { name = "a", fee = 0 } } })).S.Should().Be(422);
        (await A.Post("/programs", new { name = Sql.Unique("P"), courses = new[] { new { name = "a", fee = 10000001 } } })).S.Should().Be(422);
        (await A.Post("/programs", new { name = Sql.Unique("P"), courses = new[] { new { name = "a", fee = 10.5 } } })).S.Should().Be(422);
        (await A.Post("/programs", new { name = Sql.Unique("P"), courses = new[] { new { name = "a", fee = 5 }, new { name = "A", fee = 6 } } })).S.Should().Be(422);
        var n = Sql.Unique("Dup");
        (await A.Post("/programs", new { name = n, courses = new[] { new { name = "a", fee = 5 } } })).S.Should().Be(201);
        var d = await A.Post("/programs", new { name = n.ToLowerInvariant(), courses = new[] { new { name = "a", fee = 5 } } });
        d.S.Should().Be(409); d.Code.Should().Be("DUPLICATE_NAME");
    }

    [Fact]
    public async Task Failed_program_creation_leaves_no_partial_rows()
    {
        var n = Sql.Unique("Atomic");
        (await A.Post("/programs", new { name = n, courses = new[] { new { name = "ok", fee = 5 }, new { name = "bad", fee = 0 } } })).S.Should().Be(422);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM programs WHERE name = $1", n)).Should().Be(0);
    }

    [Fact]
    public async Task Course_fee_patch_updates_current_price_and_appends_history()
    {
        var (pid, cids) = await A.NewProgram(15000);
        var r = await A.Patch($"/courses/{cids[0]}", new { fee = 18000 });
        r.S.Should().Be(200);
        r.B["fee"]!.GetValue<long>().Should().Be(18000);
        (await fx.Db.Scalar<long>("SELECT fee FROM courses WHERE id = $1", cids[0])).Should().Be(18000);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM course_fee_history WHERE course_id = $1 AND old_fee = 15000 AND new_fee = 18000", cids[0])).Should().Be(1);
    }

    [Theory]
    [InlineData(0)] [InlineData(-5)] [InlineData(10000001)] [InlineData(10.5)]
    public async Task Course_fee_patch_rejects_invalid_fee(double fee)
    {
        var (_, cids) = await A.NewProgram(100);
        var r = await A.Patch($"/courses/{cids[0]}", new { fee });
        r.S.Should().Be(422);
        (await fx.Db.Scalar<long>("SELECT fee FROM courses WHERE id = $1", cids[0])).Should().Be(100);
    }

    [Fact]
    public async Task Course_fee_patch_unknown_course_is_404() =>
        (await A.Patch("/courses/999999999", new { fee = 10 })).S.Should().Be(404);
}

[Collection("db")]
public class AdmissionTests(DbFixture fx)
{
    private Api A => new(fx.Factory.CreateClient());

    private static object Body(long b, long p, long[] c, decimal d, string mobile = "01712345678", string name = "Rahim Uddin") =>
        new { name, mobile, branchId = b, programId = p, courseIds = c, discountPercent = d };

    [Fact]
    public async Task Admission_matches_the_documented_example_and_preview_equals_saved()
    {
        var b = await A.NewBranch();
        var (p, c) = await A.NewProgram(15000, 20000, 10000);
        var prev = await A.Post("/students/preview", Body(b, p, c, 10.5m));
        prev.S.Should().Be(200);
        var r = await A.Post("/students", Body(b, p, c, 10.5m), Guid.NewGuid());
        r.S.Should().Be(201, r.Body?.ToJsonString());
        r.B["totalFee"]!.GetValue<long>().Should().Be(45000);
        r.B["totalDiscount"]!.GetValue<long>().Should().Be(4725);
        r.B["totalPayable"]!.GetValue<long>().Should().Be(40275);
        r.B["totalPaid"]!.GetValue<long>().Should().Be(0);
        r.B["totalDue"]!.GetValue<long>().Should().Be(40275);
        r.B["courses"]!.AsArray().Select(x => x!["discountAmount"]!.GetValue<long>()).Should().Equal(1575, 2100, 1050);
        r.B["courses"]!.ToJsonString().Should().Be(prev.B["courses"]!.ToJsonString());
        prev.B["totalPayable"]!.GetValue<long>().Should().Be(40275);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM students WHERE id = $1 AND mobile = '01712345678'", r.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Preview_persists_nothing()
    {
        var before = await fx.Db.Scalar<long>("SELECT count(*) FROM students");
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100);
        (await A.Post("/students/preview", Body(b, p, c, 5))).S.Should().Be(200);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM students")).Should().Be(before);
    }

    [Fact]
    public async Task Total_discount_rounds_half_up_and_per_course_lines_sum_exactly()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(333, 333, 334);   // total 1000, 8.75% = 87.5 -> 88
        var r = await A.Post("/students", Body(b, p, c, 8.75m), Guid.NewGuid());
        r.B["totalDiscount"]!.GetValue<long>().Should().Be(88);
        r.B["courses"]!.AsArray().Sum(x => x!["discountAmount"]!.GetValue<long>()).Should().Be(88);
        r.B["courses"]!.AsArray().Sum(x => x!["payableAmount"]!.GetValue<long>()).Should().Be(r.B["totalPayable"]!.GetValue<long>());
    }

    [Fact]
    public async Task Fee_snapshot_is_unchanged_when_course_fee_changes_later()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(15000, 20000);
        var sid = await A.NewStudent(b, p, c, 10);
        (await A.Patch($"/courses/{c[0]}", new { fee = 99999 })).S.Should().Be(200);
        var d = await A.Get($"/students/{sid}");
        d.B["totalFee"]!.GetValue<long>().Should().Be(35000);
        d.B["courses"]![0]!["fee"]!.GetValue<long>().Should().Be(15000);
        d.B["totalPayable"]!.GetValue<long>().Should().Be(31500);
        // a student admitted AFTER the change sees the new price
        var s2 = await A.Post("/students", Body(b, p, c, 0), Guid.NewGuid());
        s2.B["totalFee"]!.GetValue<long>().Should().Be(99999 + 20000);
        // and the DB refuses to rewrite snapshots
        await fx.Db.ShouldFail("P0001", "UPDATE student_courses SET fee_amount = 1 WHERE student_id = $1", sid);
    }

    [Fact]
    public async Task Admission_validation_rules()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100, 200); var (p2, c2) = await A.NewProgram(500);
        (await A.Post("/students", Body(b, p, c, 101), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, c, -1), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, c, 5.123m), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, c, 0, mobile: "12345"), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, c, 0, name: "  "), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, Array.Empty<long>(), 0), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, new[] { c[0], c[0] }, 0), Guid.NewGuid())).S.Should().Be(422);
        (await A.Post("/students", Body(b, p, new[] { c2[0] }, 0), Guid.NewGuid())).Code.Should().Be("COURSE_NOT_IN_PROGRAM");
        (await A.Post("/students", Body(999999, p, c, 0), Guid.NewGuid())).Code.Should().Be("BRANCH_NOT_FOUND");
        (await A.Post("/students", Body(b, 999999, c, 0), Guid.NewGuid())).Code.Should().Be("PROGRAM_NOT_FOUND");
        (await A.Send(HttpMethod.Post, "/students", new { name = "x", mobile = "01712345678", branchId = "abc", programId = p, courseIds = c })).S.Should().Be(400);
        (await A.Post("/students", Body(b, p, c, 100), Guid.NewGuid())).B["totalPayable"]!.GetValue<long>().Should().Be(0);
    }

    [Theory]
    [InlineData("+8801712345678")] [InlineData("8801712345678")] [InlineData("017 1234-5678")]
    public async Task Mobile_formats_are_normalised(string mobile)
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100);
        var r = await A.Post("/students", Body(b, p, c, 0, mobile), Guid.NewGuid());
        r.S.Should().Be(201);
        r.B["mobile"]!.GetValue<string>().Should().Be("01712345678");
    }

    [Fact]
    public async Task Idempotent_admission_replays_and_rejects_a_different_payload()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100);
        var key = Guid.NewGuid();
        var one = await A.Post("/students", Body(b, p, c, 0), key);
        var two = await A.Post("/students", Body(b, p, c, 0), key);
        one.S.Should().Be(201); two.S.Should().Be(200);
        two.Headers.GetValues("Idempotent-Replay").Should().Contain("true");
        two.Id.Should().Be(one.Id);
        (await A.Post("/students", Body(b, p, c, 10), key)).Code.Should().Be("IDEMPOTENCY_KEY_REUSED");
        (await fx.Db.Scalar<long>("SELECT count(*) FROM students WHERE idempotency_key = $1", key)).Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_double_submit_of_one_admission_creates_exactly_one_student()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100);
        var key = Guid.NewGuid();
        var rs = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => A.Post("/students", Body(b, p, c, 0), key)));
        rs.Count(r => r.S == 201).Should().Be(1);
        rs.Count(r => r.S == 200).Should().Be(11);
        (await fx.Db.Scalar<long>("SELECT count(*) FROM students WHERE idempotency_key = $1", key)).Should().Be(1);
    }

    [Fact]
    public async Task Search_by_name_or_mobile_with_wildcards_escaped_and_pagination()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(100);
        var tag = "Zq" + Guid.NewGuid().ToString("N")[..8];
        var s1 = await A.NewStudent(b, p, c, 0, "01811112222", tag + " Karim");
        var s2 = await A.NewStudent(b, p, c, 0, "01911113333", tag + " Salma");
        await A.NewStudent(b, p, c, 0, "01611114444", "Percent 100% Name");
        var byName = await A.Get($"/students?search={tag.ToLowerInvariant()}");
        byName.B["items"]!.AsArray().Select(i => i!["id"]!.GetValue<long>()).Should().Equal(s2, s1);   // newest first
        (await A.Get("/students?search=01811112222")).B["items"]!.AsArray().Should().ContainSingle(i => i!["id"]!.GetValue<long>() == s1);
        (await A.Get("/students?search=%2B8801811112222")).B["items"]!.AsArray().Should().ContainSingle(i => i!["id"]!.GetValue<long>() == s1);
        (await A.Get("/students?search=%25")).B["items"]!.AsArray().Should().OnlyContain(i => i!["name"]!.GetValue<string>().Contains('%'));
        var page1 = await A.Get($"/students?search={tag}&page=1&pageSize=1");
        page1.B["totalCount"]!.GetValue<long>().Should().Be(2);
        page1.B["items"]!.AsArray().Should().HaveCount(1);
    }

    [Fact]
    public async Task Student_details_show_snapshot_breakdown_and_404_for_unknown()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(15000, 20000, 10000);
        var sid = await A.NewStudent(b, p, c, 10.5m);
        var d = await A.Get($"/students/{sid}");
        d.S.Should().Be(200);
        d.B["courses"]!.AsArray().Should().HaveCount(3);
        d.B["branch"]!["id"]!.GetValue<long>().Should().Be(b);
        d.B["payments"]!.AsArray().Should().BeEmpty();
        d.B["discountPercent"]!.GetValue<decimal>().Should().Be(10.5m);
        var nf = await A.Get("/students/999999999");
        nf.S.Should().Be(404); nf.Code.Should().Be("STUDENT_NOT_FOUND");
    }
}
