using System.Net;
using System.Text.Json;
using FeeLedger.Api.Infrastructure;
using FeeLedger.Core.Errors;
using Npgsql;

namespace FeeLedger.Integration.Tests;

[Collection("db")]
public class ApiHostTests(DbFixture fx)
{
    [Fact]
    public async Task Liveness_returns_ok()
    {
        var r = await fx.Factory.CreateClient().GetAsync("/health");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_is_ok_with_postgres_and_degraded_but_200_when_redis_is_down()
    {
        var r = await fx.Factory.CreateClient().GetAsync("/health/ready");
        r.StatusCode.Should().Be(HttpStatusCode.OK);                       // Redis is not authoritative: outage must not fail readiness
        var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        j.GetProperty("postgres").GetString().Should().Be("up");
        j.GetProperty("status").GetString().Should().Be("degraded");
        j.GetProperty("redis").GetString().Should().StartWith("down");
    }

    [Fact]
    public async Task Unknown_route_returns_uniform_json_error_not_html_or_blank()
    {
        var r = await fx.Factory.CreateClient().GetAsync("/does-not-exist");
        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        j.GetProperty("code").GetString().Should().Be("NOT_FOUND");
        j.GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
        j.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Swagger_document_is_served()
    {
        var r = await fx.Factory.CreateClient().GetAsync("/swagger/v1/swagger.json");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        (await r.Content.ReadAsStringAsync()).Should().Contain("/health/ready");
    }

    [Theory]
    [InlineData(ErrorKind.BadRequest, 400)] [InlineData(ErrorKind.Validation, 422)] [InlineData(ErrorKind.NotFound, 404)]
    [InlineData(ErrorKind.Conflict, 409)] [InlineData(ErrorKind.Busy, 503)]
    public void App_exceptions_map_to_documented_status_codes(ErrorKind kind, int status)
    {
        var p = ExceptionHandlingMiddleware.Map(new AppException("X_CODE", "Readable message", kind), "trace-1");
        p.Status.Should().Be(status); p.Code.Should().Be("X_CODE"); p.Detail.Should().Be("Readable message");
    }

    [Fact]
    public void Validation_errors_carry_field_details()
    {
        var bag = new ValidationBag().Add("amount", "Must be positive").Add("method", "Unknown method");
        var ex = Assert.Throws<AppException>(() => bag.ThrowIfInvalid());
        var p = ExceptionHandlingMiddleware.Map(ex, "t");
        p.Status.Should().Be(422);
        p.Errors!.Select(e => e.Field).Should().Equal("amount", "method");
    }

    [Theory]
    [InlineData("23505", 409, "CONFLICT")]
    [InlineData("23514", 422, "CONSTRAINT_VIOLATION")]
    [InlineData("23503", 422, "REFERENCE_NOT_FOUND")]
    [InlineData("40001", 503, "BUSY_RETRY")]
    [InlineData("40P01", 503, "BUSY_RETRY")]
    [InlineData("55P03", 503, "BUSY_RETRY")]
    [InlineData("P0001", 409, "IMMUTABLE_RECORD")]
    [InlineData("XX000", 500, "INTERNAL_ERROR")]
    public void Postgres_errors_map_to_http_without_leaking_sql(string sqlState, int status, string code)
    {
        var pg = new PostgresException("SECRET SQL DETAIL insert into payments ...", "ERROR", "ERROR", sqlState);
        var wrapped = new InvalidOperationException("wrapper", new Exception("inner", pg));       // EF wraps provider exceptions
        var p = ExceptionHandlingMiddleware.Map(wrapped, "trace-9");
        p.Status.Should().Be(status); p.Code.Should().Be(code);
        p.Detail.Should().NotContain("SECRET").And.NotContain("insert");
    }

    [Fact]
    public void Unexpected_exceptions_become_500_with_trace_reference_and_no_internals()
    {
        var p = ExceptionHandlingMiddleware.Map(new NullReferenceException("boom at Foo.Bar line 12"), "abc-123");
        p.Status.Should().Be(500);
        p.Detail.Should().Contain("abc-123").And.NotContain("boom").And.NotContain("Foo.Bar");
    }
}
