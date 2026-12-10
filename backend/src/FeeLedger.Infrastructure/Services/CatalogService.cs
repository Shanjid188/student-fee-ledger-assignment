using FeeLedger.Core.Abstractions;
using FeeLedger.Core.Contracts;
using FeeLedger.Core.Entities;
using FeeLedger.Core.Errors;
using FeeLedger.Core.Money;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Infrastructure.Services;

public sealed class CatalogService(FeeLedgerDbContext db, ICacheStore cache, IClock clock)
{
    public async Task<BranchDto> CreateBranchAsync(CreateBranchRequest req, CancellationToken ct)
    {
        var name = Db.Clean(req.Name);
        var v = new ValidationBag().Require(!string.IsNullOrEmpty(name), "name", "Branch name is required.")
            .Require(name is null || name.Length <= 150, "name", "Branch name must be at most 150 characters.");
        v.ThrowIfInvalid();

        if (await db.Branches.AnyAsync(b => b.Name.ToLower() == name!.ToLower(), ct)) throw Dup("branch");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SetLockTimeout(ct);
            // single-row allocator lock: branch codes are 001..999, handed out once, gapless in committed rows
            var code = (await db.Database.SqlQuery<int>($"UPDATE branch_code_allocator SET last_code = last_code + 1 WHERE id = 1 RETURNING last_code AS \"Value\"").ToListAsync(ct)).Single();
            var branch = new Branch { Code = ReceiptNumber.FormatBranchCode(code), Name = name!, CreatedAt = clock.UtcNow, ReceiptCounter = new ReceiptCounter { LastSeq = 0 } };
            db.Branches.Add(branch);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await cache.RemoveAsync(new[] { CacheKeys.Branches }, ct);
            return new BranchDto(branch.Id, branch.Code, branch.Name, branch.CreatedAt);
        }
        catch (Exception e) when (e.IsPg("23505")) { throw Dup("branch"); }
        catch (Exception e) when (e.IsPg("23514", "ck_allocator_last_code"))
        { throw AppException.Rule("BRANCH_CAPACITY_REACHED", "No more branch codes are available (maximum 999 branches)."); }
    }

    public async Task<List<BranchDto>> ListBranchesAsync(CancellationToken ct)
    {
        var hit = await cache.GetAsync<List<BranchDto>>(CacheKeys.Branches, ct);
        if (hit is not null) return hit;
        var list = await db.Branches.AsNoTracking().OrderBy(b => b.Name).ThenBy(b => b.Id)
            .Select(b => new BranchDto(b.Id, b.Code, b.Name, b.CreatedAt)).ToListAsync(ct);
        await cache.SetAsync(CacheKeys.Branches, list, Db.CatalogTtl, ct);
        return list;
    }

    public async Task<ProgramDto> CreateProgramAsync(CreateProgramRequest req, CancellationToken ct)
    {
        var name = Db.Clean(req.Name);
        var v = new ValidationBag().Require(!string.IsNullOrEmpty(name), "name", "Program name is required.")
            .Require(name is null || name.Length <= 200, "name", "Program name must be at most 200 characters.");
        var courses = req.Courses ?? new();
        v.Require(courses.Count >= 1, "courses", "A program needs at least one course.")
         .Require(courses.Count <= 200, "courses", "A program can have at most 200 courses.");
        var parsed = new List<(string name, long fee)>();
        for (int i = 0; i < courses.Count; i++)
        {
            var cn = Db.Clean(courses[i]?.Name); var fee = Db.ToWhole(courses[i]?.Fee);
            v.Require(!string.IsNullOrEmpty(cn) && cn.Length <= 150, $"courses[{i}].name", "Course name is required (max 150 characters).");
            v.Require(fee is >= MoneyLimits.MinCourseFee and <= MoneyLimits.MaxCourseFee, $"courses[{i}].fee",
                $"Fee must be a whole number of taka between {MoneyLimits.MinCourseFee} and {MoneyLimits.MaxCourseFee:N0}.");
            parsed.Add((cn ?? "", fee ?? 0));
        }
        if (parsed.Select(p => p.name.ToLowerInvariant()).Distinct().Count() != parsed.Count)
            v.Add("courses", "Course names must be unique within a program.");
        v.ThrowIfInvalid();

        if (await db.Programs.AnyAsync(p => p.Name.ToLower() == name!.ToLower(), ct)) throw Dup("program");
        var now = clock.UtcNow;
        var program = new TrainingProgram
        {
            Name = name!, CreatedAt = now,
            Courses = parsed.Select(p => new Course { Name = p.name, Fee = p.fee, CreatedAt = now, UpdatedAt = now }).ToList()
        };
        db.Programs.Add(program);
        try { await db.SaveChangesAsync(ct); }
        catch (Exception e) when (e.IsPg("23505")) { throw Dup("program"); }
        await cache.RemoveAsync(new[] { CacheKeys.Programs }, ct);
        return ToDto(program);
    }

    public async Task<List<ProgramDto>> ListProgramsAsync(CancellationToken ct)
    {
        var hit = await cache.GetAsync<List<ProgramDto>>(CacheKeys.Programs, ct);
        if (hit is not null) return hit;
        var list = (await db.Programs.AsNoTracking().Include(p => p.Courses).OrderBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(ct))
            .Select(ToDto).ToList();
        await cache.SetAsync(CacheKeys.Programs, list, Db.CatalogTtl, ct);
        return list;
    }

    /// <summary>Changes the CURRENT price only. Existing students keep their snapshot lines untouched.</summary>
    public async Task<CourseFeeDto> UpdateCourseFeeAsync(long courseId, UpdateCourseFeeRequest req, CancellationToken ct)
    {
        var fee = Db.ToWhole(req.Fee);
        new ValidationBag().Require(fee is >= MoneyLimits.MinCourseFee and <= MoneyLimits.MaxCourseFee, "fee",
            $"Fee must be a whole number of taka between {MoneyLimits.MinCourseFee} and {MoneyLimits.MaxCourseFee:N0}.").ThrowIfInvalid();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SetLockTimeout(ct);
        var course = await db.Courses.FromSql($"SELECT * FROM courses WHERE id = {courseId} FOR UPDATE").SingleOrDefaultAsync(ct)
                     ?? throw AppException.NotFound("COURSE_NOT_FOUND", "Course not found.");
        var now = clock.UtcNow;
        db.CourseFeeHistory.Add(new CourseFeeHistory { CourseId = course.Id, OldFee = course.Fee, NewFee = fee!.Value, ChangedAt = now });
        course.Fee = fee.Value; course.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await cache.RemoveAsync(new[] { CacheKeys.Programs }, ct);
        return new CourseFeeDto(course.Id, course.ProgramId, course.Name, course.Fee, course.UpdatedAt);
    }

    private static ProgramDto ToDto(TrainingProgram p) =>
        new(p.Id, p.Name, p.CreatedAt, p.Courses.OrderBy(c => c.Id).Select(c => new CourseDto(c.Id, c.Name, c.Fee)).ToList());

    private static AppException Dup(string what) =>
        new("DUPLICATE_NAME", $"A {what} with this name already exists.", ErrorKind.Conflict, new[] { new FieldError("name", $"A {what} with this name already exists.") });
}
