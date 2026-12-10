using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FeeLedger.Integration.Tests;

public sealed record Res(HttpStatusCode Status, JsonNode? Body, HttpResponseHeaders Headers)
{
    public string Code => Body?["code"]?.GetValue<string>() ?? "";
    public JsonNode B => Body!;
    public long Id => B["id"]!.GetValue<long>();
    public int S => (int)Status;
}

/// <summary>Thin JSON-over-HTTP helper that talks to the real app (real routing, middleware, EF, PostgreSQL).</summary>
public sealed class Api(HttpClient http)
{
    private static readonly JsonSerializerOptions Opt = new(JsonSerializerDefaults.Web);

    public async Task<Res> Send(HttpMethod m, string url, object? body = null, Guid? key = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (body is not null) req.Content = JsonContent.Create(body, options: Opt);
        if (key is not null) req.Headers.Add("Idempotency-Key", key.Value.ToString());
        var resp = await http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        JsonNode? node = null;
        if (!string.IsNullOrWhiteSpace(text)) { try { node = JsonNode.Parse(text); } catch (JsonException) { } }
        return new Res(resp.StatusCode, node, resp.Headers);
    }
    public Task<Res> Get(string url) => Send(HttpMethod.Get, url);
    public Task<Res> Post(string url, object? body, Guid? key = null) => Send(HttpMethod.Post, url, body, key);
    public Task<Res> Patch(string url, object body) => Send(HttpMethod.Patch, url, body);

    public async Task<long> NewBranch(string? name = null)
    {
        var r = await Post("/branches", new { name = name ?? Sql.Unique("Br") });
        r.S.Should().Be(201, r.Body?.ToJsonString());
        return r.Id;
    }

    /// <summary>Creates a program; returns (programId, courseIds in order).</summary>
    public async Task<(long programId, long[] courseIds)> NewProgram(params long[] fees)
    {
        var r = await Post("/programs", new { name = Sql.Unique("Prog"), courses = fees.Select((f, i) => new { name = $"C{i + 1}", fee = f }).ToArray() });
        r.S.Should().Be(201, r.Body?.ToJsonString());
        return (r.Id, r.B["courses"]!.AsArray().Select(c => c!["id"]!.GetValue<long>()).ToArray());
    }

    public async Task<long> NewStudent(long branchId, long programId, long[] courseIds, decimal discount = 0, string? mobile = null, string? name = null)
    {
        var r = await Post("/students", new { name = name ?? "Test Student", mobile = mobile ?? "01712345678", branchId, programId, courseIds, discountPercent = discount }, Guid.NewGuid());
        r.S.Should().Be(201, r.Body?.ToJsonString());
        return r.Id;
    }

    /// <summary>Student with a single course of the given fee (so totalPayable == fee).</summary>
    public async Task<(long studentId, long branchId)> SimpleStudent(long fee, long? branchId = null)
    {
        var b = branchId ?? await NewBranch();
        var (p, c) = await NewProgram(fee);
        return (await NewStudent(b, p, c), b);
    }

    public Task<Res> Pay(long studentId, long branchId, long amount, string method = "CASH", object? receivedAt = null, Guid? key = null) =>
        Post($"/students/{studentId}/payments", new { branchId, amount, method, receivedAt }, key ?? Guid.NewGuid());
}
