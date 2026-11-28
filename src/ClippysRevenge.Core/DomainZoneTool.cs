using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace ClippysRevenge.Core;

/// <summary>User-visible texts of find_free_times (M21 parts) and set_domain_time_zone (SPEC 11.8, 21.13).</summary>
public static class ZoneTexts
{
    public const string TooManyZones = "time_zones takes at most 3 time zones.";

    public const string OwnDomain =
        "That's your own organization's domain. Clippy adds time zones only for people outside your organization.";

    public const string OwnUnknown =
        "Clippy doesn't know your own email address yet, so it can't tell whether that domain is outside your organization. Try again once Outlook is ready.";

    public const string IndexClosed =
        "Clippy's index isn't open, so it can't remember time zones right now. Try again in a minute.";

    public const string SetToolDescription =
        "Remembers the time zone of everyone at an email domain outside your organization, so find_free_times and AI drafts show meeting times in it. Use it only when the user says Clippy has someone's time zone wrong or missing. time_zone is an IANA name such as America/New_York, a short name such as PT, ET, CET, UK, IST or JST, or an offset such as UTC+5:30; an empty time_zone forgets the remembered zone.";

    public const string SetDomainParam = "The email domain, e.g. contoso.com, or an address at it, e.g. bob@contoso.com.";

    public const string SetZoneParam =
        "IANA name (America/New_York), short name (PT, ET, CET, UK, IST, JST) or offset (UTC+5:30). Empty = forget the remembered zone.";

    public const string FindFreeTimesDescription =
        """Finds meeting times when everyone is free, from Outlook free/busy. Paste recipients as "Last, First <email>; ..." (separate with ";"). Returns "suggestions": whole free blocks, numbered, with start/end (local time, ISO with offset), ranked so that times right before or after the calendar owner's meetings or at the start or end of the working day come first, then times next to tentative meetings, then the rest, each group in date order ("adjacent" says which), plus a ready-to-show "text". Also returns "offers": up to max_suggestions options of exactly duration_minutes, in the same ranking, spread over at least two days when a recipient is outside the organization, and "offer_text" with one option per line. Each offer also shows the time in the time zones of recipients outside the organization, which Clippy looks up itself (see recipient_zones); pass time_zones to add a zone the email mentions, and offer_cet=true for someone in Europe whose zone is unknown. When proposing times in an email, paste offer_text as is, without reordering or retyping the times. People whose free/busy can't be read (e.g. outside the organization) are listed in unknown_attendees and ignored. Nothing is booked. To book a suggestion or offer, pass its start and end to create_meeting_draft.""";

    public const string TimeZonesParam =
        """Extra time zones to show, up to 3, separated by ",": IANA names such as America/New_York, short names such as PT, ET, CET, UK, IST or JST, or offsets such as UTC+5:30.""";

    public const string OfferCetParam =
        "Set to true when the person you are writing to is in Europe and recipient_zones shows no European zone for them: each offer also shows the time in CET, and options between 08:00 and 18:00 in every shown zone come first, with the others in a second list.";

    private static string Cut(string? input) =>
        input is null ? "" : input.Length > 100 ? input[..100] : input;

    public static string UnknownZone(string input) =>
        $"Unknown time zone \"{Cut(input)}\". Use an IANA name such as America/New_York or Asia/Tokyo, a short name such as PT, ET, CET, UK, IST or JST, or an offset such as UTC+5:30.";

    public static string NotADomain(string input) =>
        $"\"{Cut(input)}\" isn't a domain. Pass a domain such as contoso.com or an address such as bob@contoso.com.";

    public static string ConsumerDomain(string domain) =>
        $"{domain} is a mail provider used all over the world, so Clippy can't give it one time zone. Pass time_zones to find_free_times for this meeting instead.";
}

public sealed record DomainZoneResult(
    [property: JsonPropertyName("domain")] string Domain,
    [property: JsonPropertyName("time_zone")] string? TimeZone,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("source")] string Source);

/// <summary>set_domain_time_zone (SPEC 21.13).</summary>
public sealed class DomainZoneTool(ZoneDirectory zones, IFreeBusySource identity, TimeProvider? time = null)
{
    public async Task<DomainZoneResult> SetAsync(string? domain, string? timeZone, CancellationToken ct)
    {
        var d = OrgDomains.NormalizeDomain(domain);
        if (d is null) throw new McpException(ZoneTexts.NotADomain(domain ?? ""));

        string? zoneId = null;
        if (!string.IsNullOrWhiteSpace(timeZone) && !ZoneTable.TryParseUserZone(timeZone, out zoneId))
            throw new McpException(ZoneTexts.UnknownZone(timeZone));

        if (OrgDomains.IsConsumerDomain(d)) throw new McpException(ZoneTexts.ConsumerDomain(d));

        var own = (await identity.GetCurrentUserAsync(WorkPriority.Interactive, ct).ConfigureAwait(false)).Email;
        if (string.IsNullOrWhiteSpace(own)) throw new McpException(ZoneTexts.OwnUnknown);
        if (OrgDomains.IsInternal("x@" + d, own, null)) throw new McpException(ZoneTexts.OwnDomain);

        if (!zones.SetUserZone(d, zoneId)) throw new McpException(ZoneTexts.IndexClosed);

        var z = zones.Lookup(d);
        var now = (time ?? TimeProvider.System).GetUtcNow();
        return new DomainZoneResult(d, z.ZoneId, ZoneDirectory.LabelAt(z.ZoneId, now), ZoneDirectory.SourceName(z.Source));
    }
}
