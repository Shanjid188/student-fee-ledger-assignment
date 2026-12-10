using System.Text.Json.Serialization;
using FeeLedger.Core.Errors;

namespace FeeLedger.Api.Infrastructure;

/// <summary>Error body (RFC 7807 shaped) returned for every failure. `detail` is user-readable; `code` is machine-readable.</summary>
public sealed class ApiProblem
{
    public string Type { get; init; } = "";
    public string Title { get; init; } = "";
    public int Status { get; init; }
    public string Code { get; init; } = "";
    public string Detail { get; init; } = "";
    public IReadOnlyList<FieldError>? Errors { get; init; }
    public string? TraceId { get; init; }
    [JsonIgnore] public int? RetryAfterSeconds { get; init; }
}
