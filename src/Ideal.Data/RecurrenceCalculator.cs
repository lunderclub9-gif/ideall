using System.Globalization;

namespace Ideal.Data;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly
}

/// <summary>
/// A deliberately small, validated RFC-5545-inspired rule subset:
/// FREQ=DAILY|WEEKLY|MONTHLY|YEARLY;INTERVAL=n;BYDAY=MO,TU,...;COUNT=n;UNTIL=yyyyMMddTHHmmssZ.
/// BYDAY is supported for daily and weekly schedules. Monthly/yearly schedules retain the
/// original day-of-month (clamped to the target month's last day).
/// </summary>
public sealed record RecurrenceRule(
    RecurrenceFrequency Frequency,
    int Interval,
    IReadOnlySet<DayOfWeek> ByDays,
    int? Count,
    DateTimeOffset? UntilUtc)
{
    private static readonly Dictionary<string, DayOfWeek> DayCodes = new(StringComparer.Ordinal)
    {
        ["MO"] = DayOfWeek.Monday,
        ["TU"] = DayOfWeek.Tuesday,
        ["WE"] = DayOfWeek.Wednesday,
        ["TH"] = DayOfWeek.Thursday,
        ["FR"] = DayOfWeek.Friday,
        ["SA"] = DayOfWeek.Saturday,
        ["SU"] = DayOfWeek.Sunday
    };

    public static RecurrenceRule Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new FormatException("A recurrence rule is required.");

        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0 || separator == part.Length - 1)
                throw new FormatException("Invalid recurrence rule component.");
            var key = part[..separator].Trim().ToUpperInvariant();
            var fieldValue = part[(separator + 1)..].Trim();
            if (!fields.TryAdd(key, fieldValue))
                throw new FormatException($"Duplicate recurrence field: {key}.");
        }

        if (!fields.TryGetValue("FREQ", out var frequencyText))
            throw new FormatException("FREQ is required.");

        var frequency = frequencyText.ToUpperInvariant() switch
        {
            "DAILY" => RecurrenceFrequency.Daily,
            "WEEKLY" => RecurrenceFrequency.Weekly,
            "MONTHLY" => RecurrenceFrequency.Monthly,
            "YEARLY" => RecurrenceFrequency.Yearly,
            _ => throw new FormatException("Unsupported recurrence frequency.")
        };

        var interval = fields.TryGetValue("INTERVAL", out var intervalText)
            ? int.TryParse(intervalText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedInterval)
                ? parsedInterval
                : throw new FormatException("INTERVAL must be an integer.")
            : 1;
        if (interval is < 1 or > 366)
            throw new FormatException("INTERVAL must be between 1 and 366.");

        var byDays = new HashSet<DayOfWeek>();
        if (fields.TryGetValue("BYDAY", out var byDayText))
        {
            if (frequency is not (RecurrenceFrequency.Daily or RecurrenceFrequency.Weekly))
                throw new FormatException("BYDAY is supported only for daily and weekly schedules.");
            foreach (var code in byDayText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!DayCodes.TryGetValue(code.ToUpperInvariant(), out var day))
                    throw new FormatException($"Unsupported BYDAY value: {code}.");
                byDays.Add(day);
            }
            if (byDays.Count == 0)
                throw new FormatException("BYDAY must contain at least one day.");
        }

        int? count = null;
        if (fields.TryGetValue("COUNT", out var countText))
        {
            if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCount) || parsedCount is < 1 or > 100_000)
                throw new FormatException("COUNT must be between 1 and 100000.");
            count = parsedCount;
        }

        DateTimeOffset? until = null;
        if (fields.TryGetValue("UNTIL", out var untilText))
        {
            if (count.HasValue)
                throw new FormatException("COUNT and UNTIL cannot be used together.");
            if (!DateTimeOffset.TryParseExact(untilText, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedUntil))
                throw new FormatException("UNTIL must use UTC format yyyyMMddTHHmmssZ.");
            until = parsedUntil;
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FREQ", "INTERVAL", "BYDAY", "COUNT", "UNTIL" };
        var unknown = fields.Keys.FirstOrDefault(k => !known.Contains(k));
        if (unknown is not null)
            throw new FormatException($"Unsupported recurrence field: {unknown}.");

        return new RecurrenceRule(frequency, interval, byDays, count, until);
    }
}

/// <summary>
/// Calculates recurring instants from the original local wall-clock time. Invalid DST
/// times move forward to the first valid minute; ambiguous fall-back times choose the
/// earlier UTC instant (the larger UTC offset), ensuring exactly one occurrence.
/// </summary>
public static class RecurrenceCalculator
{
    private const int MaxScannedDays = 200_000;

    public static IReadOnlyList<DateTimeOffset> Between(
        DateTimeOffset startAtUtc,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        string ruleText,
        TimeZoneInfo timeZone,
        int maxResults = 10_000)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (toUtc < fromUtc || maxResults < 1)
            return Array.Empty<DateTimeOffset>();

        var rule = RecurrenceRule.Parse(ruleText);
        var startLocal = TimeZoneInfo.ConvertTime(startAtUtc, timeZone).DateTime;
        startLocal = DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified);
        var endLocal = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(toUtc, timeZone).DateTime, DateTimeKind.Unspecified);
        var localTime = startLocal.TimeOfDay;
        var firstDate = startLocal.Date;
        var lastDate = endLocal.Date;
        var results = new List<DateTimeOffset>();
        var generated = 0;
        var scanned = 0;

        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            if (++scanned > MaxScannedDays)
                throw new InvalidOperationException("Recurrence range exceeds the supported calculation horizon.");
            if (!Matches(date, firstDate, rule))
                continue;

            var local = DateTime.SpecifyKind(date.Add(localTime), DateTimeKind.Unspecified);
            var occurrence = ResolveLocal(local, timeZone);
            if (occurrence < startAtUtc.ToUniversalTime())
                continue;
            if (rule.UntilUtc.HasValue && occurrence > rule.UntilUtc.Value)
                break;

            generated++;
            if (rule.Count.HasValue && generated > rule.Count.Value)
                break;
            if (occurrence >= fromUtc.ToUniversalTime() && occurrence <= toUtc.ToUniversalTime())
            {
                results.Add(occurrence);
                if (results.Count >= maxResults)
                    break;
            }
        }

        return results;
    }

    private static bool Matches(DateTime date, DateTime anchor, RecurrenceRule rule)
    {
        var days = (date.Date - anchor.Date).Days;
        var dayMatches = rule.ByDays.Count == 0 || rule.ByDays.Contains(date.DayOfWeek);
        return rule.Frequency switch
        {
            RecurrenceFrequency.Daily => days % rule.Interval == 0 && dayMatches,
            RecurrenceFrequency.Weekly =>
                WeekIndex(date, anchor) % rule.Interval == 0 &&
                (rule.ByDays.Count == 0 ? date.DayOfWeek == anchor.DayOfWeek : dayMatches),
            RecurrenceFrequency.Monthly =>
                MonthIndex(date, anchor) % rule.Interval == 0 &&
                date.Day == Math.Min(anchor.Day, DateTime.DaysInMonth(date.Year, date.Month)),
            RecurrenceFrequency.Yearly =>
                (date.Year - anchor.Year) % rule.Interval == 0 &&
                date.Month == anchor.Month &&
                date.Day == Math.Min(anchor.Day, DateTime.DaysInMonth(date.Year, date.Month)),
            _ => false
        };
    }

    private static int WeekIndex(DateTime date, DateTime anchor)
    {
        var dateWeek = date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        var anchorWeek = anchor.Date.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
        return (dateWeek - anchorWeek).Days / 7;
    }

    private static int MonthIndex(DateTime date, DateTime anchor) =>
        (date.Year - anchor.Year) * 12 + date.Month - anchor.Month;

    private static DateTimeOffset ResolveLocal(DateTime local, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(local))
        {
            var adjusted = local;
            for (var i = 0; i < 180 && zone.IsInvalidTime(adjusted); i++)
                adjusted = adjusted.AddMinutes(1);
            if (zone.IsInvalidTime(adjusted))
                throw new InvalidOperationException("Could not resolve an invalid local time.");
            local = adjusted;
        }

        if (zone.IsAmbiguousTime(local))
        {
            var offset = zone.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(local, offset).ToUniversalTime();
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
