namespace ClippysRevenge.Core;

/// <summary>What the MCP client is told about Clippy up front (SPEC 31): the initialize result's
/// instructions and the texts that point a client that can't read Windows paths to attachment_link.</summary>
public static class ServerGuide
{
    /// <summary>MCP initialize "instructions" (SPEC 31.1).</summary>
    public const string Instructions =
        "Clippy's Revenge runs on the user's Windows PC and works with their classic Outlook: search and read mail, " +
        "save attachments, draft replies, check calendars. It never sends anything.\n" +
        "Attachments: get_attachment and save_attachments save files on that Windows PC and return Windows paths (C:\\...). " +
        "If you work in WSL, a container or sandbox, or on another computer, or you can't read those Windows paths, " +
        "use attachment_link instead, right away and without asking the user: it returns a curl command that downloads " +
        "the attachment into your current folder. " +
        "Search results and get_message never contain attachment content; to read a PDF, Word, Excel or other attached " +
        "file, download it with attachment_link (or get_attachment when you can read Windows paths) and read the file.\n" +
        "If the curl command fails, follow the note in the attachment_link result: it says how to fix the token or the " +
        "connection, and a failed download doesn't use up the link.\n" +
        "To attach a file that isn't on the user's Windows PC (or not in an allowed folder there), call upload_link, " +
        "run its curl command where the file is, then pass attach_as in attachments of create_draft or reply_draft. " +
        "Don't ask the user to attach it by hand. An upload link is used up once an upload starts (a 401 doesn't count); " +
        "after a 413, 400 or 404, follow the note in the upload_link result.";

    /// <summary>The note on get_attachment and save_attachments results (SPEC 31.3).</summary>
    public const string WindowsPathNote =
        "Saved on the user's Windows PC. If you can't open this path (WSL, container or sandbox, another computer), " +
        "call attachment_link with the same id and filename instead.";
}
