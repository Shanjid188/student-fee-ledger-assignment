using System.Text.Json;
using FeeLedger.Core.Errors;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FeeLedger.Api.Infrastructure;

/// <summary>
/// Centralised exception -> HTTP mapping. Every failure becomes a JSON <see cref="ApiProblem"/>;
/// stack traces / SQL never reach the client (they are logged with the trace id).
/// </summary>
public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> log, IOptions<JsonOptions> json)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { ctx.Response.StatusCode = 499; }
        catch (Exception ex)
        {
            if (ctx.Response.HasStarted) throw;
            var problem = Map(ex, ctx.TraceIdentifier);
            if (problem.Status >= 500) log.LogError(ex, "Unhandled error {Code} (trace {TraceId})", problem.Code, ctx.TraceIdentifier);
            else log.LogInformation("Request rejected: {Code} {Status} - {Detail}", problem.Code, problem.Status, problem.Detail);
            await Write(ctx, problem, json.Value.SerializerOptions);
        }
    }

    public static ApiProblem Map(Exception ex, string traceId)
    {
        // unwrap EF's DbUpdateException / InvalidOperationException wrappers to find a Postgres error
        var pg = Find<PostgresException>(ex);
        return ex switch
        {
            AppException a => Build(a.Kind switch
            {
                ErrorKind.BadRequest => 400, ErrorKind.Validation => 422, ErrorKind.NotFound => 404,
                ErrorKind.Conflict => 409, ErrorKind.Busy => 503, _ => 500
            }, a.Code, a.Message, traceId, a.Errors, a.Kind == ErrorKind.Busy ? 1 : null),

            BadHttpRequestException or JsonException or FormatException =>
                Build(400, "BAD_REQUEST", "The request could not be read. Please check the values you sent and try again.", traceId),

            _ when pg is not null => MapPostgres(pg, traceId),

            TimeoutException or NpgsqlException =>
                Build(503, "SERVICE_UNAVAILABLE", "The service is temporarily unavailable. Please try again in a moment.", traceId, null, 2),

            _ => Build(500, "INTERNAL_ERROR", $"Something went wrong on our side. Please try again. If it keeps happening, quote reference {traceId}.", traceId)
        };
    }

    private static ApiProblem MapPostgres(PostgresException pg, string traceId) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation =>
            Build(409, "CONFLICT", "This record conflicts with an existing one (a duplicate was detected).", traceId),
        PostgresErrorCodes.CheckViolation =>
            Build(422, "CONSTRAINT_VIOLATION", "The data violates a business rule and was not saved.", traceId),
        PostgresErrorCodes.ForeignKeyViolation =>
            Build(422, "REFERENCE_NOT_FOUND", "A referenced record does not exist.", traceId),
        PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.LockNotAvailable =>
            Build(503, "BUSY_RETRY", "The system is busy with another operation on the same record. Nothing was saved; please retry.", traceId, null, 1),
        _ when pg.SqlState == "P0001" =>
            Build(409, "IMMUTABLE_RECORD", "This record is part of the permanent financial history and cannot be changed or deleted.", traceId),
        _ => Build(500, "INTERNAL_ERROR", $"Something went wrong on our side. Please try again. If it keeps happening, quote reference {traceId}.", traceId)
    };

    private static T? Find<T>(Exception? e) where T : Exception
    {
        for (; e is not null; e = e.InnerException) if (e is T t) return t;
        return null;
    }

    private static ApiProblem Build(int status, string code, string detail, string traceId,
        IReadOnlyList<FieldError>? errors = null, int? retryAfter = null) => new()
    {
        Type = $"https://errors.feeledger.local/{code}",
        Title = Titles.TryGetValue(status, out var t) ? t : "Error",
        Status = status, Code = code, Detail = detail, TraceId = traceId,
        Errors = errors is { Count: > 0 } ? errors : null, RetryAfterSeconds = retryAfter
    };

    private static readonly Dictionary<int, string> Titles = new()
    {
        [400] = "Bad request", [404] = "Not found", [409] = "Conflict", [422] = "Validation failed",
        [500] = "Unexpected error", [503] = "Service busy or unavailable"
    };

    public static async Task Write(HttpContext ctx, ApiProblem p, JsonSerializerOptions opts)
    {
        ctx.Response.Clear();
        ctx.Response.StatusCode = p.Status;
        ctx.Response.ContentType = "application/problem+json";
        if (p.RetryAfterSeconds is { } s) ctx.Response.Headers.RetryAfter = s.ToString();
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(p, opts));
    }
}
