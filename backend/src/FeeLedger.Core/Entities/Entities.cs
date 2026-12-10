namespace FeeLedger.Core.Entities;

public class Branch
{
    public long Id { get; set; }
    public string Code { get; set; } = "";          // "001".."999", receipt prefix
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public ReceiptCounter? ReceiptCounter { get; set; }
}

/// <summary>Singleton row (Id = 1), locked only when a branch is created.</summary>
public class BranchCodeAllocator { public short Id { get; set; } = 1; public int LastCode { get; set; } }

/// <summary>Per-branch transactional receipt counter. NOT a PostgreSQL sequence: increments roll back with the payment transaction.</summary>
public class ReceiptCounter
{
    public long BranchId { get; set; }
    public long LastSeq { get; set; }
    public Branch? Branch { get; set; }
}

public class TrainingProgram
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public List<Course> Courses { get; set; } = new();
}

public class Course
{
    public long Id { get; set; }
    public long ProgramId { get; set; }
    public string Name { get; set; } = "";
    public long Fee { get; set; }                   // CURRENT price only; never used for existing students
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public TrainingProgram? Program { get; set; }
}

public class CourseFeeHistory
{
    public long Id { get; set; }
    public long CourseId { get; set; }
    public long OldFee { get; set; }
    public long NewFee { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>Append-only. Totals are the admission-time snapshot.</summary>
public class Student
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Mobile { get; set; } = "";
    public long BranchId { get; set; }
    public long ProgramId { get; set; }
    public decimal DiscountPercent { get; set; }
    public long TotalFee { get; set; }
    public long DiscountAmount { get; set; }
    public long TotalPayable { get; set; }
    public Guid? IdempotencyKey { get; set; }
    public DateTimeOffset AdmittedAt { get; set; }
    public Branch? Branch { get; set; }
    public TrainingProgram? Program { get; set; }
    public List<StudentCourse> Courses { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
}

/// <summary>Fee snapshot line. Append-only.</summary>
public class StudentCourse
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long CourseId { get; set; }
    public long ProgramId { get; set; }
    public long FeeAmount { get; set; }
    public long DiscountAmount { get; set; }
    public long PayableAmount { get; set; }
    public Student? Student { get; set; }
    public Course? Course { get; set; }
}

/// <summary>Immutable. "Reversed" = existence of a <see cref="PaymentReversal"/>, never a flag on this row.</summary>
public class Payment
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long BranchId { get; set; }              // branch that received the money
    public long ReceiptSeq { get; set; }
    public string ReceiptNumber { get; set; } = "";
    public long Amount { get; set; }
    public string Method { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? IdempotencyKey { get; set; }
    public Student? Student { get; set; }
    public Branch? Branch { get; set; }
    public PaymentReversal? Reversal { get; set; }
}

/// <summary>Immutable. At most one per payment (UNIQUE payment_id).</summary>
public class PaymentReversal
{
    public long Id { get; set; }
    public long PaymentId { get; set; }
    public long BranchId { get; set; }              // = original payment's branch
    public long Amount { get; set; }                // = original payment's amount
    public string Reason { get; set; } = "";
    public DateTimeOffset ReversedAt { get; set; }  // server clock
    public Payment? Payment { get; set; }
}
