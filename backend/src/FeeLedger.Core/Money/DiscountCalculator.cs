using FeeLedger.Core.Errors;

namespace FeeLedger.Core.Money;

public sealed record CourseFeeInput(long CourseId, long Fee);
public sealed record CourseDiscountLine(long CourseId, long Fee, long Discount, long Payable);
public sealed record DiscountResult(long TotalFee, long TotalDiscount, long TotalPayable, int BasisPoints, IReadOnlyList<CourseDiscountLine> Lines);

/// <summary>
/// Integer-only discount maths. No floating point anywhere.
///  totalDiscount = round-half-up(totalFee * percent / 100)      (assignment §4; 87.5 -> 88)
///  per-course    = largest-remainder allocation of that total    (DECISIONS D-03; assignment is silent)
/// </summary>
public static class DiscountCalculator
{
    /// <summary>Percent (max 2 dp, 0..100) -> basis points (0..10000). False if out of range or &gt; 2 decimals.</summary>
    public static bool TryToBasisPoints(decimal percent, out int basisPoints)
    {
        basisPoints = 0;
        if (percent < 0m || percent > 100m) return false;
        var scaled = percent * 100m;                    // decimal arithmetic is exact here
        if (scaled != decimal.Truncate(scaled)) return false;
        basisPoints = (int)scaled;
        return true;
    }

    /// <summary>round_half_up(totalFee * bp / 10000) using integers only.</summary>
    public static long TotalDiscount(long totalFee, int basisPoints) =>
        checked((totalFee * basisPoints + 5_000L) / 10_000L);

    public static DiscountResult Calculate(IReadOnlyList<CourseFeeInput> courses, int basisPoints)
    {
        if (courses.Count < 1 || courses.Count > MoneyLimits.MaxCoursesPerAdmission)
            throw AppException.Rule("INVALID_COURSES", $"Select between 1 and {MoneyLimits.MaxCoursesPerAdmission} courses.", "courseIds");
        if (courses.Select(c => c.CourseId).Distinct().Count() != courses.Count)
            throw AppException.Rule("DUPLICATE_COURSES", "The same course was selected more than once.", "courseIds");
        if (courses.Any(c => c.Fee < MoneyLimits.MinCourseFee || c.Fee > MoneyLimits.MaxCourseFee))
            throw new InvalidOperationException("Course fee outside allowed range.");
        if (basisPoints < 0 || basisPoints > MoneyLimits.MaxDiscountBasisPoints)
            throw AppException.Rule("INVALID_DISCOUNT", "Discount must be between 0 and 100 percent.", "discountPercent");

        long total = courses.Sum(c => c.Fee);
        long d = TotalDiscount(total, basisPoints);

        // 1) floor share per course, remember the fractional remainder (as an exact integer numerator over `total`)
        var work = courses.Select((c, i) =>
        {
            long num = c.Fee * d;                       // <= 1e7 * 5e8 = 5e15, fits in long
            return new { Index = i, c.CourseId, c.Fee, Base = num / total, Rem = num % total };
        }).ToList();

        // 2) distribute the leftover units to the largest remainders; ties -> lowest courseId (deterministic)
        long leftover = d - work.Sum(w => w.Base);
        var bonus = work.OrderByDescending(w => w.Rem).ThenBy(w => w.CourseId)
                        .Take((int)leftover).Select(w => w.Index).ToHashSet();

        var lines = work.Select(w =>
        {
            long disc = w.Base + (bonus.Contains(w.Index) ? 1 : 0);
            return new CourseDiscountLine(w.CourseId, w.Fee, disc, w.Fee - disc);
        }).ToList();

        return new DiscountResult(total, d, total - d, basisPoints, lines);
    }
}
