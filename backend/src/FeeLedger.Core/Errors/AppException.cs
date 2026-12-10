namespace FeeLedger.Core.Errors;

public enum ErrorKind { BadRequest, Validation, NotFound, Conflict, Busy }

public sealed record FieldError(string Field, string Message);

/// <summary>
/// A business/validation failure with a stable machine code and a user-readable message.
/// Mapped to HTTP by the API's exception middleware (400/422/404/409/503).
/// </summary>
public sealed class AppException : Exception
{
    public string Code { get; }
    public ErrorKind Kind { get; }
    public IReadOnlyList<FieldError> Errors { get; }

    public AppException(string code, string message, ErrorKind kind, IReadOnlyList<FieldError>? errors = null)
        : base(message)
    {
        Code = code;
        Kind = kind;
        Errors = errors ?? Array.Empty<FieldError>();
    }

    public static AppException BadRequest(string code, string message) => new(code, message, ErrorKind.BadRequest);
    public static AppException NotFound(string code, string message) => new(code, message, ErrorKind.NotFound);
    public static AppException Conflict(string code, string message) => new(code, message, ErrorKind.Conflict);
    public static AppException Busy(string code, string message) => new(code, message, ErrorKind.Busy);
    public static AppException Rule(string code, string message, string? field = null) =>
        new(code, message, ErrorKind.Validation, field is null ? null : new[] { new FieldError(field, message) });
    public static AppException Invalid(IReadOnlyList<FieldError> errors) =>
        new("VALIDATION_ERROR", "Some fields are invalid. Please correct them and try again.", ErrorKind.Validation, errors);
}

/// <summary>Collects field errors and throws one 422 <see cref="AppException"/>.</summary>
public sealed class ValidationBag
{
    private readonly List<FieldError> _errors = new();
    public bool IsValid => _errors.Count == 0;
    public ValidationBag Add(string field, string message) { _errors.Add(new FieldError(field, message)); return this; }
    public ValidationBag Require(bool condition, string field, string message) { if (!condition) Add(field, message); return this; }
    public void ThrowIfInvalid() { if (!IsValid) throw AppException.Invalid(_errors.ToArray()); }
}
