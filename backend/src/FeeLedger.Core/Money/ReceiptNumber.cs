using System.Globalization;

namespace FeeLedger.Core.Money;

/// <summary>Receipt layout: 3-digit branch code + 7-digit per-branch sequence = 10 digits (DECISIONS D-02).</summary>
public static class ReceiptNumber
{
    public const int CodeLength = 3, SequenceLength = 7, TotalLength = 10;
    public const long MaxSequence = 9_999_999;
    public const int MaxBranchCode = 999;

    public static string FormatBranchCode(int code) =>
        code is >= 1 and <= MaxBranchCode ? code.ToString("D3", CultureInfo.InvariantCulture)
                                          : throw new ArgumentOutOfRangeException(nameof(code));

    public static string Format(string branchCode, long sequence)
    {
        if (branchCode is not { Length: CodeLength } || !branchCode.All(char.IsAsciiDigit) || branchCode == "000")
            throw new ArgumentException("Branch code must be 3 digits, 001-999.", nameof(branchCode));
        if (sequence < 1 || sequence > MaxSequence)
            throw new ArgumentOutOfRangeException(nameof(sequence));
        return branchCode + sequence.ToString("D7", CultureInfo.InvariantCulture);
    }

    public static bool TryParse(string? number, out string branchCode, out long sequence)
    {
        branchCode = ""; sequence = 0;
        if (number is not { Length: TotalLength } || !number.All(char.IsAsciiDigit)) return false;
        branchCode = number[..CodeLength];
        sequence = long.Parse(number[CodeLength..], CultureInfo.InvariantCulture);
        return branchCode != "000" && sequence >= 1;
    }
}
