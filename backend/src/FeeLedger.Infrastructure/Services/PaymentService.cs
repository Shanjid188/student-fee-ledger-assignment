using FeeLedger.Core.Abstractions;
using FeeLedger.Core.Contracts;
using FeeLedger.Core.Entities;
using FeeLedger.Core.Errors;
using FeeLedger.Core.Money;
using FeeLedger.Core.Time;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Infrastructure.Services;

/// <summary>
/// Payments and reversals. PostgreSQL is the only authority. Every money-changing request runs in ONE transaction that
/// first takes a row lock on the student (FOR NO KEY UPDATE), so payments and reversals for the same student are
/// serialised across all app instances, while different students never block each other. The receipt number comes from a
/// per-branch counter row updated in the same transaction (no SEQUENCE): a rollback gives the number back, so receipts are gapless.
/// </summary>
public sealed class PaymentService(FeeLedgerDbContext db, ICacheStore cache, IClock clock)
{
    public async Task<Outcome<PaymentResultDto>> CreateAsync(long studentId, CreatePaymentRequest req, Guid? key, CancellationToken ct)
    {
        var errors = new List<FieldError>();
        var amount = Db.ToWhole(req.Amount);
        bool amountBad = amount is null or < 1 || amount > MoneyLimits.MaxPayment;
        if (amountBad) errors.Add(new FieldError("amount", $"Amount must be a whole number of taka between 1 and {MoneyLimits.MaxPayment:N0}."));
        if (req.BranchId is not > 0) errors.Add(new FieldError("branchId", "Receiving branch is required."));
        if (!PaymentMethods.IsValid(req.Method)) errors.Add(new FieldError("method", $"Method must be one of {string.Join(", ", PaymentMethods.All)}."));
        var now = clock.UtcNow;
        bool future = req.ReceivedAt is { } ra && ra > now;
        if (future) errors.Add(new FieldError("receivedAt", "Received time cannot be in the future."));
        if (errors.Count > 0)
        {
            var code = amountBad ? "INVALID_AMOUNT" : errors.Count == 1 && future ? "RECEIVED_AT_IN_FUTURE" : "VALIDATION_ERROR";
            throw new AppException(code, errors.Count == 1 ? errors[0].Message : "Some fields are invalid. Please correct them and try again.", ErrorKind.Validation, errors);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SetLockTimeout(ct);
            var student = await LockStudentAsync(studentId, ct);

            if (key is { } k)
            {
                var prior = await db.Payments.AsNoTracking().Include(p => p.Branch)
                    .FirstOrDefaultAsync(p => p.StudentId == studentId && p.IdempotencyKey == k, ct);
                if (prior is not null)
                {
                    bool same = prior.BranchId == req.BranchId && prior.Amount == amount && prior.Method == req.Method
                                && (req.ReceivedAt is null || prior.ReceivedAt == req.ReceivedAt.Value);
                    if (!same) throw AppException.Rule("IDEMPOTENCY_KEY_REUSED", "This Idempotency-Key was already used for a different payment.");
                    var paidNow = await PaidAsync(studentId, ct);
                    return new Outcome<PaymentResultDto>(ToResult(prior, student.TotalPayable, paidNow), true);
                }
            }

            var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == req.BranchId, ct)
                         ?? throw AppException.Rule("BRANCH_NOT_FOUND", "The receiving branch does not exist.", "branchId");

            var paid = await PaidAsync(studentId, ct);
            var due = student.TotalPayable - paid;
            if (amount > due)
                throw new AppException("PAYMENT_EXCEEDS_DUE",
                    due == 0 ? "This student has no due amount left; no further payment can be accepted."
                             : $"Payment of {amount} exceeds the current due of {due}.",
                    ErrorKind.Validation, new[] { new FieldError("amount", $"Must not exceed the current due ({due}).") });

            var seq = (await db.Database.SqlQuery<long>(
                $"UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id = {branch.Id} RETURNING last_seq AS \"Value\"").ToListAsync(ct)).Single();

            var payment = new Payment
            {
                StudentId = studentId, BranchId = branch.Id, ReceiptSeq = seq, ReceiptNumber = ReceiptNumber.Format(branch.Code.Trim(), seq),
                Amount = amount!.Value, Method = req.Method!, ReceivedAt = req.ReceivedAt ?? now, CreatedAt = now, IdempotencyKey = key
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await cache.RemoveAsync(new[] { CacheKeys.Collection(branch.Id, BusinessDay.DateOf(payment.ReceivedAt)), CacheKeys.BranchDue(student.BranchId) }, ct);
            payment.Branch = branch;
            return new Outcome<PaymentResultDto>(ToResult(payment, student.TotalPayable, paid + payment.Amount), false);
        }
        catch (Exception e) when (e.IsPg("23514", "ck_receipt_counters_last_seq"))
        {
            throw AppException.Conflict("RECEIPT_CAPACITY_EXHAUSTED", "This branch has used all of its receipt numbers. Contact an administrator.");
        }
    }

    public async Task<ReversalResultDto> ReverseAsync(long paymentId, ReverseRequest req, CancellationToken ct)
    {
        var reason = Db.Clean(req.Reason);
        if (string.IsNullOrEmpty(reason)) throw AppException.Rule("REASON_REQUIRED", "A reason is required to reverse a payment.", "reason");
        if (reason.Length > 500) throw AppException.Rule("REASON_TOO_LONG", "Reason must be at most 500 characters.", "reason");

        var pay = await db.Payments.AsNoTracking().Include(p => p.Branch).FirstOrDefaultAsync(p => p.Id == paymentId, ct)
                  ?? throw AppException.NotFound("PAYMENT_NOT_FOUND", "Payment not found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SetLockTimeout(ct);
            var student = await LockStudentAsync(pay.StudentId, ct);     // same lock as payments => serialised per student
            if (await db.PaymentReversals.AnyAsync(r => r.PaymentId == paymentId, ct))
                throw AppException.Conflict("ALREADY_REVERSED", "This payment has already been reversed.");

            var rev = new PaymentReversal { PaymentId = pay.Id, BranchId = pay.BranchId, Amount = pay.Amount, Reason = reason, ReversedAt = clock.UtcNow };
            db.PaymentReversals.Add(rev);
            await db.SaveChangesAsync(ct);
            var paid = await PaidAsync(pay.StudentId, ct);
            await tx.CommitAsync(ct);

            await cache.RemoveAsync(new[] { CacheKeys.Collection(pay.BranchId, BusinessDay.DateOf(rev.ReversedAt)), CacheKeys.BranchDue(student.BranchId) }, ct);
            return new ReversalResultDto(rev.Id, pay.Id, pay.ReceiptNumber, rev.Amount, rev.Reason, rev.ReversedAt,
                new BranchRef(pay.Branch!.Id, pay.Branch.Name), new ReversalStudentDto(student.Id, student.TotalPayable, paid, student.TotalPayable - paid));
        }
        catch (Exception e) when (e.IsPg("23505"))
        {
            throw AppException.Conflict("ALREADY_REVERSED", "This payment has already been reversed.");
        }
    }

    /// <summary>Row lock that serialises all money changes for one student. Throws 404 when the student does not exist.</summary>
    private async Task<Student> LockStudentAsync(long studentId, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<long>($"SELECT id AS \"Value\" FROM students WHERE id = {studentId} FOR NO KEY UPDATE").ToListAsync(ct);
        if (rows.Count == 0) throw AppException.NotFound("STUDENT_NOT_FOUND", "Student not found.");
        return await db.Students.AsNoTracking().SingleAsync(s => s.Id == studentId, ct);
    }

    private async Task<long> PaidAsync(long studentId, CancellationToken ct) =>
        await db.Payments.Where(p => p.StudentId == studentId && p.Reversal == null).SumAsync(p => (long?)p.Amount, ct) ?? 0;

    private static PaymentResultDto ToResult(Payment p, long payable, long paid) =>
        new(p.Id, p.StudentId, p.ReceiptNumber, new BranchRefCode(p.Branch!.Id, p.Branch.Code.Trim(), p.Branch.Name), p.Amount, p.Method,
            p.ReceivedAt, p.CreatedAt, payable, paid, payable - paid);
}
