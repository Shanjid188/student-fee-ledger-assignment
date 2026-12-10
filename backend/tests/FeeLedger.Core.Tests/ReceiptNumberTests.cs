using FeeLedger.Core.Money;

namespace FeeLedger.Core.Tests;

public class ReceiptNumberTests
{
    [Theory]
    [InlineData("001", 7, "0010000007")]
    [InlineData("001", 1, "0010000001")]
    [InlineData("042", 123, "0420000123")]
    [InlineData("999", 9_999_999, "9999999999")]
    public void Format_is_branch_code_plus_7_digit_sequence(string code, long seq, string expected)
    {
        var n = ReceiptNumber.Format(code, seq);
        n.Should().Be(expected);
        n.Length.Should().Be(10);
    }

    [Theory]
    [InlineData("1", 1)] [InlineData("0001", 1)] [InlineData("000", 1)] [InlineData("00a", 1)]
    [InlineData("001", 0)] [InlineData("001", -1)] [InlineData("001", 10_000_000)]
    public void Format_rejects_invalid_input(string code, long seq)
        => FluentActions.Invoking(() => ReceiptNumber.Format(code, seq)).Should().Throw<ArgumentException>();

    [Fact]
    public void Parse_roundtrips_and_rejects_garbage()
    {
        ReceiptNumber.TryParse("0420000123", out var code, out var seq).Should().BeTrue();
        (code, seq).Should().Be(("042", 123L));
        ReceiptNumber.TryParse("042000012", out _, out _).Should().BeFalse();
        ReceiptNumber.TryParse("04200001234", out _, out _).Should().BeFalse();
        ReceiptNumber.TryParse("04200001a3", out _, out _).Should().BeFalse();
        ReceiptNumber.TryParse("0000000001", out _, out _).Should().BeFalse();
        ReceiptNumber.TryParse(null, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void FormatBranchCode_pads_and_bounds()
    {
        ReceiptNumber.FormatBranchCode(1).Should().Be("001");
        ReceiptNumber.FormatBranchCode(999).Should().Be("999");
        FluentActions.Invoking(() => ReceiptNumber.FormatBranchCode(0)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => ReceiptNumber.FormatBranchCode(1000)).Should().Throw<ArgumentOutOfRangeException>();
    }
}
