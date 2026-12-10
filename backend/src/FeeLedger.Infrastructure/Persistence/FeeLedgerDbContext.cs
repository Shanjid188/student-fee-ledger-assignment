using FeeLedger.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Infrastructure.Persistence;

public class FeeLedgerDbContext(DbContextOptions<FeeLedgerDbContext> options) : DbContext(options)
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BranchCodeAllocator> BranchCodeAllocator => Set<BranchCodeAllocator>();
    public DbSet<ReceiptCounter> ReceiptCounters => Set<ReceiptCounter>();
    public DbSet<TrainingProgram> Programs => Set<TrainingProgram>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseFeeHistory> CourseFeeHistory => Set<CourseFeeHistory>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentCourse> StudentCourses => Set<StudentCourse>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentReversal> PaymentReversals => Set<PaymentReversal>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.ApplyConfigurationsFromAssembly(typeof(FeeLedgerDbContext).Assembly);
    }
}
