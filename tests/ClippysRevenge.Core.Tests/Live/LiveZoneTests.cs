using System.Text.RegularExpressions;
using ClippysRevenge.App;
using ClippysRevenge.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClippysRevenge.Core.Tests.Live;

/// <summary>
/// SPEC 21.14 "Live": Date-header offsets of own Inbox items and find_free_times with an external recipient.
/// Read-only: nothing is sent, created, moved or deleted. Nothing prints header text, addresses or subjects.
/// </summary>
[Collection(LiveOutlookCollection.Name)]
[Trait("live", "outlook")]
[Trait("os", "windows")]
public sealed partial class LiveZoneTests(LiveOutlook fx)
{
    // SPEC 21.5 with the M21 parenthesis: every shown zone, joined with ", ".
    [GeneratedRegex(
        @"^[1-9][0-9]?\. (?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) [0-9]{1,2}/[0-9]{1,2}  [0-2][0-9]:[0-5][0-9]–[0-2][0-9]:[0-5][0-9]"
        + @"(?: [^\s()]+)?"
        + @"(?:  \((?:(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) )?[0-2][0-9]:[0-5][0-9]–[0-2][0-9]:[0-5][0-9] [^\s(),]+"
        + @"(?:, (?:(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) )?[0-2][0-9]:[0-5][0-9]–[0-2][0-9]:[0-5][0-9] [^\s(),]+)*\))?\z",
        RegexOptions.CultureInvariant, 1000)]
    private static partial Regex OfferLineRx();

    [Fact(Timeout = 180_000)]
    public async Task Date_offsets_of_own_inbox_items_are_offset_or_null()
    {
        var ct = TestContext.Current.CancellationToken;
        await fx.RequireReadyAsync(ct);
        var inbox = await fx.RunAsync("resolving Inbox", app => fx.Mail.ResolveFolder(app, "", "Inbox"));
        var now = DateTimeOffset.UtcNow;
        var page = await fx.RunAsync("reading Inbox rows", app => fx.Mail.EnumerateRange(app, inbox, now.AddDays(-30), now, 3));
        if (page.Rows.Count == 0) Assert.Skip(SkipTexts.NoData("Inbox mail in the last 30 days"));

        var items = page.Rows.Take(3).Select(r => new ZoneSampleItem(r.EntryId)).ToList();
        var source = new OutlookDateOffsetSource(fx.Worker, fx.Mail, fx.Stores, NullLogger.Instance);
        IReadOnlyList<int?> offsets;
        try
        {
            offsets = await source.ReadDateOffsetsAsync(items, WorkPriority.Interactive, ct);
        }
        catch (OutlookNotRespondingException)
        {
            Assert.Skip(SkipTexts.NotResponding("reading Date headers", 30));
            return;
        }

        Assert.Equal(items.Count, offsets.Count);
        foreach (var o in offsets)
            if (o is { } minutes) Assert.InRange(minutes, -14 * 60, 14 * 60);
        fx.Result("zone-date-offsets", $"{offsets.Count(o => o is not null)} of {offsets.Count} items gave an offset");
    }

    [Fact(Timeout = 180_000)]
    public async Task Find_free_times_shows_the_zone_of_an_external_recipient()
    {
        var ct = TestContext.Current.CancellationToken;
        await fx.RequireReadyAsync(ct);
        var me = await fx.MeAsync();
        await fx.EnsureSyncedAsync();

        var external = fx.Indexes.Search(new SearchFilter { Limit = 200 }, "")
            .Select(h => h.Email.SenderEmail)
            .FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)
                && !OrgDomains.IsInternal(a, me.Email, null)
                && OrgDomains.NormalizeDomain(OrgDomains.DomainOf(a)) is { } d && !OrgDomains.IsConsumerDomain(d));
        if (external is null) Assert.Skip(SkipTexts.NoData("indexed mail from an external, non-consumer domain"));

        var source = new OutlookDateOffsetSource(fx.Worker, fx.Mail, fx.Stores, NullLogger.Instance);
        var zones = new ZoneDirectory(() => fx.Indexes.For(MailboxIndexes.OwnMailbox), source);
        var finder = new FreeTimeFinder(new OutlookFreeBusySource(fx.Worker), TimeProvider.System, TimeZoneInfo.Local, zones: zones);
        FreeTimesResult r;
        try
        {
            r = await finder.FindAsync(new FreeTimeRequest(external, DurationMinutes: 30, DaysAhead: 10, MaxSuggestions: 5),
                fx.Settings, ct);
        }
        catch (OutlookNotRespondingException)
        {
            Assert.Skip(SkipTexts.NotResponding("find_free_times", 30));
            return;
        }

        if (r.Offers.Count == 0)
        {
            Assert.Equal("", r.OfferText);
            fx.Result("zone-find-free-times", "no offers");
            Assert.Skip("No free 30-minute time in the next 10 days; the offer lines can't be checked.");
        }

        var rz = Assert.Single(r.RecipientZones);
        Assert.Equal(external, rz.Email, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(rz.Source, new[] { "none", "tld", "headers", "user" });
        if (rz.Source != "none")
        {
            Assert.False(string.IsNullOrEmpty(rz.Zone), "A recipient zone has a source but no zone id.");
            Assert.NotNull(ZoneTable.Resolve(rz.Zone));
        }

        if (r.Offers.Count == 0)
        {
            Assert.Equal("", r.OfferText);
            fx.Result("zone-find-free-times", $"source={rz.Source}, no offers");
            Assert.Skip("No free 30-minute time in the next 10 days; the offer lines can't be checked.");
        }

        var lines = r.OfferText.Split('\n');
        var offerLines = lines.Where(l => l.Length > 0 && char.IsDigit(l[0])).ToList();
        Assert.Equal(r.Offers.Count, offerLines.Count);
        foreach (var line in offerLines)
            Assert.True(OfferLineRx().IsMatch(line), "An offer line does not have the SPEC 21.5 format.");
        fx.Result("zone-find-free-times", $"source={rz.Source}, {r.Offers.Count} offers");
    }
}
