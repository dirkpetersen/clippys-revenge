using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Xunit;

namespace ClippysRevenge.Core.Tests;

public sealed class DomainZoneToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-dzt-" + Guid.NewGuid().ToString("N"));
    private EmailIndex? _ix;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class Identity : IFreeBusySource
    {
        public int Calls { get; private set; }
        public string Email { get; set; } = "me@contoso.com";

        public Task<Recipient> GetCurrentUserAsync(WorkPriority priority, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new Recipient("Me", Email));
        }

        public Task<string?> GetFreeBusyAsync(string email, DateTime from, DateTime to, int intervalMinutes,
            WorkPriority priority, CancellationToken ct) => throw new NotSupportedException();
    }

    private EmailIndex Ix => _ix ??= new EmailIndex(Path.Combine(_dir, "index.db"));

    private (DomainZoneTool Tool, Identity Id, ZoneDirectory Zones) Make(bool open = true)
    {
        var zones = new ZoneDirectory(() => open ? Ix : null, null);
        var id = new Identity();
        return (new DomainZoneTool(zones, id), id, zones);
    }

    private static Task<DomainZoneResult> Set(DomainZoneTool t, string? d, string? z) =>
        t.SetAsync(d, z, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Set_forget_and_tld_fallback()
    {
        var (t, _, _) = Make();
        Assert.Equal(new DomainZoneResult("acme.com", "America/New_York", "ET", "user"), await Set(t, "bob@Acme.com", "ET"));
        Assert.Equal(new DomainZoneResult("acme.com", null, null, "none"), await Set(t, "acme.com", ""));
        Assert.Equal(new DomainZoneResult("acme.de", "Europe/Berlin", "CET", "tld"), await Set(t, "acme.de", ""));
    }

    [Fact]
    public async Task User_row_is_stored()
    {
        var (t, _, zones) = Make();
        await Set(t, "acme.com", "ET");
        var a = zones.Lookup("acme.com");
        Assert.Equal(ZoneSource.User, a.Source);
        Assert.Equal("America/New_York", a.ZoneId);
        Assert.Equal(EmailIndex.ZoneSourceUser, Ix.GetDomainZone("acme.com")!.Source);
    }

    [Fact]
    public async Task Refusals()
    {
        var (t, id, _) = Make();
        var e1 = await Assert.ThrowsAsync<McpException>(() => Set(t, "acme", "ET"));
        Assert.Equal(ZoneTexts.NotADomain("acme"), e1.Message);
        var e2 = await Assert.ThrowsAsync<McpException>(() => Set(t, "acme.com", "Mars"));
        Assert.Equal(ZoneTexts.UnknownZone("Mars"), e2.Message);
        var e3 = await Assert.ThrowsAsync<McpException>(() => Set(t, "gmail.com", "ET"));
        Assert.Equal(ZoneTexts.ConsumerDomain("gmail.com"), e3.Message);
        Assert.StartsWith("gmail.com is a mail provider", e3.Message);
        Assert.Equal(0, id.Calls);

        foreach (var d in new[] { "eu.contoso.com", "contoso.com" })
        {
            var e = await Assert.ThrowsAsync<McpException>(() => Set(t, d, "CET"));
            Assert.Equal(ZoneTexts.OwnDomain, e.Message);
        }
        var ok = await Set(t, "contoso.org", "CET");
        Assert.Equal("contoso.org", ok.Domain);
    }

    [Fact]
    public async Task Unknown_own_address_refuses()
    {
        var (t, id, _) = Make();
        id.Email = "";
        var e = await Assert.ThrowsAsync<McpException>(() => Set(t, "acme.com", "ET"));
        Assert.Equal(ZoneTexts.OwnUnknown, e.Message);
    }

    [Fact]
    public async Task NotADomain_cut_to_100()
    {
        var (t, _, _) = Make();
        var e = await Assert.ThrowsAsync<McpException>(() => Set(t, new string('x', 150), "ET"));
        Assert.Equal(ZoneTexts.NotADomain(new string('x', 100)), e.Message);
        var e2 = await Assert.ThrowsAsync<McpException>(() => Set(t, null, "ET"));
        Assert.Equal("\"\" isn't a domain. Pass a domain such as contoso.com or an address such as bob@contoso.com.", e2.Message);
    }

    [Fact]
    public async Task Index_closed()
    {
        var (t, _, _) = Make(open: false);
        var e = await Assert.ThrowsAsync<McpException>(() => Set(t, "acme.com", "ET"));
        Assert.Equal(ZoneTexts.IndexClosed, e.Message);
    }

    [Fact]
    public async Task Check_order_and_identity_calls()
    {
        var (t, id, _) = Make();
        await Assert.ThrowsAsync<McpException>(() => Set(t, "acme", "Mars"));
        Assert.Equal(0, id.Calls);
        await Assert.ThrowsAsync<McpException>(() => Set(t, "acme.com", "Mars"));
        Assert.Equal(0, id.Calls);
        await Set(t, "acme.com", "ET");
        Assert.Equal(1, id.Calls);
    }

    [Fact]
    public async Task Offset_zone()
    {
        var (t, _, _) = Make();
        var r = await Set(t, "acme.com", "UTC+5:30");
        Assert.Equal(new DomainZoneResult("acme.com", "UTC+05:30", "UTC+5:30", "user"), r);
    }

    [Fact]
    public void Texts_are_exact()
    {
        Assert.Equal("time_zones takes at most 3 time zones.", ZoneTexts.TooManyZones);
        Assert.Equal("That's your own organization's domain. Clippy adds time zones only for people outside your organization.", ZoneTexts.OwnDomain);
        Assert.Equal("Clippy's index isn't open, so it can't remember time zones right now. Try again in a minute.", ZoneTexts.IndexClosed);
        Assert.Equal("Unknown time zone \"x\". Use an IANA name such as America/New_York or Asia/Tokyo, a short name such as PT, ET, CET, UK, IST or JST, or an offset such as UTC+5:30.", ZoneTexts.UnknownZone("x"));
        Assert.Equal("\"x\" isn't a domain. Pass a domain such as contoso.com or an address such as bob@contoso.com.", ZoneTexts.NotADomain("x"));
        Assert.Equal("acme.com is a mail provider used all over the world, so Clippy can't give it one time zone. Pass time_zones to find_free_times for this meeting instead.", ZoneTexts.ConsumerDomain("acme.com"));
        Assert.Equal("The email domain, e.g. contoso.com, or an address at it, e.g. bob@contoso.com.", ZoneTexts.SetDomainParam);
        Assert.Equal("IANA name (America/New_York), short name (PT, ET, CET, UK, IST, JST) or offset (UTC+5:30). Empty = forget the remembered zone.", ZoneTexts.SetZoneParam);
        Assert.Equal("Extra time zones to show, up to 3, separated by \",\": IANA names such as America/New_York, short names such as PT, ET, CET, UK, IST or JST, or offsets such as UTC+5:30.", ZoneTexts.TimeZonesParam);
        Assert.StartsWith("Set to true when the person you are writing to is in Europe and recipient_zones shows no European zone for them:", ZoneTexts.OfferCetParam);
        Assert.EndsWith("with the others in a second list.", ZoneTexts.OfferCetParam);
        Assert.StartsWith("Remembers the time zone of everyone at an email domain outside your organization,", ZoneTexts.SetToolDescription);
        Assert.EndsWith("an empty time_zone forgets the remembered zone.", ZoneTexts.SetToolDescription);
        Assert.StartsWith("Finds meeting times when everyone is free, from Outlook free/busy.", ZoneTexts.FindFreeTimesDescription);
        Assert.EndsWith("pass its start and end to create_meeting_draft.", ZoneTexts.FindFreeTimesDescription);
        Assert.Contains("spread over at least two days when a recipient is outside the organization", ZoneTexts.FindFreeTimesDescription);
    }
}
