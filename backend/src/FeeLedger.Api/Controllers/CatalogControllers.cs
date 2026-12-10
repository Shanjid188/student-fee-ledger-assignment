using FeeLedger.Core.Contracts;
using FeeLedger.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace FeeLedger.Api.Controllers;

[ApiController]
public sealed class BranchesController(CatalogService catalog, ReportService reports) : ControllerBase
{
    [HttpPost("/branches")]
    public async Task<IActionResult> Create([FromBody] CreateBranchRequest req, CancellationToken ct) =>
        StatusCode(201, await catalog.CreateBranchAsync(req, ct));

    [HttpGet("/branches")]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await catalog.ListBranchesAsync(ct));

    [HttpGet("/branches/{branchId:long}/collections")]
    public async Task<IActionResult> Collections(long branchId, [FromQuery] string? date, CancellationToken ct) =>
        Ok(await reports.CollectionAsync(branchId, date, ct));

    [HttpGet("/branches/{branchId:long}/due-report")]
    public async Task<IActionResult> Due(long branchId, CancellationToken ct) => Ok(await reports.DueAsync(branchId, ct));
}

[ApiController]
public sealed class ProgramsController(CatalogService catalog) : ControllerBase
{
    [HttpPost("/programs")]
    public async Task<IActionResult> Create([FromBody] CreateProgramRequest req, CancellationToken ct) =>
        StatusCode(201, await catalog.CreateProgramAsync(req, ct));

    [HttpGet("/programs")]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await catalog.ListProgramsAsync(ct));

    [HttpPatch("/courses/{courseId:long}")]
    public async Task<IActionResult> UpdateFee(long courseId, [FromBody] UpdateCourseFeeRequest req, CancellationToken ct) =>
        Ok(await catalog.UpdateCourseFeeAsync(courseId, req, ct));
}
