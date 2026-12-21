using System.Globalization;

namespace WingBuildHandbook.Domain;

public static class InvariantFormat
{
    /// <summary>The number in the invariant culture (a dot for decimals), so a message reads the same on every machine.</summary>
    public static string ToInvariant(this double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
}
