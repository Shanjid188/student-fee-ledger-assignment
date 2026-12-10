using FeeLedger.Core.Abstractions;
using FeeLedger.Core.Contracts;
using FeeLedger.Core.Errors;
using FeeLedger.Core.Time;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Infrastructure.Services;

public sealed class ReportService(FeeLedgerDbContext db, ICacheStore cache, IClock clock)
{
    /// <summary>
    /// Daily collection for one branch and one Asia/Dhaka business date.
    /// Payments: received_at in the day's UTC window at that branch (never annotated with later reversals).
    /// Reversals: reversed_at in the window, against the ORIGINAL payment's branch (may reference earlier days' payments).
    /// </summary>
    public async Task<CollectionReportDto> CollectionAsync(long branchId, string? dateText, CancellationToken ct)
    {
        if (!BusinessDay.TryParseDate(dateText, out var date))
            throw AppException.BadRequest("INVALID_DATE", "Date is required in the format YYYY-MM-DD, e.g. 2026-12-10.");
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
                     ?? throw AppException.NotFound("BRANCH_NOT_FOUND", "Branch not found.");

        var key = CacheKeys.Collection(branchId, date);
        var hit = await cache.GetAsync<CollectionReportDto>(key, ct);
        if (hit is not null) return hit;

        var (from, to) = BusinessDay.Window(date);
        var pays = await db.Payments.AsNoTracking().Where(p => p.BranchId == branchId && p.ReceivedAt >= from && p.ReceivedAt < to)
            .OrderBy(p => p.ReceivedAt).ThenBy(p => p.Id)
            .Select(p => new CollectionPaymentDto(p.Id, p.ReceiptNumber, p.StudentId, p.Student!.Name, p.Amount, p.Method, p.ReceivedAt)).ToListAsync(ct);
        var revs = await db.PaymentReversals.AsNoTracking().Where(r => r.BranchId == branchId && r.ReversedAt >= from && r.ReversedAt < to)
            .OrderBy(r => r.ReversedAt).ThenBy(r => r.Id)
            .Select(r => new CollectionReversalDto(r.Id, r.PaymentId, r.Payment!.ReceiptNumber, r.Payment.StudentId, r.Payment.Student!.Name,
                r.Amount, r.Reason, r.ReversedAt, r.Payment.ReceivedAt)).ToListAsync(ct);

        long gross = pays.Sum(p => p.Amount), reversed = revs.Sum(r => r.Amount);
        var byMethod = pays.GroupBy(p => p.Method).OrderBy(g => g.Key).Select(g => new MethodTotalDto(g.Key, g.Sum(x => x.Amount), g.Count())).ToList();
        var report = new CollectionReportDto(new BranchRefCode(branch.Id, branch.Code.Trim(), branch.Name), date.ToString("yyyy-MM-dd"), BusinessDay.TimeZoneId,
            new WindowDto(from, to), pays, revs, new CollectionSummaryDto(pays.Count, gross, revs.Count, reversed, gross - reversed, byMethod));
        await cache.SetAsync(key, report, Db.ReportTtl, ct);
        return report;
    }

    /// <summary>Bonus: total payable / paid / due per program for students admitted at the branch.</summary>
    public async Task<DueReportDto> DueAsync(long branchId, CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
                     ?? throw AppException.NotFound("BRANCH_NOT_FOUND", "Branch not found.");
        var key = CacheKeys.BranchDue(branchId);
        var hit = await cache.GetAsync<DueReportDto>(key, ct);
        if (hit is not null) return hit;

        var rows = await db.Database.SqlQuery<DueRow>($"""
            SELECT pr.id AS program_id, pr.name AS program_name, COUNT(*)::bigint AS student_count,
                   COALESCE(SUM(b.total_payable),0)::bigint AS total_payable, COALESCE(SUM(b.total_paid),0)::bigint AS total_paid,
                   COALESCE(SUM(b.total_due),0)::bigint AS total_due
            FROM v_student_balances b
            JOIN students s ON s.id = b.student_id
            JOIN programs pr ON pr.id = s.program_id
            WHERE s.branch_id = {branchId}
            GROUP BY pr.id, pr.name ORDER BY pr.name, pr.id
            """).ToListAsync(ct);
        var programs = rows.Select(r => new DueProgramDto(r.ProgramId, r.ProgramName, r.StudentCount, r.TotalPayable, r.TotalPaid, r.TotalDue)).ToList();
        var report = new DueReportDto(new BranchRefCode(branch.Id, branch.Code.Trim(), branch.Name), programs,
            new DueTotalDto(programs.Sum(p => p.StudentCount), programs.Sum(p => p.TotalPayable), programs.Sum(p => p.TotalPaid), programs.Sum(p => p.TotalDue)), clock.UtcNow);
        await cache.SetAsync(key, report, Db.ReportTtl, ct);
        return report;
    }

    public sealed class DueRow
    {
        public long ProgramId { get; set; }
        public string ProgramName { get; set; } = "";
        public long StudentCount { get; set; }
        public long TotalPayable { get; set; }
        public long TotalPaid { get; set; }
        public long TotalDue { get; set; }
    }
}
