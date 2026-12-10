using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FeeLedger.Integration.Tests;

/// <summary>
/// One real PostgreSQL 16 container for the whole run. The API (WebApplicationFactory) applies the real EF
/// migrations at startup, so every test exercises the exact production schema, triggers and constraints.
/// Redis is deliberately pointed at a dead port: the app must stay correct with Redis down (fail-open).
/// </summary>
public sealed class DbFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();
    public WebApplicationFactory<Program> Factory { get; private set; } = default!;
    public NpgsqlDataSource Db { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", _pg.GetConnectionString());
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis", "127.0.0.1:1,abortConnect=false,connectTimeout=300,syncTimeout=300,asyncTimeout=300");
        Environment.SetEnvironmentVariable("Database__AutoMigrate", "true");
        Factory = new WebApplicationFactory<Program>();
        _ = Factory.Server;                                  // boots the host => migrations run
        Db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { MaxPoolSize = 30 }.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await Db.DisposeAsync();
        await Factory.DisposeAsync();
        await _pg.DisposeAsync();
    }
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<DbFixture> { }

/// <summary>Raw-SQL helpers that insert data the way the future services will (so DB rules are tested at the DB level).</summary>
public static class Sql
{
    private static long _n;
    public static string Unique(string p) { var s = $"{p}-{Interlocked.Increment(ref _n)}-{Guid.NewGuid():N}"; return s[..Math.Min(40, s.Length)]; }

    public static async Task<T> Scalar<T>(this NpgsqlDataSource db, string sql, params object[] args)
    {
        await using var cmd = db.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        var v = await cmd.ExecuteScalarAsync();
        return (T)Convert.ChangeType(v!, typeof(T));
    }

    public static async Task Exec(this NpgsqlDataSource db, string sql, params object[] args)
    {
        await using var cmd = db.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Asserts the statement fails with the given SQLSTATE.</summary>
    public static async Task ShouldFail(this NpgsqlDataSource db, string sqlState, string sql, params object[] args)
    {
        var ex = await Assert.ThrowsAnyAsync<PostgresException>(() => db.Exec(sql, args));
        ex.SqlState.Should().Be(sqlState, ex.MessageText);
    }

    public static async Task<long> Branch(this NpgsqlDataSource db, string? name = null)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand(
            "UPDATE branch_code_allocator SET last_code = last_code + 1 WHERE id = 1 RETURNING last_code", conn, tx);
        var code = (int)(await cmd.ExecuteScalarAsync())!;
        await using var ins = new NpgsqlCommand(
            "INSERT INTO branches (code, name) VALUES (@c, @n) RETURNING id", conn, tx);
        ins.Parameters.AddWithValue("c", code.ToString("D3"));
        ins.Parameters.AddWithValue("n", name ?? Unique("Branch"));
        var id = (long)(await ins.ExecuteScalarAsync())!;
        await using var ctr = new NpgsqlCommand("INSERT INTO receipt_counters (branch_id) VALUES (@b)", conn, tx);
        ctr.Parameters.AddWithValue("b", id);
        await ctr.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return id;
    }

    public static async Task<(long programId, long[] courseIds)> Program(this NpgsqlDataSource db, params long[] fees)
    {
        var pid = await db.Scalar<long>("INSERT INTO programs (name) VALUES ($1) RETURNING id", Unique("Program"));
        var ids = new List<long>();
        for (int i = 0; i < fees.Length; i++)
            ids.Add(await db.Scalar<long>("INSERT INTO courses (program_id, name, fee) VALUES ($1,$2,$3) RETURNING id", pid, $"Course {i + 1}", fees[i]));
        return (pid, ids.ToArray());
    }

    /// <summary>Admits a student (no discount) with snapshot lines in one transaction. Returns student id.</summary>
    public static async Task<long> Student(this NpgsqlDataSource db, long branchId, long programId, long[] courseIds, long[] fees,
        long discount = 0, long[]? lineDiscounts = null)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        long total = fees.Sum();
        await using var s = new NpgsqlCommand(
            "INSERT INTO students (name, mobile, branch_id, program_id, discount_percent, total_fee, discount_amount, total_payable) " +
            "VALUES ('Test Student','01712345678',@b,@p,0,@t,@d,@pay) RETURNING id", conn, tx);
        s.Parameters.AddWithValue("b", branchId); s.Parameters.AddWithValue("p", programId);
        s.Parameters.AddWithValue("t", total); s.Parameters.AddWithValue("d", discount); s.Parameters.AddWithValue("pay", total - discount);
        var sid = (long)(await s.ExecuteScalarAsync())!;
        for (int i = 0; i < courseIds.Length; i++)
        {
            long d = lineDiscounts?[i] ?? (i == 0 ? discount : 0);
            await using var l = new NpgsqlCommand(
                "INSERT INTO student_courses (student_id, course_id, program_id, fee_amount, discount_amount, payable_amount) VALUES (@s,@c,@p,@f,@d,@pay)", conn, tx);
            l.Parameters.AddWithValue("s", sid); l.Parameters.AddWithValue("c", courseIds[i]); l.Parameters.AddWithValue("p", programId);
            l.Parameters.AddWithValue("f", fees[i]); l.Parameters.AddWithValue("d", d); l.Parameters.AddWithValue("pay", fees[i] - d);
            await l.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return sid;
    }

    /// <summary>Inserts a payment using the transactional counter (the algorithm PaymentService will use).</summary>
    public static async Task<(long id, string receipt)> Payment(this NpgsqlDataSource db, long studentId, long branchId, long amount, string method = "CASH")
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var seqCmd = new NpgsqlCommand("UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id = @b RETURNING last_seq", conn, tx);
        seqCmd.Parameters.AddWithValue("b", branchId);
        var seq = (long)(await seqCmd.ExecuteScalarAsync())!;
        await using var codeCmd = new NpgsqlCommand("SELECT code FROM branches WHERE id=@b", conn, tx);
        codeCmd.Parameters.AddWithValue("b", branchId);
        var code = ((string)(await codeCmd.ExecuteScalarAsync())!).Trim();
        var receipt = FeeLedger.Core.Money.ReceiptNumber.Format(code, seq);
        await using var ins = new NpgsqlCommand(
            "INSERT INTO payments (student_id, branch_id, receipt_seq, receipt_number, amount, method, received_at) VALUES (@s,@b,@q,@r,@a,@m,now()) RETURNING id", conn, tx);
        ins.Parameters.AddWithValue("s", studentId); ins.Parameters.AddWithValue("b", branchId); ins.Parameters.AddWithValue("q", seq);
        ins.Parameters.AddWithValue("r", receipt); ins.Parameters.AddWithValue("a", amount); ins.Parameters.AddWithValue("m", method);
        var id = (long)(await ins.ExecuteScalarAsync())!;
        await tx.CommitAsync();
        return (id, receipt);
    }
}
