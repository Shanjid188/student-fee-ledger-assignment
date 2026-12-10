using FeeLedger.Core.Errors;
using FeeLedger.Core.Money;

namespace FeeLedger.Core.Tests;

public class DiscountCalculatorTests
{
    private static CourseFeeInput[] Fees(params long[] fees) => fees.Select((f, i) => new CourseFeeInput(i + 1, f)).ToArray();

    [Fact] // assignment example: 87.5 -> 88
    public void Exactly_half_rounds_up_875_at_10_percent_is_88()
        => DiscountCalculator.TotalDiscount(875, 1000).Should().Be(88);

    [Theory]
    [InlineData(1, 5000, 1)]     // 0.5  -> 1
    [InlineData(3, 5000, 2)]     // 1.5  -> 2
    [InlineData(1, 4999, 0)]     // 0.4999 -> 0
    [InlineData(1, 5001, 1)]     // 0.5001 -> 1
    [InlineData(100, 1050, 11)]  // 10.5 -> 11
    [InlineData(300, 1050, 32)]  // 31.5 -> 32
    [InlineData(45000, 1050, 4725)]
    [InlineData(1000, 0, 0)]
    [InlineData(1000, 10000, 1000)]
    [InlineData(999, 3333, 333)] // 332.9967 -> 333
    public void TotalDiscount_rounds_half_up(long total, int bp, long expected)
        => DiscountCalculator.TotalDiscount(total, bp).Should().Be(expected);

    [Theory]
    [InlineData("0", 0, true)]
    [InlineData("100", 10000, true)]
    [InlineData("10.5", 1050, true)]
    [InlineData("0.01", 1, true)]
    [InlineData("99.99", 9999, true)]
    [InlineData("33.33", 3333, true)]
    [InlineData("10.50", 1050, true)]
    [InlineData("5.123", 0, false)]   // more than 2 dp: rejected, never rounded
    [InlineData("0.001", 0, false)]
    [InlineData("-0.01", 0, false)]
    [InlineData("100.01", 0, false)]
    [InlineData("101", 0, false)]
    public void Percent_to_basis_points_validation(string percent, int expectedBp, bool ok)
    {
        DiscountCalculator.TryToBasisPoints(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), out var bp).Should().Be(ok);
        if (ok) bp.Should().Be(expectedBp);
    }

    [Fact]
    public void Worked_example_three_equal_courses_10_5_percent()
    {
        var r = DiscountCalculator.Calculate(Fees(100, 100, 100), 1050);
        r.TotalDiscount.Should().Be(32);
        r.Lines.Select(l => l.Discount).Should().Equal(11, 11, 10);       // ties -> lowest courseId first
        r.Lines.Select(l => l.Payable).Should().Equal(89, 89, 90);
        r.TotalPayable.Should().Be(268);
    }

    [Fact]
    public void Doc_example_fees_15000_20000_10000_at_10_5_percent()
    {
        var r = DiscountCalculator.Calculate(Fees(15000, 20000, 10000), 1050);
        r.Lines.Select(l => l.Discount).Should().Equal(1575, 2100, 1050);
        r.TotalDiscount.Should().Be(4725);
        r.TotalPayable.Should().Be(40275);
    }

    [Fact]
    public void Three_courses_of_one_taka_at_50_percent_gives_1_1_0()
    {
        var r = DiscountCalculator.Calculate(Fees(1, 1, 1), 5000);
        r.TotalDiscount.Should().Be(2);
        r.Lines.Select(l => l.Discount).Should().Equal(1, 1, 0);
    }

    [Fact]
    public void Hundred_percent_makes_everything_free_and_zero_percent_nothing()
    {
        DiscountCalculator.Calculate(Fees(7, 11, 13), 10000).Lines.Should().OnlyContain(l => l.Payable == 0);
        DiscountCalculator.Calculate(Fees(7, 11, 13), 0).Lines.Should().OnlyContain(l => l.Discount == 0);
    }

    [Fact]
    public void Allocation_is_independent_of_input_order()
    {
        var a = new[] { new CourseFeeInput(1, 333), new CourseFeeInput(2, 777), new CourseFeeInput(3, 101) };
        var b = a.Reverse().ToArray();
        var ra = DiscountCalculator.Calculate(a, 1234).Lines.OrderBy(l => l.CourseId).ToList();
        var rb = DiscountCalculator.Calculate(b, 1234).Lines.OrderBy(l => l.CourseId).ToList();
        ra.Should().Equal(rb);
    }

    [Fact]
    public void Extreme_values_do_not_overflow()
    {
        var courses = Enumerable.Range(1, MoneyLimits.MaxCoursesPerAdmission).Select(i => new CourseFeeInput(i, MoneyLimits.MaxCourseFee)).ToArray();
        var r = DiscountCalculator.Calculate(courses, 9999);
        r.TotalFee.Should().Be(500_000_000);
        r.Lines.Sum(l => l.Discount).Should().Be(r.TotalDiscount);
    }

    [Fact] // property test: invariants over many random inputs (seeded => reproducible)
    public void Invariants_hold_for_random_inputs()
    {
        var rnd = new Random(20261210);
        for (int iter = 0; iter < 20_000; iter++)
        {
            int n = rnd.Next(1, MoneyLimits.MaxCoursesPerAdmission + 1);
            var courses = Enumerable.Range(1, n).Select(i => new CourseFeeInput(i, rnd.NextInt64(1, MoneyLimits.MaxCourseFee + 1))).ToArray();
            int bp = rnd.Next(0, 10_001);

            var r = DiscountCalculator.Calculate(courses, bp);

            r.Lines.Sum(l => l.Discount).Should().Be(r.TotalDiscount, "course discounts must sum exactly to the total discount");
            r.Lines.Sum(l => l.Payable).Should().Be(r.TotalPayable);
            r.TotalPayable.Should().Be(r.TotalFee - r.TotalDiscount);
            r.Lines.Should().OnlyContain(l => l.Discount >= 0 && l.Discount <= l.Fee && l.Payable == l.Fee - l.Discount);
            // independent oracle for the total: exact rational round-half-up using System.Numerics
            var exactNumer = new System.Numerics.BigInteger(r.TotalFee) * bp;
            var oracle = (long)((exactNumer * 2 + 10_000) / 20_000);       // floor(x/10000 + 1/2)
            r.TotalDiscount.Should().Be(oracle);
            // each course is within 1 taka of its exact proportional share
            foreach (var l in r.Lines)
            {
                double exact = (double)l.Fee * r.TotalDiscount / r.TotalFee;
                Math.Abs(l.Discount - exact).Should().BeLessThan(1.0 + 1e-6);
            }
        }
    }

    [Fact]
    public void Rejects_duplicate_empty_and_too_many_courses_and_bad_basis_points()
    {
        FluentActions.Invoking(() => DiscountCalculator.Calculate(Array.Empty<CourseFeeInput>(), 0)).Should().Throw<AppException>().Which.Code.Should().Be("INVALID_COURSES");
        FluentActions.Invoking(() => DiscountCalculator.Calculate(new[] { new CourseFeeInput(1, 5), new CourseFeeInput(1, 5) }, 0)).Should().Throw<AppException>().Which.Code.Should().Be("DUPLICATE_COURSES");
        var many = Enumerable.Range(1, 51).Select(i => new CourseFeeInput(i, 5)).ToArray();
        FluentActions.Invoking(() => DiscountCalculator.Calculate(many, 0)).Should().Throw<AppException>();
        FluentActions.Invoking(() => DiscountCalculator.Calculate(Fees(5), 10001)).Should().Throw<AppException>().Which.Code.Should().Be("INVALID_DISCOUNT");
    }
}
