using FeeLedger.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeeLedger.Infrastructure.Persistence;

// Column names are snake_case via EFCore.NamingConventions. Money = bigint. Timestamps = timestamptz (UTC).
// Case-insensitive unique indexes, immutability triggers, the balances view and the deferred totals trigger
// are added by the hand-written migration `IntegrityObjects` (EF cannot model them).

internal sealed class BranchConfig : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.ToTable("branches", t => t.HasCheckConstraint("ck_branches_code", "code ~ '^[0-9]{3}$' AND code <> '000'"));
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Code).HasColumnType("character(3)").IsRequired();
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        b.HasIndex(x => x.Code).IsUnique();
        b.HasOne(x => x.ReceiptCounter).WithOne(c => c.Branch).HasForeignKey<ReceiptCounter>(c => c.BranchId);
    }
}

internal sealed class BranchCodeAllocatorConfig : IEntityTypeConfiguration<BranchCodeAllocator>
{
    public void Configure(EntityTypeBuilder<BranchCodeAllocator> b)
    {
        b.ToTable("branch_code_allocator", t =>
        {
            t.HasCheckConstraint("ck_allocator_singleton", "id = 1");
            t.HasCheckConstraint("ck_allocator_last_code", "last_code BETWEEN 0 AND 999");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasData(new BranchCodeAllocator { Id = 1, LastCode = 0 });
    }
}

internal sealed class ReceiptCounterConfig : IEntityTypeConfiguration<ReceiptCounter>
{
    public void Configure(EntityTypeBuilder<ReceiptCounter> b)
    {
        b.ToTable("receipt_counters", t => t.HasCheckConstraint("ck_receipt_counters_last_seq", "last_seq BETWEEN 0 AND 9999999"));
        b.HasKey(x => x.BranchId);
        b.Property(x => x.BranchId).ValueGeneratedNever();
        b.Property(x => x.LastSeq).HasDefaultValue(0L);
    }
}

internal sealed class ProgramConfig : IEntityTypeConfiguration<TrainingProgram>
{
    public void Configure(EntityTypeBuilder<TrainingProgram> b)
    {
        b.ToTable("programs", t => t.HasCheckConstraint("ck_programs_name", "btrim(name) <> ''"));
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
    }
}

internal sealed class CourseConfig : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> b)
    {
        b.ToTable("courses", t =>
        {
            t.HasCheckConstraint("ck_courses_fee", "fee > 0 AND fee <= 10000000");
            t.HasCheckConstraint("ck_courses_name", "btrim(name) <> ''");
        });
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        b.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        b.HasAlternateKey(x => new { x.Id, x.ProgramId }).HasName("ak_courses_id_program_id");   // target of composite FK
        b.HasOne(x => x.Program).WithMany(p => p.Courses).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CourseFeeHistoryConfig : IEntityTypeConfiguration<CourseFeeHistory>
{
    public void Configure(EntityTypeBuilder<CourseFeeHistory> b)
    {
        b.ToTable("course_fee_history");
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.ChangedAt).HasDefaultValueSql("now()");
        b.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentConfig : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("students", t =>
        {
            t.HasCheckConstraint("ck_students_name", "btrim(name) <> ''");
            t.HasCheckConstraint("ck_students_mobile", "mobile ~ '^01[3-9][0-9]{8}$'");
            t.HasCheckConstraint("ck_students_discount_percent", "discount_percent BETWEEN 0 AND 100");
            t.HasCheckConstraint("ck_students_total_fee", "total_fee > 0");
            t.HasCheckConstraint("ck_students_discount_range", "discount_amount BETWEEN 0 AND total_fee");
            t.HasCheckConstraint("ck_students_payable", "total_payable = total_fee - discount_amount");
        });
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.Mobile).HasMaxLength(11).IsRequired();
        b.Property(x => x.DiscountPercent).HasPrecision(5, 2);
        b.Property(x => x.AdmittedAt).HasDefaultValueSql("now()");
        b.HasAlternateKey(x => new { x.Id, x.ProgramId }).HasName("ak_students_id_program_id");
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => x.BranchId);
        b.HasIndex(x => x.ProgramId);
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentCourseConfig : IEntityTypeConfiguration<StudentCourse>
{
    public void Configure(EntityTypeBuilder<StudentCourse> b)
    {
        b.ToTable("student_courses", t =>
        {
            t.HasCheckConstraint("ck_sc_fee", "fee_amount > 0");
            t.HasCheckConstraint("ck_sc_discount_range", "discount_amount BETWEEN 0 AND fee_amount");
            t.HasCheckConstraint("ck_sc_payable", "payable_amount = fee_amount - discount_amount");
        });
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.HasIndex(x => new { x.StudentId, x.CourseId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        // composite FKs guarantee the course belongs to the student's program
        b.HasOne(x => x.Student).WithMany(s => s.Courses)
            .HasForeignKey(x => new { x.StudentId, x.ProgramId })
            .HasPrincipalKey(s => new { s.Id, s.ProgramId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Course).WithMany()
            .HasForeignKey(x => new { x.CourseId, x.ProgramId })
            .HasPrincipalKey(c => new { c.Id, c.ProgramId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentConfig : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments", t =>
        {
            t.HasCheckConstraint("ck_payments_amount", "amount > 0");
            t.HasCheckConstraint("ck_payments_method", "method IN ('CASH','BKASH','NAGAD','CARD','BANK_TRANSFER')");
            t.HasCheckConstraint("ck_payments_receipt_format", "receipt_number ~ '^[0-9]{10}$'");
            t.HasCheckConstraint("ck_payments_seq_range", "receipt_seq BETWEEN 1 AND 9999999");
            t.HasCheckConstraint("ck_payments_receipt_matches_seq", "substring(receipt_number from 4)::bigint = receipt_seq");
        });
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.ReceiptNumber).HasColumnType("character(10)").IsRequired();
        b.Property(x => x.Method).HasMaxLength(20).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        b.HasIndex(x => x.ReceiptNumber).IsUnique();
        b.HasIndex(x => new { x.BranchId, x.ReceiptSeq }).IsUnique();
        b.HasIndex(x => new { x.StudentId, x.IdempotencyKey }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => new { x.BranchId, x.ReceivedAt });
        b.HasAlternateKey(x => new { x.Id, x.BranchId, x.Amount }).HasName("ak_payments_id_branch_amount");
        b.HasOne(x => x.Student).WithMany(s => s.Payments).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentReversalConfig : IEntityTypeConfiguration<PaymentReversal>
{
    public void Configure(EntityTypeBuilder<PaymentReversal> b)
    {
        b.ToTable("payment_reversals", t =>
        {
            t.HasCheckConstraint("ck_reversals_reason", "btrim(reason) <> ''");
            t.HasCheckConstraint("ck_reversals_amount", "amount > 0");
        });
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.HasIndex(x => x.PaymentId).IsUnique();                      // <- a payment can be reversed only once
        b.HasIndex(x => new { x.BranchId, x.ReversedAt });
        // branch and amount are copied from the payment and verified by the composite FK
        b.HasOne(x => x.Payment).WithOne(p => p.Reversal)
            .HasForeignKey<PaymentReversal>(x => new { x.PaymentId, x.BranchId, x.Amount })
            .HasPrincipalKey<Payment>(p => new { p.Id, p.BranchId, p.Amount }).OnDelete(DeleteBehavior.Restrict);
    }
}
