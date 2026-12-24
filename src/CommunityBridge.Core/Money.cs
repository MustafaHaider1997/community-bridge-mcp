using System.Globalization;
using System.Text.RegularExpressions;

namespace CommunityBridge.Core;

/// <summary>Converts between decimal strings at the interface and whole cents everywhere else (R-11).</summary>
public static partial class Money
{
    // \z, not $: in .NET, $ also matches before a trailing newline.
    [GeneratedRegex(@"^(?<dollars>[0-9]{1,9})(\.(?<cents>[0-9]{1,2}))?\z")]
    private static partial Regex AmountPattern();

    public static bool TryParseCents(string? text, out long cents)
    {
        cents = 0;
        var match = AmountPattern().Match(text ?? "");
        if (!match.Success)
            return false;

        // "300.5" means 50 cents, so pad on the right.
        var fraction = match.Groups["cents"].Value.PadRight(2, '0');
        cents = long.Parse(match.Groups["dollars"].Value, CultureInfo.InvariantCulture) * 100
              + long.Parse(fraction, CultureInfo.InvariantCulture);
        return cents > 0;
    }

    /// <summary>Formats zero or positive cents. Balances are never negative (R-06).</summary>
    public static string Format(long cents) =>
        string.Create(CultureInfo.InvariantCulture, $"{cents / 100}.{cents % 100:00}");
}
