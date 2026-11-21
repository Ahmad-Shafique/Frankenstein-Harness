using System.Globalization;

namespace Harness.Core;

public static class DeliveryDeadline
{
    public static bool TryResolve(string text, DateTimeOffset startedAt, TimeZoneInfo zone, out DateTimeOffset? deadline)
    {
        deadline = null;
        if (text == "none") return true;
        try
        {
            DateTime local;
            if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                local = date.ToDateTime(TimeOnly.MinValue);
            else
            {
                var isMonths = text.EndsWith("mo", StringComparison.Ordinal);
                if (!isMonths && !text.EndsWith('d')) return false;
                if (!int.TryParse(text.AsSpan(0, text.Length - (isMonths ? 2 : 1)), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var count) || count <= 0) return false;
                var start = TimeZoneInfo.ConvertTime(startedAt, zone).DateTime;
                local = isMonths ? start.AddMonths(count) : start.AddDays(count);
            }
            deadline = TimeZoneInfo.ConvertTimeToUtc(local, zone);
            return true;
        }
        catch (ArgumentException) { return false; }
    }
}
