using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core;

public sealed record ZoneSampleItem(string EntryId);

public interface IDateOffsetSource
{
    /// <summary>One entry per item, same order: the Date header's UTC offset in minutes, or null (no headers,
    /// no Date, unknown/unparsable offset, item gone or unreadable).</summary>
    /// <exception cref="OutlookUnavailableException">Outlook is gone or not responding.</exception>
    /// <exception cref="OperationCanceledException">ct was cancelled.</exception>
    Task<IReadOnlyList<int?>> ReadDateOffsetsAsync(IReadOnlyList<ZoneSampleItem> items, WorkPriority priority,
        CancellationToken ct);
}

public enum ZoneSource { None, Tld, Headers, User }

/// <param name="Email">As passed in, trimmed.</param>
/// <param name="Domain">Normalized domain, or "" when the address has none.</param>
/// <param name="ZoneId">Null when Source is None. Always resolvable (ZoneTable.Resolve != null) when set.</param>
public sealed record AttendeeZone(string Email, string Domain, string? ZoneId, ZoneSource Source);

/// <summary>SPEC 21.10: the zone of an external attendee's domain. User, then Date headers, then country table.</summary>
public sealed class ZoneDirectory
{
    public const int TargetUsable = 8;
    public const int MaxChecked = 24;
    public const int SampleBatch = 6;
    public const int MaxReadsPerCall = 12;

    private readonly Func<EmailIndex?> _ownIndex;
    private readonly IDateOffsetSource? _source;
    private readonly TimeProvider _time;
    private readonly ILogger? _log;

    /// <param name="ownIndex">The own mailbox's index, or null when it isn't open. Exceptions from it count as null.</param>
    /// <param name="source">Null = never sample (stored rows and the country table only).</param>
    /// <exception cref="ArgumentNullException">ownIndex is null.</exception>
    public ZoneDirectory(Func<EmailIndex?> ownIndex, IDateOffsetSource? source, TimeProvider? time = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(ownIndex);
        _ownIndex = ownIndex;
        _source = source;
        _time = time ?? TimeProvider.System;
        _log = logger;
    }

    /// <summary>"none" | "tld" | "headers" | "user".</summary>
    public static string SourceName(ZoneSource source) => source switch
    {
        ZoneSource.Tld => "tld",
        ZoneSource.Headers => "headers",
        ZoneSource.User => "user",
        _ => "none",
    };

    /// <summary>An OfferZone for a zone id, or null when it doesn't resolve.</summary>
    public static OfferZone? ToOfferZone(string? zoneId)
    {
        var zone = ZoneTable.Resolve(zoneId);
        return zone is null ? null : new OfferZone(zoneId!, zone, ZoneTable.Label(zoneId), ZoneTable.IsEuropean(zoneId));
    }

    /// <summary>The label shown for a zone at an instant. Null when the id doesn't resolve.</summary>
    public static string? LabelAt(string? zoneId, DateTimeOffset instant)
    {
        var zone = ZoneTable.Resolve(zoneId);
        if (zone is null) return null;
        return ZoneTable.Label(zoneId) ?? TimeZoneLabels.OffsetLabel(zone.GetUtcOffset(instant));
    }

    /// <summary>SPEC 21.10. One AttendeeZone per input entry, same order. Each distinct domain is resolved once.</summary>
    public async Task<IReadOnlyList<AttendeeZone>> ResolveAsync(IReadOnlyList<string> externalEmails,
        WorkPriority priority, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(externalEmails);
        var state = new CallState();
        var resolved = new Dictionary<string, (string? ZoneId, ZoneSource Source)>(StringComparer.Ordinal);
        var result = new List<AttendeeZone>(externalEmails.Count);
        foreach (var e in externalEmails)
        {
            ct.ThrowIfCancellationRequested();
            var email = e?.Trim() ?? "";
            var d = OrgDomains.NormalizeDomain(OrgDomains.DomainOf(email));
            if (d is null)
            {
                result.Add(new AttendeeZone(email, "", null, ZoneSource.None));
                continue;
            }
            if (!resolved.TryGetValue(d, out var r))
            {
                r = await ResolveDomainAsync(d, priority, state, ct).ConfigureAwait(false);
                resolved[d] = r;
            }
            result.Add(new AttendeeZone(email, d, r.ZoneId, r.Source));
        }
        if (state.Reads > 0)
            _log?.LogDebug("Meeting times: read {Count} Date headers for time zones ({Usable} usable).",
                state.Reads, state.UsableRead);
        return result;
    }

    /// <summary>The zone in effect for a normalized domain without sampling and without writing.</summary>
    public AttendeeZone Lookup(string domain)
    {
        var d = domain ?? "";
        var idx = SafeIndex();
        DomainZoneRow? row = null;
        if (idx is not null)
        {
            try { row = idx.GetDomainZone(d); }
            catch (Exception) { row = null; }
        }
        if (row is { Source: EmailIndex.ZoneSourceUser } && ZoneTable.Resolve(row.ZoneId) is not null)
            return new AttendeeZone("", d, row.ZoneId, ZoneSource.User);
        if (idx is not null && !OrgDomains.IsConsumerDomain(d))
        {
            try
            {
                var inferred = ZoneInference.Infer(idx.ZoneObservations(d), ZoneTable.TldZone(d));
                if (inferred is not null && ZoneTable.Resolve(inferred.ZoneId) is not null)
                    return new AttendeeZone("", d, inferred.ZoneId, ZoneSource.Headers);
            }
            catch (Exception) { }
        }
        return FromTld(d);
    }

    /// <summary>zoneId null/blank deletes the domain's 'user' row; otherwise writes it. False when no index.</summary>
    public bool SetUserZone(string domain, string? zoneId)
    {
        var idx = SafeIndex();
        if (idx is null) return false;
        if (string.IsNullOrWhiteSpace(zoneId)) idx.DeleteDomainZone(domain, EmailIndex.ZoneSourceUser);
        else idx.SetDomainZone(domain, zoneId.Trim(), EmailIndex.ZoneSourceUser, 0, _time.GetUtcNow());
        return true;
    }

    private sealed class CallState
    {
        public int Budget = MaxReadsPerCall;
        public int Reads;
        public int UsableRead;
    }

    private EmailIndex? SafeIndex()
    {
        try { return _ownIndex(); }
        catch (Exception) { return null; }
    }

    private static (string? ZoneId, ZoneSource Source) FromTldResult(string d)
    {
        var a = FromTld(d);
        return (a.ZoneId, a.Source);
    }

    private static AttendeeZone FromTld(string d)
    {
        var t = ZoneTable.TldZone(d);
        return ZoneTable.Resolve(t) is not null
            ? new AttendeeZone("", d, t, ZoneSource.Tld)
            : new AttendeeZone("", d, null, ZoneSource.None);
    }

    private async Task<(string? ZoneId, ZoneSource Source)> ResolveDomainAsync(string d, WorkPriority priority,
        CallState state, CancellationToken ct)
    {
        var idx = SafeIndex();
        DomainZoneRow? row = null;
        if (idx is not null)
        {
            try { row = idx.GetDomainZone(d); }
            catch (Exception) { row = null; }
        }
        if (row is { Source: EmailIndex.ZoneSourceUser } && ZoneTable.Resolve(row.ZoneId) is not null)
            return (row.ZoneId, ZoneSource.User);

        if (idx is not null && !OrgDomains.IsConsumerDomain(d))
        {
            if (_source is not null && state.Budget > 0)
                await SampleAsync(idx, d, priority, state, ct).ConfigureAwait(false);
            try
            {
                var inferred = ZoneInference.Infer(idx.ZoneObservations(d), ZoneTable.TldZone(d));
                if (row is not { Source: EmailIndex.ZoneSourceUser })
                {
                    if (inferred is not null)
                        idx.SetDomainZone(d, inferred.ZoneId, EmailIndex.ZoneSourceHeaders, inferred.Samples,
                            _time.GetUtcNow());
                    else
                        idx.DeleteDomainZone(d, EmailIndex.ZoneSourceHeaders);
                }
                if (inferred is not null && ZoneTable.Resolve(inferred.ZoneId) is not null)
                    return (inferred.ZoneId, ZoneSource.Headers);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log?.LogDebug("Meeting times: reading time zones from the index failed ({Type}).", ex.GetType().Name);
            }
        }
        return FromTldResult(d);
    }

    private async Task SampleAsync(EmailIndex idx, string d, WorkPriority priority, CallState state,
        CancellationToken ct)
    {
        try
        {
            var counts = idx.ZoneObservationCountsFor(d);
            if (counts.Usable >= TargetUsable || counts.Checked >= MaxChecked) return;
            var k = Math.Min(SampleBatch, Math.Min(state.Budget, MaxChecked - counts.Checked));
            var picks = ZoneSampling.Pick(idx.ZoneSampleCandidates(d), k);
            if (picks.Count == 0) return;
            var offsets = await _source!.ReadDateOffsetsAsync(
                picks.Select(p => new ZoneSampleItem(p.EntryId)).ToList(), priority, ct).ConfigureAwait(false);
            state.Budget -= picks.Count;
            state.Reads += picks.Count;
            if (offsets.Count != picks.Count)
                throw new InvalidOperationException("The offset source returned a different number of entries.");
            idx.RecordZoneObservations(picks.Zip(offsets, (p, o) => new ZoneObservationWrite(p.EntryId, d, o)).ToList());
            state.UsableRead += offsets.Count(o => o is { } m && m != 0);
        }
        catch (OutlookUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log?.LogDebug("Meeting times: reading Date headers for time zones failed ({Type}).", ex.GetType().Name);
        }
    }
}
