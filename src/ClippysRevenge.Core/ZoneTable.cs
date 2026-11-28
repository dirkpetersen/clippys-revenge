using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClippysRevenge.Core;

/// <param name="Label">Season-independent label, or null (shown with the offset label).</param>
public sealed record KnownZone(string IanaId, string WindowsId, string? Label, bool European);

/// <summary>SPEC 21.10: the fixed zone table, country domains and zone names from the user. Pure, compiled-in.</summary>
public static partial class ZoneTable
{
    private static readonly TimeSpan MaxOffset = TimeSpan.FromHours(14);

    private static KnownZone K(string iana, string windows, string? label) =>
        new(iana, windows, label, IsEuropean(iana));

    public static IReadOnlyList<KnownZone> Known { get; } =
    [
        K("America/Los_Angeles", "Pacific Standard Time", "PT"),
        K("America/Denver", "Mountain Standard Time", "MT"),
        K("America/Phoenix", "US Mountain Standard Time", "MT"),
        K("America/Chicago", "Central Standard Time", "CT"),
        K("America/New_York", "Eastern Standard Time", "ET"),
        K("America/Halifax", "Atlantic Standard Time", "AT"),
        K("America/St_Johns", "Newfoundland Standard Time", "NT"),
        K("America/Anchorage", "Alaskan Standard Time", "AKT"),
        K("Pacific/Honolulu", "Hawaiian Standard Time", "HT"),
        K("America/Mexico_City", "Central Standard Time (Mexico)", null),
        K("America/Bogota", "SA Pacific Standard Time", null),
        K("America/Lima", "SA Pacific Standard Time", null),
        K("America/Caracas", "Venezuela Standard Time", null),
        K("America/Santiago", "Pacific SA Standard Time", null),
        K("America/Sao_Paulo", "E. South America Standard Time", "BRT"),
        K("America/Argentina/Buenos_Aires", "Argentina Standard Time", "ART"),
        K("America/Montevideo", "Montevideo Standard Time", null),
        K("Europe/London", "GMT Standard Time", "UK"),
        K("Europe/Lisbon", "GMT Standard Time", "WET"),
        K("Europe/Dublin", "GMT Standard Time", "WET"),
        K("Atlantic/Faroe", "GMT Standard Time", "WET"),
        K("Atlantic/Reykjavik", "Greenwich Standard Time", null),
        K("Europe/Berlin", "W. Europe Standard Time", "CET"),
        K("Europe/Helsinki", "FLE Standard Time", "EET"),
        K("Europe/Minsk", "Belarus Standard Time", null),
        K("Europe/Istanbul", "Turkey Standard Time", "TRT"),
        K("Europe/Moscow", "Russian Standard Time", "MSK"),
        K("Africa/Casablanca", "Morocco Standard Time", null),
        K("Africa/Accra", "Greenwich Standard Time", null),
        K("Africa/Lagos", "W. Central Africa Standard Time", "WAT"),
        K("Africa/Cairo", "Egypt Standard Time", null),
        K("Africa/Johannesburg", "South Africa Standard Time", "SAST"),
        K("Africa/Nairobi", "E. Africa Standard Time", "EAT"),
        K("Asia/Jerusalem", "Israel Standard Time", null),
        K("Asia/Riyadh", "Arab Standard Time", null),
        K("Asia/Qatar", "Arab Standard Time", null),
        K("Asia/Dubai", "Arabian Standard Time", "GST"),
        K("Asia/Karachi", "Pakistan Standard Time", "PKT"),
        K("Asia/Kolkata", "India Standard Time", "IST"),
        K("Asia/Colombo", "Sri Lanka Standard Time", null),
        K("Asia/Kathmandu", "Nepal Standard Time", null),
        K("Asia/Dhaka", "Bangladesh Standard Time", null),
        K("Asia/Bangkok", "SE Asia Standard Time", null),
        K("Asia/Ho_Chi_Minh", "SE Asia Standard Time", null),
        K("Asia/Kuala_Lumpur", "Singapore Standard Time", null),
        K("Asia/Singapore", "Singapore Standard Time", "SGT"),
        K("Asia/Manila", "Singapore Standard Time", null),
        K("Asia/Shanghai", "China Standard Time", null),
        K("Asia/Hong_Kong", "China Standard Time", "HKT"),
        K("Asia/Taipei", "Taipei Standard Time", null),
        K("Asia/Seoul", "Korea Standard Time", "KST"),
        K("Asia/Tokyo", "Tokyo Standard Time", "JST"),
        K("Australia/Perth", "W. Australia Standard Time", "AWST"),
        K("Australia/Adelaide", "Cen. Australia Standard Time", null),
        K("Australia/Sydney", "AUS Eastern Standard Time", "AET"),
        K("Pacific/Auckland", "New Zealand Standard Time", "NZT"),
    ];

    /// <summary>The 15 DST zones, then Pacific/Honolulu, America/Phoenix, Asia/Kolkata (SPEC 21.10 "Inference").</summary>
    public static IReadOnlyList<string> InferenceOrder { get; } =
    [
        "America/Los_Angeles", "America/Denver", "America/Chicago", "America/New_York", "America/Halifax",
        "America/St_Johns", "America/Anchorage", "Europe/London", "Europe/Berlin", "Europe/Helsinki",
        "Australia/Sydney", "Australia/Adelaide", "Pacific/Auckland", "America/Santiago", "Asia/Jerusalem",
        "Pacific/Honolulu", "America/Phoenix", "Asia/Kolkata",
    ];

    private static readonly Dictionary<string, KnownZone> ByIana =
        Known.ToDictionary(k => k.IanaId, StringComparer.OrdinalIgnoreCase);

    // Label -> first Known row with that label.
    private static readonly Dictionary<string, string> ByLabel = BuildLabelMap();

    private static Dictionary<string, string> BuildLabelMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in Known)
            if (k.Label is not null) map.TryAdd(k.Label, k.IanaId);
        return map;
    }

    private static readonly ConcurrentDictionary<string, TimeZoneInfo?> Cache = new(StringComparer.Ordinal);

    public static string FixedId(TimeSpan offset)
    {
        if (offset.Duration() > MaxOffset || offset.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentOutOfRangeException(nameof(offset), "A fixed zone offset must be whole minutes within +/-14:00.");
        var a = offset.Duration();
        return string.Create(CultureInfo.InvariantCulture,
            $"UTC{(offset < TimeSpan.Zero ? '-' : '+')}{a.Hours:00}:{a.Minutes:00}");
    }

    public static bool TryParseFixedId(string? zoneId, out TimeSpan offset)
    {
        offset = default;
        if (zoneId is null || zoneId.Length != 9 || !zoneId.StartsWith("UTC", StringComparison.Ordinal)) return false;
        var sign = zoneId[3];
        if ((sign != '+' && sign != '-') || zoneId[6] != ':') return false;
        foreach (var i in new[] { 4, 5, 7, 8 })
            if (zoneId[i] is < '0' or > '9') return false;
        var hh = (zoneId[4] - '0') * 10 + (zoneId[5] - '0');
        var mm = (zoneId[7] - '0') * 10 + (zoneId[8] - '0');
        if (hh > 14 || mm > 59) return false;
        var span = new TimeSpan(hh, mm, 0);
        if (span > MaxOffset) return false;
        offset = sign == '-' ? span.Negate() : span;
        return true;
    }

    public static TimeZoneInfo? Resolve(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)) return null;
        return Cache.GetOrAdd(zoneId, ResolveUncached);
    }

    private static TimeZoneInfo? ResolveUncached(string id)
    {
        var tz = Find(id);
        if (tz is not null) return tz;
        if (ByIana.TryGetValue(id, out var known) && (tz = Find(known.WindowsId)) is not null) return tz;
        if (TryParseFixedId(id, out var offset))
        {
            try { return TimeZoneInfo.CreateCustomTimeZone(id, offset, id, id); }
            catch (ArgumentException) { return null; }
        }
        return null;
    }

    private static TimeZoneInfo? Find(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { return null; }
        catch (InvalidTimeZoneException) { return null; }
        catch (ArgumentException) { return null; }
    }

    public static string? Label(string? zoneId) =>
        zoneId is not null && ByIana.TryGetValue(zoneId, out var k) ? k.Label : null;

    public static bool IsEuropean(string? zoneId) =>
        zoneId is not null
        && (zoneId.StartsWith("Europe/", StringComparison.Ordinal)
            || zoneId is "Atlantic/Faroe" or "Atlantic/Reykjavik");

    private static readonly Dictionary<string, string> Tlds = BuildTlds();

    private static Dictionary<string, string> BuildTlds()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string zone, string tlds)
        {
            foreach (var t in tlds.Split(' ', StringSplitOptions.RemoveEmptyEntries)) map.Add(t, zone);
        }
        Add("Europe/London", "uk gb je");
        Add("Europe/Dublin", "ie");
        Add("Europe/Lisbon", "pt");
        Add("Atlantic/Faroe", "fo");
        Add("Atlantic/Reykjavik", "is");
        Add("Europe/Berlin", "ad al at ba be ch cz de dk es eu fr gi hr hu it li lu mc mk mt nl no pl rs se si sk sm va");
        Add("Europe/Helsinki", "ax bg cy ee fi gr lt lv md ro ua");
        Add("Europe/Minsk", "by");
        Add("Europe/Istanbul", "tr");
        Add("Asia/Jerusalem", "il");
        Add("Asia/Dubai", "ae");
        Add("Asia/Riyadh", "sa");
        Add("Asia/Qatar", "qa");
        Add("Asia/Karachi", "pk");
        Add("Asia/Kolkata", "in");
        Add("Asia/Colombo", "lk");
        Add("Asia/Kathmandu", "np");
        Add("Asia/Dhaka", "bd");
        Add("Asia/Bangkok", "th");
        Add("Asia/Ho_Chi_Minh", "vn");
        Add("Asia/Kuala_Lumpur", "my");
        Add("Asia/Singapore", "sg");
        Add("Asia/Manila", "ph");
        Add("Asia/Shanghai", "cn");
        Add("Asia/Hong_Kong", "hk");
        Add("Asia/Taipei", "tw");
        Add("Asia/Tokyo", "jp");
        Add("Asia/Seoul", "kr");
        Add("Pacific/Auckland", "nz");
        Add("Africa/Johannesburg", "za");
        Add("Africa/Lagos", "ng");
        Add("Africa/Nairobi", "ke");
        Add("Africa/Cairo", "eg");
        Add("Africa/Casablanca", "ma");
        Add("Africa/Accra", "gh");
        Add("America/Argentina/Buenos_Aires", "ar");
        Add("America/Santiago", "cl");
        Add("America/Lima", "pe");
        Add("America/Caracas", "ve");
        Add("America/Montevideo", "uy");
        return map;
    }

    public static string? TldZone(string? domainOrAddress)
    {
        var d = OrgDomains.DomainOf(domainOrAddress);
        if (d is null)
        {
            if (string.IsNullOrWhiteSpace(domainOrAddress) || domainOrAddress.Contains('@')) return null;
            d = domainOrAddress.Trim().ToLowerInvariant();
            if (d.EndsWith('.')) d = d[..^1];
        }
        var dot = d.LastIndexOf('.');
        var last = dot < 0 ? d : d[(dot + 1)..];
        return Tlds.GetValueOrDefault(last);
    }

    [GeneratedRegex(@"^(?:UTC|GMT)([+-])(\d{1,2})(?::(\d{2}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex OffsetRegex();

    public static bool TryParseUserZone(string? text, [NotNullWhen(true)] out string? zoneId)
    {
        zoneId = null;
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return false;

        string? candidate = null;
        if (t.Equals("UTC", StringComparison.OrdinalIgnoreCase) || t.Equals("GMT", StringComparison.OrdinalIgnoreCase))
            candidate = FixedId(TimeSpan.Zero);
        else if (ByLabel.TryGetValue(t, out var byLabel))
            candidate = byLabel;
        else
        {
            var m = OffsetRegex().Match(t);
            if (m.Success)
            {
                var hh = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var mm = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
                if (hh > 14 || mm > 59) return false;
                var span = new TimeSpan(hh, mm, 0);
                if (span > MaxOffset) return false;
                candidate = FixedId(m.Groups[1].Value == "-" ? span.Negate() : span);
            }
            else if (ByIana.TryGetValue(t, out var known))
                candidate = known.IanaId;
            else if (Find(t) is not null)
            {
                string? iana = null;
                try
                {
                    if (TimeZoneInfo.TryConvertWindowsIdToIanaId(t, out var converted)) iana = converted;
                }
                catch (ArgumentException) { }
                candidate = iana ?? Find(t)!.Id;
            }
        }

        if (candidate is null || Resolve(candidate) is null) return false;
        zoneId = candidate;
        return true;
    }
}
