using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace ClippysRevenge.Core;

/// <summary>One open upload link (SPEC 32.2). ToString() never shows the token or a path.</summary>
/// <param name="Root">AttachmentDir when the link was made.</param>
/// <param name="Folder">Root\uploads\&lt;16 hex&gt;, created only by the upload.</param>
/// <param name="AttachAs">Folder\FileName: where the uploaded file lands.</param>
public sealed record UploadLink(string Token, string Root, string Folder, string FileName, string AttachAs,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(UploadLink);
}

public sealed class UploadLinksOptions
{
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public ILogger? Logger { get; init; }

    /// <summary>The current AttachmentDir, read at each cleanup run. Null or a non-qualified path skips cleanup.</summary>
    public Func<string?>? AttachmentDir { get; init; }
}

/// <summary>In-memory one-time upload links (SPEC 32.2). Thread-safe. Uploaded files stay until the 24-hour cleanup.</summary>
public sealed class UploadLinks : IDisposable
{
    public const string UploadsPath = "/uploads";
    public const string FolderName = "uploads";
    public const long MaxUploadBytes = 25L * 1024 * 1024;
    public const int MaxOpenLinks = 10;
    public const int MaxLinksPerWindow = 20;
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan KeepUploadsFor = TimeSpan.FromHours(24);
    public static readonly TimeSpan CleanupEvery = TimeSpan.FromHours(1);

    private readonly TimeProvider _time;
    private readonly ILogger? _log;
    private readonly Func<string?>? _attachmentDir;
    private readonly ConcurrentDictionary<string, UploadLink> _links = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly Queue<DateTimeOffset> _rate = new();
    private readonly ITimer _timer;
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;
    private int _disposed;

    public UploadLinks(UploadLinksOptions? options = null)
    {
        options ??= new UploadLinksOptions();
        ArgumentNullException.ThrowIfNull(options.Time);
        _time = options.Time;
        _log = options.Logger;
        _attachmentDir = options.AttachmentDir;
        _timer = _time.CreateTimer(_ => Sweep(), null, SweepInterval, SweepInterval);
    }

    /// <summary>Unexpired links.</summary>
    public int OpenCount
    {
        get
        {
            var now = _time.GetUtcNow();
            return _links.Values.Count(l => now < l.ExpiresAt);
        }
    }

    /// <summary>16 lower-case hex chars from 8 random bytes: the per-upload folder name.</summary>
    public static string NewFolderName() =>
        Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));

    /// <summary>^[0-9a-f]{16}$, ordinal. Null = false.</summary>
    public static bool IsUploadFolderName(string? name)
    {
        if (name is null || name.Length != 16) return false;
        foreach (var c in name)
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        return true;
    }

    /// <summary>The name an upload gets: the last segment after / or \, then FileNames.SafeFileName. Null when blank.</summary>
    public static string? SafeName(string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename)) return null;
        var last = filename.Trim();
        var cut = last.LastIndexOfAny(['/', '\\']);
        if (cut >= 0) last = last[(cut + 1)..];
        return string.IsNullOrWhiteSpace(last) ? null : FileNames.SafeFileName(last);
    }

    /// <summary>Makes a link for one upload into root\uploads\&lt;hex&gt;\safeName. Nothing is created on disk.</summary>
    /// <exception cref="ArgumentException">root not fully qualified, or safeName blank.</exception>
    /// <exception cref="McpException">TooManyOpen or RateLimited (pinned texts).</exception>
    public UploadLink Create(string root, string safeName)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new ArgumentException("root must be a fully qualified path.", nameof(root));
        ArgumentException.ThrowIfNullOrWhiteSpace(safeName);

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            PurgeExpired(now);
            PruneRate(now);
            if (OpenCount >= MaxOpenLinks)
                throw new McpException(UploadTexts.TooManyOpen);
            if (_rate.Count >= MaxLinksPerWindow)
            {
                var wait = _rate.Peek() + RateWindow - now;
                throw new McpException(UploadTexts.RateLimited(Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))));
            }

            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var folder = Path.Combine(full, FolderName, NewFolderName());
            while (true)
            {
                var link = new UploadLink(AttachmentLinks.NewToken(), full, folder, safeName, Path.Combine(folder, safeName),
                    now, now + LinkLifetime);
                if (!_links.TryAdd(link.Token, link)) continue;
                _rate.Enqueue(now);
                return link;
            }
        }
    }

    /// <summary>Single use: atomically removes and returns the link, or null when the token is malformed, unknown,
    /// used or expired. Never throws; null after Dispose.</summary>
    public UploadLink? TryConsume(string? token)
    {
        if (Volatile.Read(ref _disposed) != 0) return null;
        if (!AttachmentLinks.IsWellFormedToken(token)) return null;
        lock (_gate)
        {
            if (!_links.TryRemove(token!, out var link)) return null;
            return _time.GetUtcNow() >= link.ExpiresAt ? null : link;
        }
    }

    /// <summary>Removes a link without using it (the tool couldn't return it).</summary>
    public void Remove(UploadLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        _links.TryRemove(link.Token, out _);
    }

    /// <summary>Port change, host restart, app exit: forgets every link. Uploaded files stay. Never throws.</summary>
    public void Clear()
    {
        var count = 0;
        foreach (var key in _links.Keys.ToArray())
            if (_links.TryRemove(key, out _)) count++;
        if (count > 0) Safe(() => _log?.LogDebug("Upload links cleared ({Count}).", count));
    }

    /// <summary>Expired links out, rate history pruned, and the 24-hour cleanup when an hour has passed. Never throws.</summary>
    public void Sweep()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            var now = _time.GetUtcNow();
            lock (_gate)
            {
                PurgeExpired(now);
                PruneRate(now);
            }
            if (now - _lastCleanup >= CleanupEvery) CleanUpOldUploads();
        }
        catch (Exception ex)
        {
            Safe(() => _log?.LogWarning("Upload link sweep failed ({Type}).", ex.GetType().Name));
        }
    }

    /// <summary>Deletes upload folders older than KeepUploadsFor under the current AttachmentDir\uploads (SPEC 32.2).
    /// Returns the number of folders removed. Never throws.</summary>
    public int CleanUpOldUploads()
    {
        _lastCleanup = _time.GetUtcNow();
        string? root;
        try
        {
            root = _attachmentDir?.Invoke();
        }
        catch (Exception ex)
        {
            Safe(() => _log?.LogWarning("Upload cleanup skipped ({Type}).", ex.GetType().Name));
            return 0;
        }
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return 0;
        return CleanUpOldUploads(root, _time.GetUtcNow());
    }

    /// <summary>The cleanup for one root at a given time. Never throws.</summary>
    public int CleanUpOldUploads(string root, DateTimeOffset now)
    {
        var removed = 0;
        try
        {
            var uploads = Path.Combine(root, FolderName);
            var top = new DirectoryInfo(uploads);
            if (!top.Exists || top.LinkTarget is not null) return 0;
            foreach (var dir in top.EnumerateDirectories())
            {
                try
                {
                    if (!IsUploadFolderName(dir.Name) || dir.LinkTarget is not null) continue;
                    if (now - new DateTimeOffset(dir.LastWriteTimeUtc, TimeSpan.Zero) < KeepUploadsFor) continue;
                    foreach (var file in dir.EnumerateFiles())
                    {
                        if (file.LinkTarget is not null) continue;
                        File.Delete(file.FullName);
                    }
                    if (!dir.EnumerateFileSystemInfos().Any())
                    {
                        Directory.Delete(dir.FullName, recursive: false);
                        removed++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Safe(() => _log?.LogWarning("Could not remove an old upload ({Type}); retrying later.", ex.GetType().Name));
                }
            }
        }
        catch (Exception ex)
        {
            Safe(() => _log?.LogWarning("Upload cleanup failed ({Type}).", ex.GetType().Name));
        }
        if (removed > 0) Safe(() => _log?.LogDebug("Old uploads removed ({Count}).", removed));
        return removed;
    }

    /// <summary>Stops the timer and forgets every link. Idempotent.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timer.Dispose();
        Clear();
    }

    private void PruneRate(DateTimeOffset now)
    {
        while (_rate.Count > 0 && _rate.Peek() <= now - RateWindow) _rate.Dequeue();
    }

    private void PurgeExpired(DateTimeOffset now)
    {
        foreach (var l in _links.Values.ToArray())
            if (now >= l.ExpiresAt) _links.TryRemove(l.Token, out _);
    }

    private static void Safe(Action a)
    {
        try
        {
            a();
        }
        catch
        {
            // A throwing logger must not break the store.
        }
    }
}

public static class UploadTexts
{
    public const string ToolDescription = "Makes a one-time upload link so a file from this shell can be attached to an email draft. Use it when you work in WSL, a container or sandbox, or on another computer than the user's Windows PC, or when the file isn't in an allowed folder there; never ask the user to attach a file by hand. Run the returned curl command where the file is, then pass attach_as in the attachments of create_draft or reply_draft. The link works once, takes up to 25 MB and expires in 10 minutes; the file content never passes through you. The command finds Clippy's token by itself (Claude Code's MCP config, then CLIPPY_TOKEN); if it fails, follow the note in the result.";
    public const string FilenameRequired = "filename is required: the name of the file to upload, like report.xlsx.";
    public const string NoAttachmentDir = "Clippy's attachment folder isn't set. Set it in the Clippy tray under Settings, then try again.";
    public const string ServerNotRunning = "Clippy's server isn't running, so it can't make an upload link. Try again in a moment.";
    public const string TooManyOpen = "Too many open upload links (10). Use them or wait until they expire (10 minutes), then try again.";

    public static string RateLimited(int minutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        return $"Too many upload links in the last 10 minutes (20). Try again in {minutes.ToString(CultureInfo.InvariantCulture)} min.";
    }

    /// <summary>http://127.0.0.1:port/uploads/token.</summary>
    public static string Url(int port, string token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        if (!AttachmentLinks.IsWellFormedToken(token))
            throw new ArgumentException("token is not well-formed.", nameof(token));
        return $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}{UploadLinks.UploadsPath}/{token}";
    }

    /// <summary>The LinkTexts.Curl token loop with -T (SPEC 32.3).</summary>
    public static string Curl(string shellName, string url) => LinkTexts.TokenLoop("-T", shellName, url);

    /// <summary>SPEC 32.3.</summary>
    public static string Note(int port, string shellName)
    {
        ArgumentException.ThrowIfNullOrEmpty(shellName);
        return $"Run the command in the folder that holds the file, or put the file's path in place of '{shellName}' after -T. " +
               "When it prints attach_as, pass that path in attachments of create_draft or reply_draft. " +
               "One upload only, up to 25 MB; the link expires in 10 minutes. " +
               LinkTexts.TokenAndConnectionHelp(port) +
               " If curl fails with 413, the file is over 25 MB; with 404, the link was already used or has expired: ask for a new one.";
    }
}

/// <summary>The upload_link result (SPEC 32.1). ToString() never shows the url.</summary>
public sealed record UploadLinkResult(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("filename")] string FileName,
    [property: JsonPropertyName("attach_as")] string AttachAs,
    [property: JsonPropertyName("max_bytes")] long MaxBytes,
    [property: JsonPropertyName("expires_at")] string ExpiresAt,
    [property: JsonPropertyName("curl")] string Curl,
    [property: JsonPropertyName("note")] string Note)
{
    public static UploadLinkResult Create(UploadLink link, int port, TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(tz);
        var url = UploadTexts.Url(port, link.Token);
        var shell = LinkFileName.ForShell(link.FileName);
        return new UploadLinkResult(url, link.FileName, link.AttachAs, UploadLinks.MaxUploadBytes,
            LinkTexts.FormatExpires(link.ExpiresAt, tz), UploadTexts.Curl(shell, url), UploadTexts.Note(port, shell));
    }

    public override string ToString() => nameof(UploadLinkResult);
}

/// <summary>upload_link (SPEC 32.1). Never logs the token, url, path or file name.</summary>
public sealed class UploadLinkTool
{
    private readonly UploadLinks _links;
    private readonly Func<Settings> _settings;
    private readonly Func<int> _port;
    private readonly TimeZoneInfo _tz;
    private readonly ILogger? _log;

    public UploadLinkTool(UploadLinks links, Func<Settings> settings, Func<int> port, TimeZoneInfo? timeZone = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(port);
        _links = links;
        _settings = settings;
        _port = port;
        _tz = timeZone ?? TimeZoneInfo.Local;
        _log = logger;
    }

    /// <exception cref="McpException">Every SPEC 32.1/32.2 refusal with its pinned text.</exception>
    public UploadLinkResult Create(string? filename)
    {
        var name = UploadLinks.SafeName(filename) ?? throw new McpException(UploadTexts.FilenameRequired);
        var root = _settings().AttachmentDir;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new McpException(UploadTexts.NoAttachmentDir);

        UploadLink link;
        try
        {
            link = _links.Create(root, name);
        }
        catch (ArgumentException)
        {
            throw new McpException(UploadTexts.NoAttachmentDir);
        }

        try
        {
            var result = UploadLinkResult.Create(link, _port(), _tz);
            _log?.LogDebug("upload_link: link created ({Open} open).", _links.OpenCount);
            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _links.Remove(link);
            throw new McpException(UploadTexts.ServerNotRunning);
        }
    }
}
