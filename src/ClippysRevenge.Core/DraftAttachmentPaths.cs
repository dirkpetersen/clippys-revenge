using ModelContextProtocol;

namespace ClippysRevenge.Core;

/// <summary>The attachment check shared by create_draft and reply_draft (SPEC 11.5, 32.5): every path through
/// PathPolicy against the effective allowed folders, relative paths under AttachmentDir, before anything is created.</summary>
public static class DraftAttachmentPaths
{
    /// <summary>Checked full paths, in order. Empty when entries is null.</summary>
    /// <exception cref="McpException">The first refused, empty, missing or unreadable entry; ends "Nothing was created."</exception>
    public static IReadOnlyList<string> Check(IReadOnlyList<string?>? entries, Settings settings, ActivityHub hub,
        string toolName, string? eventMailbox)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hub);
        var paths = new List<string>();
        if (entries is null) return paths;

        var roots = settings.EffectiveAllowedFolders();
        var relativeTo = !string.IsNullOrWhiteSpace(settings.AttachmentDir) && Path.IsPathFullyQualified(settings.AttachmentDir)
            ? settings.AttachmentDir
            : null;
        for (var n = 0; n < entries.Count; n++)
        {
            var i = n + 1;
            var entry = entries[n];
            if (string.IsNullOrWhiteSpace(entry))
            {
                var folders = roots.Count == 0 ? "(none)" : string.Join("; ", roots);
                throw new McpException($"Attachment {i} is empty. Pass the full path of an existing file in the allowed folders: {folders}.");
            }
            try
            {
                paths.Add(PathPolicy.Check(entry, roots, PathMode.Read, relativeTo));
            }
            catch (PathNotAllowedException ex)
            {
                hub.Event(ActivityKind.Blocked,
                    $"{toolName}: attachment {i} refused ({PathPolicy.Describe(ex.Reason)})", mailbox: eventMailbox);
                throw new McpException(ex.Message + " Nothing was created.");
            }
            catch (FileNotFoundException ex)
            {
                throw new McpException($"Attachment {i}: {ex.Message} Nothing was created.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new McpException($"Attachment {i} could not be checked: {ex.Message} Nothing was created.");
            }
        }
        return paths;
    }
}
