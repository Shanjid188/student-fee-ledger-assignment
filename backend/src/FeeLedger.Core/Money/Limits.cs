namespace FeeLedger.Core.Money;

/// <summary>All money is whole BDT (taka) held in <see cref="long"/>. Limits keep integer math overflow-safe (see DECISIONS A-01).</summary>
public static class MoneyLimits
{
    public const long MinCourseFee = 1;
    public const long MaxCourseFee = 10_000_000;
    public const int MaxCoursesPerAdmission = 50;
    public const long MaxPayment = 500_000_000;
    public const int MaxDiscountBasisPoints = 10_000;
}

public static class PaymentMethods
{
    public const string Cash = "CASH", Bkash = "BKASH", Nagad = "NAGAD", Card = "CARD", BankTransfer = "BANK_TRANSFER";
    public static readonly IReadOnlyList<string> All = new[] { Cash, Bkash, Nagad, Card, BankTransfer };
    public static bool IsValid(string? m) => m is not null && All.Contains(m);
}
