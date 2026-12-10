using FeeLedger.Core.Abstractions;
using FeeLedger.Core.Contracts;
using FeeLedger.Core.Entities;
using FeeLedger.Core.Errors;
using FeeLedger.Core.Money;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Infrastructure.Services;

public sealed class StudentService(FeeLedgerDbContext db, ICacheStore cache, IClock clock)
{
    private sealed record Validated(string Name, string Mobile, Branch Branch, TrainingProgram Program, decimal Percent, DiscountResult Calc, Dictionary<long, string> CourseNames);

    private async Task<Validated> ValidateAsync(AdmitStudentRequest req, CancellationToken ct)
    {
        var v = new ValidationBag();
        var name = Db.Clean(req.Name);
        v.Require(!string.IsNullOrEmpty(name) && name.Length <= 150, "name", "Name is required (max 150 characters).");
        var mobile = Db.NormalizeMobile(req.Mobile, out var mobileOk);
        v.Require(mobileOk, "mobile", "Enter a valid Bangladeshi mobile number, e.g. 01712345678.");
        v.Require(req.BranchId is > 0, "branchId", "Branch is required.");
        v.Require(req.ProgramId is > 0, "programId", "Program is required.");
        var ids = req.CourseIds ?? new();
        v.Require(ids.Count >= 1, "courseIds", "Select at least one course.");
        v.Require(ids.Count <= MoneyLimits.MaxCoursesPerAdmission, "courseIds", $"Select at most {MoneyLimits.MaxCoursesPerAdmission} courses.");
        v.Require(ids.Distinct().Count() == ids.Count, "courseIds", "The same course was selected more than once.");
        var percent = req.DiscountPercent ?? 0m;
        var bpOk = DiscountCalculator.TryToBasisPoints(percent, out var bp);
        v.Require(bpOk, "discountPercent", "Discount must be between 0 and 100 with at most 2 decimal places.");
        v.ThrowIfInvalid();

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == req.BranchId, ct)
                     ?? throw AppException.Rule("BRANCH_NOT_FOUND", "The selected branch does not exist.", "branchId");
        var program = await db.Programs.AsNoTracking().Include(p => p.Courses).FirstOrDefaultAsync(p => p.Id == req.ProgramId, ct)
                      ?? throw AppException.Rule("PROGRAM_NOT_FOUND", "The selected program does not exist.", "programId");
        var byId = program.Courses.ToDictionary(c => c.Id);
        if (ids.Any(i => !byId.ContainsKey(i)))
            throw AppException.Rule("COURSE_NOT_IN_PROGRAM", "Every selected course must belong to the selected program.", "courseIds");

        // CURRENT fees are read once here; this is the only moment they are used (they become the snapshot).
        var calc = DiscountCalculator.Calculate(ids.Select(i => new CourseFeeInput(i, byId[i].Fee)).ToList(), bp);
        return new Validated(name!, mobile, branch, program, percent, calc, ids.ToDictionary(i => i, i => byId[i].Name));
    }

    private static List<StudentCourseLineDto> Lines(Validated x) =>
        x.Calc.Lines.Select(l => new StudentCourseLineDto(l.CourseId, x.CourseNames[l.CourseId], l.Fee, l.Discount, l.Payable)).ToList();

    public async Task<AdmissionPreviewDto> PreviewAsync(AdmitStudentRequest req, CancellationToken ct)
    {
        var x = await ValidateAsync(req, ct);
        return new AdmissionPreviewDto(Lines(x), x.Calc.TotalFee, x.Calc.TotalDiscount, x.Calc.TotalPayable);
    }

    public async Task<Outcome<StudentDetailDto>> AdmitAsync(AdmitStudentRequest req, Guid? key, CancellationToken ct)
    {
        var x = await ValidateAsync(req, ct);
        if (key is { } k0 && await db.Students.AsNoTracking().AnyAsync(s => s.IdempotencyKey == k0, ct))
            return await ReplayAsync(k0, x, ct);

        var now = clock.UtcNow;
        var student = new Student
        {
            Name = x.Name, Mobile = x.Mobile, BranchId = x.Branch.Id, ProgramId = x.Program.Id, DiscountPercent = x.Percent,
            TotalFee = x.Calc.TotalFee, DiscountAmount = x.Calc.TotalDiscount, TotalPayable = x.Calc.TotalPayable,
            IdempotencyKey = key, AdmittedAt = now,
            Courses = x.Calc.Lines.Select(l => new StudentCourse
            { CourseId = l.CourseId, ProgramId = x.Program.Id, FeeAmount = l.Fee, DiscountAmount = l.Discount, PayableAmount = l.Payable }).ToList()
        };
        db.Students.Add(student);
        try { await db.SaveChangesAsync(ct); }   // student + all snapshot lines commit atomically; the deferred DB trigger re-checks the totals
        catch (Exception e) when (key is not null && e.IsPg("23505"))
        {
            db.ChangeTracker.Clear();
            return await ReplayAsync(key.Value, x, ct);   // concurrent double-submit: the other request won
        }
        await cache.RemoveAsync(new[] { CacheKeys.BranchDue(x.Branch.Id) }, ct);
        return new Outcome<StudentDetailDto>(await GetAsync(student.Id, ct), false);
    }

    private async Task<Outcome<StudentDetailDto>> ReplayAsync(Guid key, Validated x, CancellationToken ct)
    {
        var s = await db.Students.AsNoTracking().Include(s => s.Courses).SingleAsync(s => s.IdempotencyKey == key, ct);
        var same = s.Name == x.Name && s.Mobile == x.Mobile && s.BranchId == x.Branch.Id && s.ProgramId == x.Program.Id && s.DiscountPercent == x.Percent
                   && s.Courses.Select(c => c.CourseId).OrderBy(i => i).SequenceEqual(x.CourseNames.Keys.OrderBy(i => i));
        if (!same) throw AppException.Rule("IDEMPOTENCY_KEY_REUSED", "This Idempotency-Key was already used for a different admission.");
        return new Outcome<StudentDetailDto>(await GetAsync(s.Id, ct), true);
    }

    public async Task<PagedResult<StudentListItemDto>> ListAsync(string? search, int? page, int? pageSize, CancellationToken ct)
    {
        int p = Math.Max(1, page ?? 1), size = Math.Clamp(pageSize ?? 50, 1, 200);
        IQueryable<Student> q = db.Students.AsNoTracking();
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            var namePat = "%" + Escape(search) + "%";
            var digits = new string(search.Where(char.IsAsciiDigit).ToArray());
            var onlyPhoneChars = search.All(c => char.IsAsciiDigit(c) || c is '+' or '-' or ' ');
            if (onlyPhoneChars && digits.Length > 0)
            {
                if (digits.StartsWith("880")) digits = "0" + digits[3..];
                var mobPat = "%" + Escape(digits) + "%";
                q = q.Where(s => EF.Functions.ILike(s.Name, namePat, "\\") || EF.Functions.Like(s.Mobile, mobPat, "\\"));
            }
            else q = q.Where(s => EF.Functions.ILike(s.Name, namePat, "\\"));
        }
        var total = await q.LongCountAsync(ct);
        var items = await q.OrderByDescending(s => s.AdmittedAt).ThenByDescending(s => s.Id)
            .Skip((p - 1) * size).Take(size)
            .Select(s => new
            {
                s.Id, s.Name, s.Mobile, BId = s.Branch!.Id, BName = s.Branch.Name, PId = s.Program!.Id, PName = s.Program.Name, s.TotalPayable,
                Paid = s.Payments.Where(pay => pay.Reversal == null).Sum(pay => (long?)pay.Amount) ?? 0
            }).ToListAsync(ct);
        return new PagedResult<StudentListItemDto>(
            items.Select(i => new StudentListItemDto(i.Id, i.Name, i.Mobile, new BranchRef(i.BId, i.BName), new ProgramRef(i.PId, i.PName), i.TotalPayable, i.Paid, i.TotalPayable - i.Paid)).ToList(),
            p, size, total);
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<StudentDetailDto> GetAsync(long id, CancellationToken ct)
    {
        var s = await db.Students.AsNoTracking().Include(s => s.Branch).Include(s => s.Program)
                    .Include(s => s.Courses).ThenInclude(c => c.Course)
                    .AsSplitQuery().FirstOrDefaultAsync(s => s.Id == id, ct)
                ?? throw AppException.NotFound("STUDENT_NOT_FOUND", "Student not found.");
        var pays = await db.Payments.AsNoTracking().Include(p => p.Branch).Include(p => p.Reversal)
            .Where(p => p.StudentId == id).OrderByDescending(p => p.Id).ToListAsync(ct);

        long paid = pays.Where(p => p.Reversal is null).Sum(p => p.Amount);
        var payments = pays.Select(p => new PaymentItemDto(p.Id, p.ReceiptNumber, new BranchRef(p.Branch!.Id, p.Branch.Name), p.Amount, p.Method,
            p.ReceivedAt, p.CreatedAt, p.Reversal is null ? "ACTIVE" : "REVERSED",
            p.Reversal is null ? null : new ReversalSummaryDto(p.Reversal.Id, p.Reversal.Reason, p.Reversal.ReversedAt, p.Reversal.Amount))).ToList();
        var reversals = pays.Where(p => p.Reversal is not null).OrderByDescending(p => p.Reversal!.Id)
            .Select(p => new StudentReversalDto(p.Reversal!.Id, p.Id, p.ReceiptNumber, p.Reversal.Amount, p.Reversal.Reason, p.Reversal.ReversedAt, new BranchRef(p.Branch!.Id, p.Branch.Name))).ToList();

        return new StudentDetailDto(s.Id, s.Name, s.Mobile, new BranchRef(s.Branch!.Id, s.Branch.Name), new ProgramRef(s.Program!.Id, s.Program.Name),
            s.DiscountPercent, s.AdmittedAt,
            s.Courses.OrderBy(c => c.CourseId).Select(c => new StudentCourseLineDto(c.CourseId, c.Course!.Name, c.FeeAmount, c.DiscountAmount, c.PayableAmount)).ToList(),
            s.TotalFee, s.DiscountAmount, s.TotalPayable, paid, s.TotalPayable - paid, payments, reversals);
    }
}
