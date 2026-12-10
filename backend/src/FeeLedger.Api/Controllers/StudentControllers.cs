using FeeLedger.Core.Contracts;
using FeeLedger.Core.Errors;
using FeeLedger.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace FeeLedger.Api.Controllers;

[ApiController]
public sealed class StudentsController(StudentService students, PaymentService payments) : ControllerBase
{
    [HttpPost("/students/preview")]
    public async Task<IActionResult> Preview([FromBody] AdmitStudentRequest req, CancellationToken ct) => Ok(await students.PreviewAsync(req, ct));

    [HttpPost("/students")]
    public async Task<IActionResult> Admit([FromBody] AdmitStudentRequest req, CancellationToken ct)
    {
        var r = await students.AdmitAsync(req, IdemKey(), ct);
        return Respond(r.Replayed, r.Value);
    }

    [HttpGet("/students")]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await students.ListAsync(search, page, pageSize, ct));

    [HttpGet("/students/{studentId:long}")]
    public async Task<IActionResult> Get(long studentId, CancellationToken ct) => Ok(await students.GetAsync(studentId, ct));

    [HttpPost("/students/{studentId:long}/payments")]
    public async Task<IActionResult> Pay(long studentId, [FromBody] CreatePaymentRequest req, CancellationToken ct)
    {
        var r = await payments.CreateAsync(studentId, req, IdemKey(), ct);
        return Respond(r.Replayed, r.Value);
    }

    [HttpPost("/payments/{paymentId:long}/reversal")]
    public async Task<IActionResult> Reverse(long paymentId, [FromBody] ReverseRequest req, CancellationToken ct) =>
        StatusCode(201, await payments.ReverseAsync(paymentId, req, ct));

    private Guid? IdemKey()
    {
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var v) || string.IsNullOrWhiteSpace(v.ToString())) return null;
        return Guid.TryParse(v.ToString(), out var g) ? g
            : throw AppException.Rule("INVALID_IDEMPOTENCY_KEY", "Idempotency-Key must be a UUID.");
    }

    private IActionResult Respond<T>(bool replayed, T value)
    {
        if (replayed) { Response.Headers["Idempotent-Replay"] = "true"; return Ok(value); }
        return StatusCode(201, value);
    }
}
