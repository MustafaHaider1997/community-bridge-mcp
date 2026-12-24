namespace CommunityBridge.Core.Tests;

public class MoneyTests
{
    [Theory] // R-11
    [InlineData("300", 30000)]
    [InlineData("300.5", 30050)]
    [InlineData("300.05", 30005)]
    [InlineData("0.01", 1)]
    [InlineData("999999999.99", 99999999999)]
    public void Valid_amounts_become_exact_cents(string text, long expected)
    {
        Assert.True(Money.TryParseCents(text, out var cents));
        Assert.Equal(expected, cents);
    }

    [Theory] // AC-13
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1.001")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1e3")]
    [InlineData("1,000")]
    [InlineData(" 1")]
    [InlineData("1\n")]
    [InlineData("\u0661")] // Arabic-Indic digit one
    [InlineData("1000000000")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_amounts_are_rejected_not_rounded(string? text) =>
        Assert.False(Money.TryParseCents(text, out _));

    [Theory] // R-11
    [InlineData(0, "0.00")]
    [InlineData(5, "0.05")]
    [InlineData(970000, "9700.00")]
    public void Cents_format_with_two_decimals(long cents, string expected) =>
        Assert.Equal(expected, Money.Format(cents));
}
