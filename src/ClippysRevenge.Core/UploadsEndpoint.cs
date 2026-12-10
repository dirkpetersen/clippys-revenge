using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core;

/// <summary>PUT /uploads/{token} (SPEC 32.4). Mapped by McpHttpHost after UseBearerAuth, so only authorized requests
/// reach it. Logs and events never hold the token, the path or the file name.</summary>
public static class UploadsEndpoint
{
    public const string Route = UploadLinks.UploadsPath + "/{token}";
    public const string UploadEvent = "attachment upload";
    public const string UploadFailedEvent = "attachment upload failed";
    public const string AllowedMethod = "PUT";
    public const int CopyBufferSize = 81_920;

    /// <summary>endpoints.Map(Route, ...): all methods; the handler answers 405 itself. Called once, from McpHttpHost.Build.</summary>
    public static IEndpointConventionBuilder Map(IEndpointRouteBuilder endpoints, UploadLinks? uploads,
        ActivityHub hub, TimeProvider time, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(time);
        return endpoints.Map(Route, ctx => HandleAsync(ctx, uploads, hub, time, logger));
    }

    private sealed class TooLargeException : Exception;

    /// <summary>Non-ASCII names and ' + stay as typed, so attach_as can be copied from curl's output (SPEC 32.4).</summary>
    private static readonly JsonSerializerOptions JsonOutput =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Never throws (every failure becomes a status code or an aborted connection).</summary>
    internal static async Task HandleAsync(HttpContext context, UploadLinks? uploads, ActivityHub hub,
        TimeProvider time, ILogger? logger)
    {
        var response = context.Response;
        if (!HttpMethods.IsPut(context.Request.Method))
        {
            Empty(response, StatusCodes.Status405MethodNotAllowed);
            response.Headers["Allow"] = AllowedMethod;
            return;
        }

        var link = uploads?.TryConsume(context.Request.RouteValues["token"] as string);
        if (link is null)
        {
            Empty(response, StatusCodes.Status404NotFound);
            return;
        }

        var start = time.GetTimestamp();
        if (context.Request.ContentLength > UploadLinks.MaxUploadBytes)
        {
            Refused(context, hub, time, start, logger, StatusCodes.Status413PayloadTooLarge);
            return;
        }

        var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
        {
            try
            {
                sizeFeature.MaxRequestBodySize = UploadLinks.MaxUploadBytes;
            }
            catch (InvalidOperationException)
            {
                // Already reading; the counter below still enforces the cap.
            }
        }

        string folder;
        try
        {
            folder = PathPolicy.Check(link.Folder, [link.Root], PathMode.Write);
        }
        catch (Exception ex) when (ex is PathNotAllowedException or IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            Refused(context, hub, time, start, logger, StatusCodes.Status500InternalServerError);
            return;
        }
        var target = Path.Combine(folder, link.FileName);

        IDisposable? scope = null;
        var created = false;
        long size = 0;
        try
        {
            scope = BeginScope(hub);
            await using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             CopyBufferSize, FileOptions.Asynchronous))
            {
                created = true;
                var buffer = new byte[CopyBufferSize];
                int read;
                while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false)) > 0)
                {
                    size += read;
                    if (size > UploadLinks.MaxUploadBytes) throw new TooLargeException();
                    await file.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
                }
            }

            if (size == 0)
            {
                RemovePartial(target, folder);
                Refused(context, hub, time, start, logger, StatusCodes.Status400BadRequest);
                return;
            }

            var body = JsonSerializer.Serialize(new UploadedFile(target, link.FileName, size), JsonOutput) + "\n";
            response.StatusCode = StatusCodes.Status201Created;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers.CacheControl = "no-store";
            await response.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
            await response.CompleteAsync().ConfigureAwait(false);
            var bytes = size;
            Safe(() => hub.Event(ActivityKind.Tool, UploadEvent, time.GetElapsedTime(start)));
            Safe(() => logger?.LogDebug("Attachment upload completed ({Bytes} bytes).", bytes));
        }
        catch (Exception ex)
        {
            if (created) RemovePartial(target, folder);
            else RemoveEmptyFolder(folder);
            var tooLarge = ex is TooLargeException
                           || (ex is BadHttpRequestException bad && bad.StatusCode == StatusCodes.Status413PayloadTooLarge);
            if (tooLarge)
            {
                Refused(context, hub, time, start, logger, StatusCodes.Status413PayloadTooLarge);
                return;
            }
            Safe(() => hub.Event(ActivityKind.Tool, UploadFailedEvent, time.GetElapsedTime(start)));
            Safe(() => logger?.LogDebug("Attachment upload failed ({Type}).", ex.GetType().Name));
            // BadHttpRequestException (malformed or timed-out body) derives from IOException but is the client's fault.
            Fail(context, ex is IOException and not BadHttpRequestException && !context.RequestAborted.IsCancellationRequested
                ? StatusCodes.Status500InternalServerError
                : StatusCodes.Status400BadRequest);
        }
        finally
        {
            Safe(() => scope?.Dispose());
        }
    }

    private sealed record UploadedFile(
        [property: System.Text.Json.Serialization.JsonPropertyName("attach_as")] string AttachAs,
        [property: System.Text.Json.Serialization.JsonPropertyName("filename")] string FileName,
        [property: System.Text.Json.Serialization.JsonPropertyName("size")] long Size);

    private static void Refused(HttpContext context, ActivityHub hub, TimeProvider time, long start, ILogger? logger, int status)
    {
        Safe(() => hub.Event(ActivityKind.Tool, UploadFailedEvent, time.GetElapsedTime(start)));
        Safe(() => logger?.LogDebug("Attachment upload refused ({Status}).", status));
        Fail(context, status);
    }

    private static void Empty(HttpResponse response, int status)
    {
        response.StatusCode = status;
        response.ContentLength = 0;
    }

    private static void Fail(HttpContext context, int status)
    {
        try
        {
            if (context.RequestAborted.IsCancellationRequested)
            {
                context.Abort();
                return;
            }
            if (!context.Response.HasStarted)
            {
                context.Response.Clear();
                Empty(context.Response, status);
                return;
            }
            context.Abort();
        }
        catch
        {
            // The connection is already gone.
        }
    }

    private static void RemovePartial(string target, string folder)
    {
        try
        {
            File.Delete(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The 24-hour cleanup removes it later.
        }
        RemoveEmptyFolder(folder);
    }

    private static void RemoveEmptyFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the 24-hour cleanup.
        }
    }

    private static IDisposable? BeginScope(ActivityHub hub)
    {
        try
        {
            return hub.Begin(ActivityState.Serving, UploadEvent);
        }
        catch
        {
            return null;
        }
    }

    private static void Safe(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // A throwing hub or logger must not break the upload or skip the cleanup.
        }
    }
}
