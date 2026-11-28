using System.Runtime.InteropServices;
using ClippysRevenge.Core;
using Microsoft.Extensions.Logging;
using Outlook = Microsoft.Office.Interop.Outlook;

namespace ClippysRevenge.App;

/// <summary>
/// Reads only the Date header's UTC offset of mail items (SPEC 21.10). One GetProperty of the transport headers per item;
/// the header string is parsed on the worker thread and dropped. Never stored, logged or returned.
/// </summary>
internal sealed class OutlookDateOffsetSource(OutlookWorker worker, OutlookMail mail, OutlookStores stores, ILogger? log = null)
    : IDateOffsetSource
{
    public const int MaxHeaderChars = 65_536;

    private static void Release(object? o)
    {
        if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
    }

    public async Task<IReadOnlyList<int?>> ReadDateOffsetsAsync(IReadOnlyList<ZoneSampleItem> items, WorkPriority priority,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0) return [];
        await stores.EnsureResolvedAsync(priority, ct).ConfigureAwait(false);
        return await worker.RunAsync(app => Read(app, items), priority, ct).ConfigureAwait(false);
    }

    private IReadOnlyList<int?> Read(Outlook.Application app, IReadOnlyList<ZoneSampleItem> items)
    {
        var result = new List<int?>(items.Count);
        var failed = 0;
        foreach (var item in items)
        {
            ResolvedMailItem<Outlook.MailItem> r;
            try
            {
                r = mail.Resolve(app, item.EntryId);
            }
            catch (Exception ex) when (ex is ItemNotFoundException || !ComErrors.IsOutlookGone(ex))
            {
                if (ex is not ItemNotFoundException) failed++;
                result.Add(null);
                continue;
            }

            Outlook.PropertyAccessor? pa = null;
            try
            {
                pa = r.Item.PropertyAccessor;
                var accessor = pa;
                var h = ComSafe.Try(() => accessor.GetProperty(MailTable.TransportHeadersProp)) as string;
                if (h is { Length: > MaxHeaderChars }) h = h[..MaxHeaderChars];
                result.Add(ZoneInference.DateOffsetMinutes(h));
            }
            catch (Exception ex) when (!ComErrors.IsOutlookGone(ex))
            {
                result.Add(null);
                failed++;
            }
            finally
            {
                Release(pa);
                Release(r.Item);
            }
        }
        log?.LogDebug("Meeting times: Date headers read for {Count} items ({Failed} failed)", items.Count, failed);
        return result;
    }
}
