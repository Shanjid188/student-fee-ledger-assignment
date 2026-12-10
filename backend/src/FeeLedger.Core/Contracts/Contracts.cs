namespace FeeLedger.Core.Contracts;

// ---- requests (money fields are decimal? so "10.5" is a 422 rule violation, not a 400 parse error) ----
public sealed record CreateBranchRequest(string? Name);
public sealed record CourseInput(string? Name, decimal? Fee);
public sealed record CreateProgramRequest(string? Name, List<CourseInput>? Courses);
public sealed record UpdateCourseFeeRequest(decimal? Fee);
public sealed record AdmitStudentRequest(string? Name, string? Mobile, long? BranchId, long? ProgramId, List<long>? CourseIds, decimal? DiscountPercent);
public sealed record CreatePaymentRequest(long? BranchId, decimal? Amount, string? Method, DateTimeOffset? ReceivedAt);
public sealed record ReverseRequest(string? Reason);

// ---- responses ----
public sealed record BranchDto(long Id, string Code, string Name, DateTimeOffset CreatedAt);
public sealed record BranchRef(long Id, string Name);
public sealed record BranchRefCode(long Id, string Code, string Name);
public sealed record ProgramRef(long Id, string Name);
public sealed record CourseDto(long Id, string Name, long Fee);
public sealed record ProgramDto(long Id, string Name, DateTimeOffset CreatedAt, List<CourseDto> Courses);
public sealed record CourseFeeDto(long Id, long ProgramId, string Name, long Fee, DateTimeOffset UpdatedAt);

public sealed record StudentCourseLineDto(long CourseId, string Name, long Fee, long DiscountAmount, long PayableAmount);
public sealed record AdmissionPreviewDto(List<StudentCourseLineDto> Courses, long TotalFee, long TotalDiscount, long TotalPayable);

public sealed record PaymentItemDto(long Id, string ReceiptNumber, BranchRef Branch, long Amount, string Method,
    DateTimeOffset ReceivedAt, DateTimeOffset CreatedAt, string Status, ReversalSummaryDto? Reversal);
public sealed record ReversalSummaryDto(long Id, string Reason, DateTimeOffset ReversedAt, long Amount);
public sealed record StudentReversalDto(long Id, long PaymentId, string ReceiptNumber, long Amount, string Reason, DateTimeOffset ReversedAt, BranchRef Branch);

public sealed record StudentDetailDto(long Id, string Name, string Mobile, BranchRef Branch, ProgramRef Program,
    decimal DiscountPercent, DateTimeOffset AdmittedAt, List<StudentCourseLineDto> Courses,
    long TotalFee, long TotalDiscount, long TotalPayable, long TotalPaid, long TotalDue,
    List<PaymentItemDto>? Payments, List<StudentReversalDto>? Reversals);

public sealed record StudentListItemDto(long Id, string Name, string Mobile, BranchRef Branch, ProgramRef Program,
    long TotalPayable, long TotalPaid, long TotalDue);
public sealed record PagedResult<T>(List<T> Items, int Page, int PageSize, long TotalCount);

public sealed record PaymentResultDto(long Id, long StudentId, string ReceiptNumber, BranchRefCode Branch, long Amount, string Method,
    DateTimeOffset ReceivedAt, DateTimeOffset CreatedAt, long TotalPayable, long TotalPaid, long TotalDue);
public sealed record ReversalStudentDto(long Id, long TotalPayable, long TotalPaid, long TotalDue);
public sealed record ReversalResultDto(long Id, long PaymentId, string ReceiptNumber, long Amount, string Reason,
    DateTimeOffset ReversedAt, BranchRef Branch, ReversalStudentDto Student);

public sealed record WindowDto(DateTimeOffset From, DateTimeOffset To);
public sealed record CollectionPaymentDto(long PaymentId, string ReceiptNumber, long StudentId, string StudentName, long Amount, string Method, DateTimeOffset ReceivedAt);
public sealed record CollectionReversalDto(long ReversalId, long PaymentId, string ReceiptNumber, long StudentId, string StudentName,
    long Amount, string Reason, DateTimeOffset ReversedAt, DateTimeOffset OriginalReceivedAt);
public sealed record MethodTotalDto(string Method, long Amount, int Count);
public sealed record CollectionSummaryDto(int PaymentCount, long GrossCollected, int ReversalCount, long ReversedAmount, long NetCollection, List<MethodTotalDto> ByMethod);
public sealed record CollectionReportDto(BranchRefCode Branch, string Date, string TimeZone, WindowDto WindowUtc,
    List<CollectionPaymentDto> Payments, List<CollectionReversalDto> Reversals, CollectionSummaryDto Summary);

public sealed record DueProgramDto(long ProgramId, string ProgramName, long StudentCount, long TotalPayable, long TotalPaid, long TotalDue);
public sealed record DueTotalDto(long StudentCount, long TotalPayable, long TotalPaid, long TotalDue);
public sealed record DueReportDto(BranchRefCode Branch, List<DueProgramDto> Programs, DueTotalDto GrandTotal, DateTimeOffset GeneratedAt);

/// <summary>Result of an operation that may be an idempotent replay of an earlier request.</summary>
public sealed record Outcome<T>(T Value, bool Replayed);
