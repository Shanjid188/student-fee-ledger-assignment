using System.Text.Json;
using FeeLedger.Api.Health;
using FeeLedger.Api.Infrastructure;
using FeeLedger.Core.Errors;
using FeeLedger.Infrastructure;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Configuration comes from environment variables (ConnectionStrings__Postgres, ConnectionStrings__Redis, ...).
builder.Configuration.AddEnvironmentVariables();

// The assignment requires the app at http://localhost:8080; ASPNETCORE_URLS overrides when set.
if (string.IsNullOrEmpty(builder.Configuration["ASPNETCORE_URLS"]) && string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://+:8080");

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ"; o.UseUtcTimestamp = true; });

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(o =>
    {
        // model-binding / deserialisation failures -> our uniform 400 body instead of the framework default
        o.InvalidModelStateResponseFactory = ctx =>
        {
            var errors = ctx.ModelState.Where(e => e.Value?.Errors.Count > 0)
                .SelectMany(e => e.Value!.Errors.Select(er => new FieldError(
                    JsonNamingPolicy.CamelCase.ConvertName(e.Key.TrimStart('$', '.')),
                    string.IsNullOrWhiteSpace(er.ErrorMessage) ? "Invalid value." : er.ErrorMessage)))
                .ToArray();
            var p = new ApiProblem
            {
                Type = "https://errors.feeledger.local/BAD_REQUEST", Title = "Bad request", Status = 400, Code = "BAD_REQUEST",
                Detail = "The request could not be read. Please check the values you sent and try again.",
                Errors = errors.Length > 0 ? errors : null, TraceId = ctx.HttpContext.TraceIdentifier
            };
            return new ObjectResult(p) { StatusCode = 400, ContentTypes = { "application/problem+json" } };
        };
    });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition =
    System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);

// The React app is served from a different origin. No authentication/cookies exist, so any origin may call the API
// unless Cors__AllowedOrigins (semicolon-separated) restricts it.
var corsOrigins = builder.Configuration["Cors:AllowedOrigins"]?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (corsOrigins is { Length: > 0 }) p.WithOrigins(corsOrigins); else p.AllowAnyOrigin();
    p.AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Idempotent-Replay", "Retry-After");
}));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new() { Title = "Student Fee & Due Ledger API", Version = "v1" }));

var app = builder.Build();

app.UseCors();
app.UseMiddleware<ExceptionHandlingMiddleware>();
// unmatched route / bare status codes also get the uniform JSON body
app.UseStatusCodePages(async ctx =>
{
    var status = ctx.HttpContext.Response.StatusCode;
    var code = status == 404 ? "NOT_FOUND" : status == 405 ? "METHOD_NOT_ALLOWED" : "HTTP_" + status;
    var p = new ApiProblem
    {
        Type = $"https://errors.feeledger.local/{code}", Title = status == 404 ? "Not found" : "Request not allowed", Status = status, Code = code,
        Detail = status == 404 ? "The requested resource was not found." : "This request is not allowed.", TraceId = ctx.HttpContext.TraceIdentifier
    };
    await ExceptionHandlingMiddleware.Write(ctx.HttpContext, p,
        ctx.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions);
});

app.UseSwagger();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Fee Ledger API v1"));

app.MapHealth();
app.MapControllers();

// Apply migrations at startup (under an advisory lock) unless disabled: Database__AutoMigrate=false
if (app.Configuration.GetValue("Database:AutoMigrate", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DatabaseMigrator>().MigrateAsync();
}

app.Run();

public partial class Program;   // for WebApplicationFactory in integration tests
