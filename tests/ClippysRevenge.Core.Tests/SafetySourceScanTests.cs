using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace ClippysRevenge.Core.Tests;

/// <summary>
/// Source scan of the hard rules (SPEC section 1, CLAUDE.md): no Send, no Outlook launch via COM,
/// loopback only, no Graph, replies only via ReplySubject. Comments are always stripped; string
/// literals are blanked for code checks and kept for literal checks.
/// </summary>
public class SafetySourceScanTests
{
    private sealed record Src(string Rel, string Code, string WithStrings, string[] Literals);

    private static readonly Lazy<(string Root, List<Src> Files)> Scan = new(Load);

    private static (string, List<Src>) Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !(Directory.Exists(Path.Combine(dir.FullName, "src")) && File.Exists(Path.Combine(dir.FullName, "SPEC.md"))))
        {
            dir = dir.Parent;
        }
        Assert.True(dir is not null, "Repo root (with src/ and SPEC.md) not found above " + AppContext.BaseDirectory);
        var src = Path.Combine(dir!.FullName, "src");
        var files = new List<Src>();
        foreach (var f in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(dir.FullName, f).Replace('\\', '/');
            if (rel.Contains("/obj/") || rel.Contains("/bin/"))
            {
                continue;
            }
            var text = File.ReadAllText(f);
            var lits = new List<string>();
            var code = Strip(text, blankStrings: true, lits: null);
            var withStr = Strip(text, blankStrings: false, lits);
            files.Add(new Src(rel, code, withStr, [.. lits]));
        }
        Assert.NotEmpty(files);
        return (dir.FullName, files);
    }

    /// <summary>
    /// Removes comments (newlines kept so line numbers hold). String and char literals are blanked to
    /// empty quotes when blankStrings is true; otherwise kept, and their text appended to lits as "line|text".
    /// </summary>
    internal static string Strip(string s, bool blankStrings, List<string>? lits)
    {
        var o = new StringBuilder(s.Length);
        var line = 1;
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var n = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '/' && n == '/')
            {
                while (i < s.Length && s[i] != '\n') i++;
            }
            else if (c == '/' && n == '*')
            {
                i += 2;
                while (i < s.Length && !(s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/'))
                {
                    if (s[i] == '\n') { o.Append('\n'); line++; }
                    i++;
                }
                i += 2;
            }
            else if (c == '"' || ((c == '@' || c == '$') && IsStringStart(s, i)))
            {
                var start = i;
                var verbatim = false;
                while (s[i] != '"') { if (s[i] == '@') verbatim = true; i++; }
                var quotes = 0;
                while (i < s.Length && s[i] == '"') { quotes++; i++; }
                var startLine = line;
                var body = new StringBuilder();
                if (quotes >= 3)
                {
                    var close = new string('"', quotes);
                    var end = s.IndexOf(close, i, StringComparison.Ordinal);
                    if (end < 0) end = s.Length;
                    body.Append(s, i, end - i);
                    i = Math.Min(s.Length, end + quotes);
                }
                else if (quotes == 1)
                {
                    while (i < s.Length)
                    {
                        if (verbatim && s[i] == '"' && i + 1 < s.Length && s[i + 1] == '"') { body.Append('"'); i += 2; continue; }
                        if (!verbatim && s[i] == '\\' && i + 1 < s.Length) { body.Append(s[i + 1]); i += 2; continue; }
                        if (s[i] == '"') { i++; break; }
                        if (s[i] == '\n' && !verbatim) break;
                        body.Append(s[i]);
                        i++;
                    }
                }
                // quotes == 2: empty string.
                var nl = s.AsSpan(start, i - start).Count('\n');
                if (blankStrings)
                {
                    o.Append("\"\"");
                    o.Append('\n', nl);
                }
                else
                {
                    o.Append(s, start, i - start);
                    lits?.Add($"{startLine}|{body}");
                }
                line += nl;
            }
            else if (c == '\'')
            {
                // char literal: 'x', '\x' or '\u0000'
                var j = i + 1;
                if (j < s.Length && s[j] == '\\') j++;
                j++;
                while (j < s.Length && s[j] != '\'' && s[j] != '\n') j++;
                var endExcl = Math.Min(j + 1, s.Length);
                o.Append(blankStrings ? "''" : s.Substring(i, endExcl - i));
                i = endExcl;
            }
            else
            {
                if (c == '\n') line++;
                o.Append(c);
                i++;
            }
        }
        return o.ToString();
    }

    private static bool IsStringStart(string s, int i)
    {
        while (i < s.Length && (s[i] == '@' || s[i] == '$')) i++;
        return i < s.Length && s[i] == '"';
    }

    private static int LineOf(string text, int index) => 1 + text.AsSpan(0, index).Count('\n');

    private static List<string> Find(Func<Src, string> pick, string pattern, Func<Src, bool>? skip = null, RegexOptions opts = RegexOptions.None)
    {
        var re = new Regex(pattern, opts);
        var hits = new List<string>();
        foreach (var f in Scan.Value.Files)
        {
            if (skip?.Invoke(f) == true) continue;
            var t = pick(f);
            foreach (Match m in re.Matches(t))
            {
                hits.Add($"{f.Rel}:{LineOf(t, m.Index)}: {m.Value.Trim()}");
            }
        }
        return hits;
    }

    private static void AssertNone(List<string> hits, string rule) =>
        Assert.True(hits.Count == 0, rule + Environment.NewLine + string.Join(Environment.NewLine, hits));

    private const string TrayFile = "src/ClippysRevenge.App/Tray/TrayApp.cs";
    private const string Launcher = "src/ClippysRevenge.App/OutlookLauncher.cs";
    private const string ClaudeCliFile = "src/ClippysRevenge.Core/ClaudeCli.cs";

    // ---- Send ----

    private const string SendRegex = @"\.\s*Send\s*\(";

    [Fact]
    public void NoSend_Anywhere() =>
        AssertNone(Find(f => f.Code, SendRegex),
            "Clippy never sends anything: no .Send( in src/ (CLAUDE.md hard rule, SPEC §1.4, §22).");

    [Fact]
    public void NoSendByLateBinding()
    {
        var lits = Scan.Value.Files.SelectMany(f => f.Literals.Select(l => (f.Rel, Text: l[(l.IndexOf('|') + 1)..])))
            .Where(x => string.Equals(x.Text.Trim(), "Send", StringComparison.OrdinalIgnoreCase))
            .Select(x => $"{x.Rel}: \"{x.Text}\"").ToList();
        AssertNone(lits, "No string literal may equal \"Send\" (late-bound send).");
        AssertNone(Find(f => f.Code, @"\bInvokeMember\b"), "InvokeMember is forbidden (late-bound send).");
    }

    [Fact]
    public void SendMatchers_CatchPlantedViolations()
    {
        Assert.Matches(SendRegex, "item.Send();");
        Assert.Matches(SendRegex, "item . Send ()");
        Assert.Matches(SendRegex, "((Outlook.AppointmentItem)o).Send();");
        Assert.DoesNotMatch(SendRegex, "client.SendAsync(req)");
        Assert.DoesNotMatch(SendRegex, "x.Sender(");
        Assert.DoesNotMatch(SendRegex, "Send(x)");
        Assert.DoesNotMatch(SendRegex, Strip("// item.Send()\nvar s = \"item.Send()\";", blankStrings: true, lits: null));

        var lits = new List<string>();
        Strip("var v = \"Send\";", blankStrings: false, lits);
        Assert.Contains(lits, l => l[(l.IndexOf('|') + 1)..] == "Send");
        Assert.Matches(@"\bInvokeMember\b", "t.InvokeMember(\"x\")");
    }

    [Fact]
    public void RemovedInviteTypes_Absent()
    {
        AssertNone(Find(f => f.Code,
            @"\b(InviteGate|InviteDecision|InviteAction|InviteChoice|InviteConfirmForm|InviteConfirmQueue|InviteConfirmPresenter|IInviteConfirmer|AwaitingConfirmation|InviteConfirmTimeoutSeconds)\b"),
            "The send/confirm types were removed in M15.1.");
        var files = Scan.Value.Files.Select(f => Path.GetFileName(f.Rel)).ToList();
        foreach (var gone in new[] { "InviteGate.cs", "InviteConfirm.cs", "InviteConfirmForm.cs", "InviteConfirmPresenter.cs" })
            Assert.DoesNotContain(gone, files);
        AssertNone(Find(f => f.WithStrings, @"""[^""\n]*send_meeting_invite[^""\n]*"""), "send_meeting_invite no longer exists.");
    }

    [Fact]
    public void CreateMeetingDraftTool_ReplyToId()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/McpTools.cs");
        Assert.Contains("string? reply_to_id = null", f.Code);
        Assert.Contains("reply_to_id, cancellationToken)", f.Code);
    }

    [Fact]
    public void MeetingNote_uses_the_reply_path()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.Core/MeetingNote.cs");
        Assert.Contains("IReplyDraftWriter", f.Code);
        Assert.Contains("DraftMarker.Tool", f.Code);
        Assert.DoesNotMatch(@"\bOutlook\.|\bMarshal\b|Subject\s*=", f.Code);
    }

    [Fact]
    public void CreateMeetingDraftTool_Annotations()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/McpTools.cs");
        Assert.Contains("Name = \"create_meeting_draft\", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false", f.WithStrings);
        Assert.Contains("[Description(InviteTexts.ToolDescription)]", f.WithStrings);
        Assert.DoesNotMatch(@"\bbool\s+teams\b", f.Code);
    }

    [Fact]
    public void CreateMeeting_SavesOnly()
    {
        var f = Scan.Value.Files.Single(x => x.Rel.EndsWith("OutlookCalendar.Invites.cs", StringComparison.Ordinal));
        Assert.Single(Regex.Matches(f.Code, @"\.\s*Save\s*\(\s*\)"));
        var idx = f.Code.IndexOf("CreateMeeting(", StringComparison.Ordinal);
        Assert.True(idx >= 0);
        Assert.DoesNotMatch(@"\bdecision\b", f.Code[idx..]);
    }
    // ---- Outlook launch ----

    [Fact]
    public void NoComLaunchCalls_Anywhere()
    {
        AssertNone(Find(f => f.Code,
            @"new\s+(Outlook\.)?Application\s*\(|\bActivator\s*\.\s*CreateInstance|CoCreateInstance|GetTypeFromProgID|GetTypeFromCLSID|\bCreateObject\s*\(|new\s+Outlook\.ApplicationClass"),
            "COM launch / instantiation calls are forbidden (Outlook is attached via GetActiveObject only).");
    }

    [Fact]
    public void ProcessStart_OnlyInOutlookLauncher_AndLauncherUsesNoCom()
    {
        AssertNone(Find(f => f.Code, @"\bProcess\s*\.\s*Start\b|\bShellExecute\w*\s*\(", f => f.Rel == Launcher || f.Rel == TrayFile || f.Rel == ClaudeCliFile || f.Rel == RestarterFile || f.Rel == NotepadFile || f.Rel == SetupLauncherFile),
            "Only OutlookLauncher.cs, FactsNotepad.cs (notepad.exe), TrayApp.cs (ShellOpen: folders, the skill file, the manual link), ClaudeCli.cs, ClaudeSetupLauncher.cs (visible sign-in console / installer window) and UpdateRestarter.cs (the update handover) may start a process.");

        // ClaudeSetupLauncher (SPEC 28.9): a visible console, no shell, no output read, no sign-in text of its own.
        var sl = Scan.Value.Files.SingleOrDefault(f => f.Rel == SetupLauncherFile);
        Assert.NotNull(sl);
        Assert.Single(Regex.Matches(sl!.Code, @"\bProcess\s*\.\s*Start\b"));
        Assert.Matches(@"UseShellExecute\s*=\s*false", sl.Code);
        Assert.DoesNotMatch(@"UseShellExecute\s*=\s*true", sl.Code);
        Assert.Matches(@"CreateNoWindow\s*=\s*false", sl.Code);
        Assert.DoesNotMatch(@"\.Arguments\b|\bVerb\s*=|\bRedirect\w+\s*=|\bWaitForExit\b|\bStandard(Output|Error|Input)\b", sl.Code);
        Assert.Matches(@"Environment\s*\.\s*Remove\s*\(\s*EnvironmentApiKey\s*\.\s*VariableName\s*\)", sl.Code);
        Assert.Matches(@"Environment\s*\.\s*SystemDirectory", sl.Code);
        Assert.Matches(@"AiSetupTexts\s*\.\s*InstallCommand", sl.Code);
        var bannedLiterals = new[] { "auth", "--bare", "login", "status" };
        var slLits = sl.Literals.Select(l => l[(l.IndexOf('|') + 1)..]).ToList();
        AssertNone(slLits.Where(t => bannedLiterals.Contains(t, StringComparer.OrdinalIgnoreCase) || t.Contains("claude.ai", StringComparison.OrdinalIgnoreCase)).ToList(),
            "ClaudeSetupLauncher passes no claude subcommand and holds no claude.ai literal.");
        Assert.True(IsAiFile(SetupLauncherFile));
        Assert.Contains(Scan.Value.Files.Where(f => IsAiFile(f.Rel)), f => f.Rel == SetupLauncherFile);
        // TrayApp.ShellOpen hands one path or URL to the shell (not Outlook); it is the only other Process.Start.
        var tray = Scan.Value.Files.Single(f => f.Rel == TrayFile);
        Assert.Single(Regex.Matches(tray.Code, @"\bProcess\s*\.\s*Start\b"));
        Assert.Matches(@"void\s+ShellOpen\s*\(string target\)\s*\{\s*Process\.Start\(new ProcessStartInfo\(target\)\s*\{\s*UseShellExecute\s*=\s*true\s*\}\)", tray.Code);
        Assert.DoesNotMatch(@"\bArgumentList\b|\.Arguments\b|\bVerb\s*=", tray.Code);

        // FactsNotepad starts notepad.exe only: no shell, the path as one ArgumentList element, no Outlook.
        var n = Scan.Value.Files.SingleOrDefault(f => f.Rel == NotepadFile);
        Assert.NotNull(n);
        Assert.Single(Regex.Matches(n!.Code, @"\bProcess\s*\.\s*Start\b"));
        Assert.Matches(@"new\s+ProcessStartInfo\s*\(\s*""notepad\.exe""\s*\)\s*\{\s*UseShellExecute\s*=\s*false\s*\}", n.WithStrings);
        Assert.Single(Regex.Matches(n.Code, @"\bArgumentList\s*\.\s*Add\s*\("));
        Assert.DoesNotMatch(@"\.Arguments\b|\bVerb\s*=|UseShellExecute\s*=\s*true|Outlook\b|Marshal\b|Activator", n.Code);

        var l = Scan.Value.Files.SingleOrDefault(f => f.Rel == Launcher);
        Assert.NotNull(l);
        Assert.Matches(@"Process\s*\.\s*Start\s*\(", l!.Code);
        Assert.DoesNotMatch(@"Marshal\b|Outlook\.|GetActiveObject|Activator|ProgID", l.Code);

        // UpdateRestarter starts the installed exe only: no arguments, no shell, no verb, no Outlook.
        var r = Scan.Value.Files.SingleOrDefault(f => f.Rel == RestarterFile);
        Assert.NotNull(r);
        Assert.Single(Regex.Matches(r!.Code, @"\bProcess\s*\.\s*Start\b"));
        Assert.Matches(@"UseShellExecute\s*=\s*false", r.Code);
        Assert.DoesNotMatch(@"\bArgumentList\b|\.Arguments\b|\bVerb\s*=|UseShellExecute\s*=\s*true", r.Code);
        Assert.DoesNotMatch(@"\bOutlook\b|GetActiveObject|Marshal\b|ProgID|Activator", r.Code);
        Assert.Matches(@"new\s+ProcessStartInfo\s*\(\s*paths\s*\.\s*ExePath\s*\)", r.Code);
        Assert.Matches(@"Path\s*\.\s*GetFullPath\s*\(\s*paths\s*\.\s*ExePath\s*\)", r.Code);
    }

    private const string SetupLauncherFile = "src/ClippysRevenge.App/Tray/ClaudeSetupLauncher.cs";
    private const string NotepadFile ="src/ClippysRevenge.App/Tray/FactsNotepad.cs";
    private const string RestarterFile = "src/ClippysRevenge.App/UpdateRestarter.cs";
    private const string UpdateInstallFile = "src/ClippysRevenge.Core/UpdateInstall.cs";
    private const string KillRegex = @"\.\s*Kill\s*\(";
    private const string UpdateHostRegex = @"api\.github\.com|githubusercontent\.com|/releases/download/";
    private const string HttpClientRegex = @"new\s+HttpClient\s*\(";

    [Fact]
    public void Kill_OnlyInKnownProcessOwners()
    {
        // ClaudeCli kills its own headless claude process; UpdateInstall kills the new Clippy process through
        // IUpdateProcess; UpdateRestarter wraps that process. Nothing else may kill a process.
        AssertNone(Find(f => f.Code, KillRegex, f => f.Rel == ClaudeCliFile || f.Rel == UpdateInstallFile || f.Rel == RestarterFile),
            "Process.Kill is allowed only in ClaudeCli.cs, UpdateInstall.cs and UpdateRestarter.cs.");
        foreach (var rel in new[] { ClaudeCliFile, UpdateInstallFile, RestarterFile })
        {
            var f = Scan.Value.Files.Single(x => x.Rel == rel);
            Assert.Single(Regex.Matches(f.Code, KillRegex));
        }
        Assert.DoesNotMatch(@"entireProcessTree", Scan.Value.Files.Single(x => x.Rel == RestarterFile).Code);
    }

    [Fact]
    public void UpdateHosts_OnlyInUpdateRelease()
    {
        const string release = "src/ClippysRevenge.Core/UpdateRelease.cs";
        AssertNone(Find(f => f.WithStrings, UpdateHostRegex, f => f.Rel == release, RegexOptions.IgnoreCase),
            "GitHub release hosts may appear only in UpdateRelease.cs.");
        var f = Scan.Value.Files.Single(x => x.Rel == release);
        Assert.Matches(new Regex(UpdateHostRegex, RegexOptions.IgnoreCase), f.WithStrings);
    }

    [Fact]
    public void NewHttpClient_OnlyInKnownFiles()
    {
        string[] allowed =
        [
            "src/ClippysRevenge.Core/ConnectionTester.cs",
            "src/ClippysRevenge.Core/AnthropicApiModel.cs",
            "src/ClippysRevenge.Core/UpdateClient.cs",
        ];
        AssertNone(Find(f => f.Code, HttpClientRegex, f => allowed.Contains(f.Rel)),
            "new HttpClient is allowed only in ConnectionTester.cs, AnthropicApiModel.cs and UpdateClient.cs.");
    }

    [Fact]
    public void UpdateFiles_NeverTouchOutlookOrMail()
    {
        var files = Scan.Value.Files.Where(f => Path.GetFileName(f.Rel).StartsWith("Update", StringComparison.Ordinal)).ToList();
        var names = files.Select(f => Path.GetFileName(f.Rel)).ToHashSet();
        Assert.Contains("UpdateClient.cs", names);
        Assert.Contains("UpdateInstall.cs", names);
        Assert.Contains("UpdateRestarter.cs", names);
        var re = new Regex(@"\bOutlook\.|\bMarshal\b|GetActiveObject|\bMailItem\b|CreateReplyDraft|\.\s*Send\s*\(|\.\s*Display\s*\(");
        var hits = files.SelectMany(f => re.Matches(f.Code).Select(m => $"{f.Rel}:{LineOf(f.Code, m.Index)}: {m.Value}")).ToList();
        AssertNone(hits, "Update files must not touch Outlook or mail.");
    }

    [Fact]
    public void UpdateMatchers_CatchPlantedViolations()
    {
        Assert.Matches(KillRegex, "p.Kill();");
        Assert.Matches(new Regex(UpdateHostRegex, RegexOptions.IgnoreCase), "\"https://api.github.com/x\"");
        Assert.Matches(HttpClientRegex, "new HttpClient(h)");
    }

    [Fact]
    public void No_unowned_icon_handles() =>
        AssertNone(Find(f => f.Code, @"\bGetHicon\s*\(|\bFromHandle\s*\("),
            "Badged icons come from an in-memory .ico: no GetHicon / Icon.FromHandle (SPEC 22.6).");

    [Fact]
    public void Badge_renderer_has_no_pinvoke()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Tray/TrayBadgeRenderer.cs");
        Assert.DoesNotMatch(@"\bDllImport\b|\bLibraryImport\b", f.Code);
    }

    private static readonly Regex KeyBoxRhs = new(@"\G\s*(""""\s*;|ApiKeyField\s*\.\s*(Placeholder\s*;|TextFor\s*\())");

    [Fact]
    public void AiUi_NeverSignsInAndNeverShowsTheKey()
    {
        const string TrayDir = "src/ClippysRevenge.App/Tray/";
        var ui = Scan.Value.Files.Where(f => f.Rel.StartsWith(TrayDir, StringComparison.Ordinal)
            || f.Rel == "src/ClippysRevenge.Core/AiDraftsUi.cs"
            || f.Rel == "src/ClippysRevenge.Core/AiSetup.cs").ToList();
        Assert.NotEmpty(ui);
        Assert.Contains(ui, f => f.Rel.EndsWith("AiDraftsUi.cs", StringComparison.Ordinal));
        Assert.Contains(ui, f => f.Rel == "src/ClippysRevenge.Core/AiSetup.cs");

        const string InstallerLiteral = "irm https://claude.ai/install.ps1 | iex";
        var bad = new List<string>();
        var installerHits = 0;
        foreach (var f in ui)
            foreach (var lit in f.Literals)
            {
                var text = lit[(lit.IndexOf('|') + 1)..];
                if (!Regex.IsMatch(text, @"(?i)claude\.ai|\blogin\b|/login|setup-token|oauth")) continue;
                if (f.Rel == "src/ClippysRevenge.Core/AiSetup.cs" && text == InstallerLiteral) { installerHits++; continue; }
                bad.Add($"{f.Rel}: \"{text}\"");
            }
        Assert.Equal(1, installerHits);
        AssertNone(bad, "AI UI strings must never mention a sign-in (claude.ai, login, setup-token, oauth).");

        var trayFiles = ui.Where(f => f.Rel.StartsWith(TrayDir, StringComparison.Ordinal)).ToList();
        // ClaudeSetupLauncher names EnvironmentApiKey.VariableName only, to strip the variable from the child's environment.
        AssertNone(trayFiles.Where(f => f.Rel != SetupLauncherFile && Regex.IsMatch(f.Code, @"\bLoadApiKey\b|\bCachedApiKey\b|\bEnvironmentApiKey\b")).Select(f => f.Rel).ToList(),
            "Tray code never reads the API key: only Program calls LoadApiKey and EnvironmentApiKey.");
        AssertNone(trayFiles.Where(f => f.Rel == SetupLauncherFile && Regex.IsMatch(f.Code, @"\bLoadApiKey\b|\bCachedApiKey\b|\bEnvironmentApiKey\s*\.\s*(?!VariableName\b)")).Select(f => f.Rel).ToList(),
            "The setup launcher may use only EnvironmentApiKey.VariableName.");
        var setupForm = trayFiles.Where(f => f.Rel == TrayDir + "AiSetupForm.cs").ToList();
        Assert.Single(setupForm);
        var setupBox = new Regex(@"\G\s*(""""\s*;|ApiKeyField\s*\.\s*(Placeholder\s*;|TextFor\s*\()|view\s*\.\s*KeyBoxText\s*;)");
        var setupAssignments = 0;
        foreach (Match m in Regex.Matches(setupForm[0].Code, @"_keyBox\s*\.\s*Text\s*=(?!=)"))
        {
            setupAssignments++;
            Assert.Matches(setupBox, setupForm[0].Code[(m.Index + m.Length)..]);
        }
        Assert.True(setupAssignments >= 1);
        AssertNone(setupForm.Where(f => Regex.IsMatch(f.Code, @"Text\s*=[^;]*_keyBox|Log\w*\([^;]*_keyBox")).Select(f => f.Rel).ToList(),
            "The setup key box is read only to decide and to save; never logged or shown.");

        var form = trayFiles.Where(f => f.Rel.StartsWith(TrayDir + "SettingsForm", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(form);
        foreach (var f in form)
            foreach (Match m in Regex.Matches(f.Code, @"_apiKeyBox\s*\.\s*Text\s*=(?!=)"))
                Assert.Matches(KeyBoxRhs, f.Code[(m.Index + m.Length)..]);
        Assert.DoesNotMatch(KeyBoxRhs, " key;");
        Assert.Matches(KeyBoxRhs, " \"\";");
        Assert.Matches(KeyBoxRhs, " ApiKeyField.Placeholder;");
        Assert.Matches(KeyBoxRhs, " ApiKeyField.TextFor(saved);");
        Assert.Contains(form, f => Regex.IsMatch(f.Code, @"_apiKeyBox\s*\.\s*Text\s*=(?!=)"));

        AssertNone(trayFiles.Where(f => Regex.IsMatch(f.Code, @"_status\.Text\s*=[^;]*_apiKeyBox|Log\w*\([^;]*_apiKeyBox"))
            .Select(f => f.Rel).ToList(), "The API key box is never logged or shown in the status line.");
    }

    [Fact]
    public void ClaudeCli_StartsProcessesSafely()
    {
        var cli = Scan.Value.Files.Single(f => f.Rel == ClaudeCliFile);
        Assert.Matches(@"UseShellExecute\s*=\s*false", cli.Code);
        AssertNone(Find(f => f.Code, @"UseShellExecute\s*=\s*true", f => f.Rel == TrayFile || f.Rel == Launcher),
            "UseShellExecute = true is only allowed in TrayApp.cs and OutlookLauncher.cs.");

        var bad = new List<string>();
        var schemaFiles = new List<string>();
        foreach (var f in Scan.Value.Files)
        {
            foreach (var lit in f.Literals)
            {
                var text = lit[(lit.IndexOf('|') + 1)..];
                if (text is "--bare" or "login") bad.Add($"{f.Rel}: \"{text}\"");
                if (text == "--json-schema") schemaFiles.Add(f.Rel);
            }
        }
        AssertNone(bad, "No literal may equal --bare or login (Clippy never uses --bare and never signs in).");
        Assert.NotEmpty(schemaFiles);
        Assert.All(schemaFiles, r => Assert.Equal(ClaudeCliFile, r));
    }

    // ---- Mail items ----

    // ---- Draft invite window (M15.4, SPEC 22.3) ----

    private const string OpenInviteApp = "src/ClippysRevenge.App/OutlookCalendar.OpenInvite.cs";
    private const string DisplayRegex = @"\.\s*Display\s*\(";

    [Fact]
    public void Display_OnlyInOpenDraftInvite()
    {
        var hits = Find(f => f.Code, DisplayRegex);
        Assert.True(hits.Count == 1 && hits[0].StartsWith(OpenInviteApp + ":", StringComparison.Ordinal),
            ".Display( is allowed once, in OpenDraftInvite (SPEC 22.3); drafts are saved, never shown. Found:"
            + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void OpenDraftInvite_WritesNothing()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == OpenInviteApp);
        Assert.DoesNotMatch(@"\.\s*(Save|Send|Close|Move|MoveTo|Delete|PermanentDelete|Copy)\s*\(", f.Code);
        Assert.DoesNotMatch(@"\b\w+\s*\.\s*\w+\s*=(?![=>])", f.Code);
        Assert.Contains("Display(false)", f.Code);
    }

    [Fact]
    public void OpenInviteFile_NeverCreatesOutlook()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == OpenInviteApp);
        foreach (var bad in new[] { "new Outlook.Application", "Activator.CreateInstance", "CoCreateInstance", "GetActiveObject" })
        {
            Assert.DoesNotContain(bad, f.Code);
        }
    }

    [Fact]
    public void DisplayMatcher_CatchesPlantedViolations()
    {
        Assert.Matches(DisplayRegex, "item.Display(false);");
        Assert.Matches(DisplayRegex, "item . Display ();");
        Assert.DoesNotMatch(DisplayRegex, "x.DisplayName");
        Assert.DoesNotMatch(DisplayRegex, "Display(false);");
    }

    [Fact]
    public void NeverDeletesOutlookItems()
    {
        // Only the app's own files (index databases, logs, partial attachment saves) may be deleted.
        var hits = Find(f => f.Code, @"\b\w+\s*\.\s*(Delete|PermanentDelete|EmptyDeletedItems)\s*\(",
                f => !f.Rel.StartsWith("src/ClippysRevenge.App/", StringComparison.Ordinal))
            .Where(h => !Regex.IsMatch(h, @": (File|Directory)\s*\.")).ToList();
        AssertNone(hits, "Clippy never deletes Outlook items, folders or mail (CLAUDE.md hard rule).");
    }

    // ---- Obsolete AI draft move (M16.4, SPEC 23.5, 23.10) ----

    private const string AppPrefix = "src/ClippysRevenge.App/";
    private const string ReplyFile = AppPrefix + "OutlookMail.Reply.cs";
    private const string ObsoleteFile = AppPrefix + "OutlookMail.ObsoleteDraft.cs";

    private static List<(string Rel, string Code)> RealFiles() => Scan.Value.Files.Select(f => (f.Rel, f.Code)).ToList();

    /// <summary>Any move-like call: .Move( / ?.Move( / .MoveTo( (whitespace-tolerant) or InvokeMember("Move"/"MoveTo".</summary>
    internal const string MoveLikePattern = @"\.\s*Move(To)?\s*\(|InvokeMember\s*\(\s*""Move(To)?""";

    private static readonly Regex AppMoveRegex = new(
        @"(?<recv>\w*)\s*\??\s*\.\s*Move(To)?\s*\(\s*\w*|InvokeMember\s*\(\s*""Move(To)?""\s*", RegexOptions.CultureInvariant);

    /// <summary>Outlook move calls in App code (File./Directory. exempt by receiver token), as "rel:line: match".</summary>
    internal static List<string> AppMoveHits(IEnumerable<(string Rel, string Code)> files)
    {
        var hits = new List<string>();
        foreach (var (rel, code) in files)
        {
            if (!rel.StartsWith(AppPrefix, StringComparison.Ordinal)) continue;
            foreach (Match m in AppMoveRegex.Matches(code))
            {
                // Only .NET IO calls by receiving token are exempt; casts, indexers and ?. receivers are not.
                if (m.Groups["recv"].Value is "File" or "Directory") continue;
                hits.Add($"{rel}:{LineOf(code, m.Index)}: {m.Value.Trim()}");
            }
        }
        return hits;
    }

    /// <summary>Files (other than the two allowed) whose code contains olFolderDeletedItems.</summary>
    internal static List<string> DeletedItemsFolderViolations(IEnumerable<(string Rel, string Code)> files) =>
        files.Where(f => f.Code.Contains("olFolderDeletedItems", StringComparison.Ordinal)
                && f.Rel != DraftInvitesApp && f.Rel != ObsoleteFile)
            .Select(f => f.Rel).ToList();

    /// <summary>Violations of the SPEC 23.10 rules for OutlookMail.ObsoleteDraft.cs; empty when it complies.</summary>
    internal static List<string> ObsoleteDraftViolations(string code)
    {
        var v = new List<string>();
        var moves = Regex.Matches(code, MoveLikePattern);
        if (moves.Count != 1) v.Add($"Expected exactly one .Move( but found {moves.Count}.");
        var deleted = Regex.Matches(code, @"olFolderDeletedItems").Count;
        if (deleted != 1) v.Add($"Expected exactly one olFolderDeletedItems but found {deleted}.");
        var evals = Regex.Matches(code, @"AiDraftGuard\s*\.\s*Evaluate\s*\(");
        if (evals.Count != 1) v.Add($"Expected exactly one AiDraftGuard.Evaluate( but found {evals.Count}.");
        if (Regex.Matches(code, @"var\s+status\s*=\s*AiDraftGuard\s*\.\s*Evaluate\s*\(").Count != 1)
            v.Add("Expected exactly one 'var status = AiDraftGuard.Evaluate('.");
        if (Regex.Matches(code, @"\bstatus\s*=(?![=>])").Count != 1) v.Add("'status' must be assigned exactly once.");
        if (evals.Count == 1 && moves.Count == 1 && evals[0].Index >= moves[0].Index) v.Add("Evaluate must come before the Move.");

        var sig = Regex.Match(code, @"ObsoleteDraftMove\s+MoveObsoleteAiDraft\s*\(");
        var bodyStart = -1;
        var bodyEnd = -1;
        if (!sig.Success)
        {
            v.Add("MoveObsoleteAiDraft not found.");
        }
        else
        {
            bodyStart = code.IndexOf('{', sig.Index);
            if (bodyStart >= 0)
            {
                var depth = 0;
                for (var i = bodyStart; i < code.Length; i++)
                {
                    if (code[i] == '{') depth++;
                    else if (code[i] == '}' && --depth == 0) { bodyEnd = i; break; }
                }
            }
            if (bodyStart < 0 || bodyEnd < 0) v.Add("MoveObsoleteAiDraft body not found.");
        }
        if (bodyEnd > 0)
        {
            foreach (var m in evals.Cast<Match>().Concat(moves))
            {
                if (m.Index < bodyStart || m.Index > bodyEnd) v.Add("Evaluate and Move must both be inside MoveObsoleteAiDraft.");
            }
        }

        if (moves.Count == 1)
        {
            var guarded = false;
            var depth = 0;
            for (var p = moves[0].Index - 1; p >= 0 && !guarded; p--)
            {
                if (code[p] == '}') depth++;
                else if (code[p] == '{')
                {
                    if (depth > 0) { depth--; continue; }
                    var before = code[Math.Max(0, p - 200)..p].TrimEnd();
                    guarded = Regex.IsMatch(before, @"if\s*\(\s*status\s*==\s*ObsoleteDraftStatus\s*\.\s*Movable\s*\)$");
                }
            }
            if (!guarded) v.Add("The Move must sit inside the block of 'if (status == ObsoleteDraftStatus.Movable)'.");
        }

        if (Regex.IsMatch(code, @"\.\s*(Save|Send|Display|Copy|Close)\s*\(") || Regex.IsMatch(code, @"Delete\s*\("))
            v.Add("Save, Send, Display, Copy, Close and Delete are forbidden in this file.");
        if (Regex.IsMatch(code, @"\b\w+\s*\.\s*\w+\s*=(?![=>])")) v.Add("Property assignment is forbidden in this file.");
        return v;
    }

    [Fact]
    public void OnlyTwoOutlookMoves()
    {
        var hits = AppMoveHits(RealFiles());
        Assert.True(hits.Count == 2
                && hits.Any(h => h.StartsWith(ReplyFile + ":", StringComparison.Ordinal) && h.EndsWith("reply.Move(drafts", StringComparison.Ordinal))
                && hits.Any(h => h.StartsWith(ObsoleteFile + ":", StringComparison.Ordinal) && h.EndsWith("draft.Move(deletedItems", StringComparison.Ordinal)),
            "Only two Outlook .Move( calls are allowed (new reply draft into Drafts; obsolete AI draft into Deleted Items), found:"
            + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void ObsoleteDraftFile_FollowsTheGuardRules()
    {
        var f = RealFiles().SingleOrDefault(x => x.Rel == ObsoleteFile);
        Assert.True(f.Rel is not null, ObsoleteFile + " must exist.");
        var v = ObsoleteDraftViolations(f.Code);
        Assert.True(v.Count == 0, string.Join(Environment.NewLine, v));
    }

    [Fact]
    public void DeletedItemsFolder_OnlyInTwoFiles()
    {
        var files = RealFiles();
        var v = DeletedItemsFolderViolations(files);
        Assert.True(v.Count == 0, "olFolderDeletedItems only in the two allowed files: " + string.Join(", ", v));
        Assert.Contains(files, f => f.Rel == DraftInvitesApp && f.Code.Contains("olFolderDeletedItems", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Rel == ObsoleteFile && f.Code.Contains("olFolderDeletedItems", StringComparison.Ordinal));
    }

    [Fact]
    public void Fingerprint_ReadInOnePlace()
    {
        var app = RealFiles().Where(f => f.Rel.StartsWith(AppPrefix, StringComparison.Ordinal)).ToList();
        var compute = app.Where(f => Regex.IsMatch(f.Code, @"DraftFingerprint\s*\.\s*Compute\s*\(")).Select(f => f.Rel).ToList();
        Assert.Equal([ObsoleteFile], compute);
        var defs = app.Where(f => Regex.IsMatch(f.Code, @"static\s+string\s+ReadDraftFingerprint\s*\(")).Select(f => f.Rel).ToList();
        Assert.Equal([ObsoleteFile], defs);
        var reply = app.Single(f => f.Rel == ReplyFile).Code;
        var save = Regex.Match(reply, @"reply\s*\.\s*Save\s*\(");
        var read = reply.IndexOf("TryReadDraftFingerprint(reply)", StringComparison.Ordinal);
        Assert.True(save.Success && read > save.Index, "CreateReplyDraft must read the fingerprint after reply.Save().");
    }

    [Fact]
    public void MoveScan_CatchesPlantedSecondMove()
    {
        var files = RealFiles();
        files.Add((AppPrefix + "Other.cs", "x.Move(deletedItems);"));
        Assert.Equal(3, AppMoveHits(files).Count);
    }

    [Theory]
    [InlineData("((Outlook.MailItem)o).Move(f);")]
    [InlineData("x?.Move(f);")]
    [InlineData("items[1].Move(f);")]
    [InlineData("folder.MoveTo(f);")]
    [InlineData("x . Move ( f );")]
    [InlineData("x\r\n    .Move(f);")]
    [InlineData("var r = o.GetType().InvokeMember(\"Move\", flags, null, o, args);")]
    [InlineData("o.GetType().InvokeMember( \"MoveTo\" , flags, null, o, args);")]
    [InlineData("Foo.File.Move2(a); item.Move(f);")]
    public void MoveScan_CatchesEveryPlantedForm(string code)
    {
        Assert.NotEmpty(AppMoveHits([(AppPrefix + "Other.cs", code)]));
        Assert.Matches(MoveLikePattern, code);
        Assert.NotEmpty(AiForbiddenHits(code));
    }

    [Theory]
    [InlineData("File.Move(a, b, true);")]
    [InlineData("System.IO.File.Move(a, b);")]
    [InlineData("Directory.Move(a, b);")]
    [InlineData("Directory . Move (a, b);")]
    public void MoveScan_ExemptsDotNetIo(string code)
    {
        Assert.Empty(AppMoveHits([(AppPrefix + "Other.cs", code)]));
        Assert.Empty(AiForbiddenHits(code));
    }

    private const string CompliantMethod = """
        internal ObsoleteDraftMove MoveObsoleteAiDraft(Outlook.Application app, string mailbox, string draftEntryId,
            string expectedFingerprint)
        {
            var draft = OpenDraft(app, mailbox, draftEntryId);
            if (draft is null) return new ObsoleteDraftMove(ObsoleteDraftStatus.Gone, "");
            Outlook.MAPIFolder? parent = null;
            Outlook.Store? store = null;
            Outlook.MAPIFolder? deletedItems = null;
            object? moved = null;
            try
            {
                var info = ReadDraftInfo(app, draft);
                var status = AiDraftGuard.Evaluate(info, expectedFingerprint);
                if (status == ObsoleteDraftStatus.Movable)
                {
                    parent = (Outlook.MAPIFolder)draft.Parent;
                    store = parent.Store;
                    deletedItems = TryDeletedItems(store);
                    if (deletedItems is null) return new ObsoleteDraftMove(ObsoleteDraftStatus.NoDeletedItems, info.Subject);
                    moved = draft.Move(deletedItems);
                    return new ObsoleteDraftMove(ObsoleteDraftStatus.Moved, info.Subject);
                }
                return new ObsoleteDraftMove(status, info.Subject);
            }
            finally
            {
                Release(moved);
            }
        }

        static Outlook.MAPIFolder? TryDeletedItems(Outlook.Store store)
        {
            try { return store.GetDefaultFolder(Outlook.OlDefaultFolders.olFolderDeletedItems); }
            catch { return null; }
        }
        """;

    private const string EvalLine = "var status = AiDraftGuard.Evaluate(info, expectedFingerprint);";
    private const string MoveLine = "moved = draft.Move(deletedItems);";
    private const string IfLine = "if (status == ObsoleteDraftStatus.Movable)";

    private static string Planted(string name) => name switch
    {
        "a" => CompliantMethod.Replace(MoveLine, "").Replace("var info = ReadDraftInfo(app, draft);", "moved = draft.Move(deletedItems);\n var info = ReadDraftInfo(app, draft);"),
        "b" => CompliantMethod.Replace(MoveLine, "").Replace("return new ObsoleteDraftMove(status, info.Subject);", MoveLine + "\n return new ObsoleteDraftMove(status, info.Subject);"),
        "c" => CompliantMethod.Replace(EvalLine, EvalLine + "\n draft.Delete();"),
        "d" => CompliantMethod.Replace(EvalLine, EvalLine + "\n draft.UnRead = false;"),
        "e" => CompliantMethod.Replace(EvalLine, EvalLine + "\n draft.Save();"),
        "f" => CompliantMethod + "\nstatic object? Other(Outlook.Store s) => s.GetDefaultFolder(Outlook.OlDefaultFolders.olFolderDeletedItems);",
        "g" => CompliantMethod.Replace(IfLine, "status = ObsoleteDraftStatus.Movable;\n " + IfLine),
        "h" => CompliantMethod.Replace(IfLine, "if (status != ObsoleteDraftStatus.Gone)"),
        "i" => CompliantMethod.Replace(EvalLine, "var status = Check(info, expectedFingerprint);")
            + "\nstatic ObsoleteDraftStatus Check(AiDraftInfo i, string f) { var s2 = AiDraftGuard.Evaluate(i, f); return s2; }",
        "j" => CompliantMethod.Replace(MoveLine, MoveLine + "\n draft.Move(other);"),
        _ => throw new ArgumentException(name),
    };

    [Fact]
    public void ObsoleteDraftScan_AcceptsTheCompliantShape()
    {
        var v = ObsoleteDraftViolations(Strip(CompliantMethod, blankStrings: true, lits: null));
        Assert.True(v.Count == 0, string.Join(Environment.NewLine, v));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    [InlineData("c")]
    [InlineData("d")]
    [InlineData("e")]
    [InlineData("f")]
    [InlineData("g")]
    [InlineData("h")]
    [InlineData("i")]
    [InlineData("j")]
    public void ObsoleteDraftScan_CatchesPlantedViolations(string variant)
    {
        var v = ObsoleteDraftViolations(Strip(Planted(variant), blankStrings: true, lits: null));
        Assert.NotEmpty(v);
    }

    [Fact]
    public void DeletedItemsScan_CatchesPlantedFile()
    {
        var files = RealFiles();
        files.Add((AppPrefix + "Other.cs", "f = s.GetDefaultFolder(Outlook.OlDefaultFolders.olFolderDeletedItems);"));
        var v = DeletedItemsFolderViolations(files);
        Assert.Single(v);
        Assert.Contains("Other.cs", v[0]);
    }

    // ---- Draft invite category (M15.2, SPEC 22.2) ----

    private const string DraftInvitesApp = "src/ClippysRevenge.App/OutlookCalendar.DraftInvites.cs";
    private const string InvitesApp = "src/ClippysRevenge.App/OutlookCalendar.Invites.cs";
    private const string CategoriesAssign = @"\.\s*Categories\s*=(?![=>])";
    private const string AnyAssign = @"\b\w+\s*\.\s*(\w+)\s*=(?![=>])";

    [Fact]
    public void CategoriesWrites_OnlyInCreateMeetingAndCheck()
    {
        var hits = Find(f => f.Code, CategoriesAssign);
        Assert.Equal(2, hits.Count);
        Assert.Single(hits, h => h.StartsWith(InvitesApp + ":", StringComparison.Ordinal));
        Assert.Single(hits, h => h.StartsWith(DraftInvitesApp + ":", StringComparison.Ordinal));
    }

    [Fact]
    public void DraftInviteCheck_IsCategoriesOnlySave()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == DraftInvitesApp);
        Assert.Single(Regex.Matches(f.Code, @"\.\s*Save\s*\(\s*\)"));
        var assigns = Regex.Matches(f.Code, AnyAssign);
        var m = Assert.Single(assigns);
        Assert.Equal("Categories", m.Groups[1].Value);
        Assert.DoesNotMatch(@"\.\s*(Close|Display|Send|Move|MoveTo|Delete|PermanentDelete)\s*\(", f.Code);
    }

    [Fact]
    public void MasterCategories_NeverRecolouredOrRemoved()
    {
        var files = Scan.Value.Files.Where(f => f.Rel.StartsWith("src/ClippysRevenge.App/OutlookCalendar", StringComparison.Ordinal)).ToList();
        Assert.Contains(files, f => f.Rel == InvitesApp);
        Assert.Contains(files, f => f.Rel == DraftInvitesApp);
        var bad = files.SelectMany(f => Regex.Matches(f.Code, @"\.\s*Color\s*=(?!=)|\.\s*Remove\s*\(")
            .Select(m => $"{f.Rel}:{LineOf(f.Code, m.Index)}: {m.Value}")).ToList();
        AssertNone(bad, "Master-list categories are never recoloured or removed.");
        Assert.Contains("OlCategoryColor.olCategoryColorOrange", files.Single(f => f.Rel == InvitesApp).Code);
    }

    [Fact]
    public void CategoryName_IsTheSpecString()
    {
        Assert.Equal("Clippy draft invite", DraftInvites.CategoryName);
        Assert.EndsWith("/8229000B", DraftInvites.FInvitedProperty);
        Assert.Contains("{00062002-0000-0000-C000-000000000046}", DraftInvites.FInvitedProperty);
    }

    [Fact]
    public void CategoryScanMatchers_CatchPlantedViolations()
    {
        Assert.Matches(CategoriesAssign, "item.Categories = x;");
        Assert.DoesNotMatch(CategoriesAssign, "if (item.Categories == x) {}");
        Assert.DoesNotMatch(CategoriesAssign, "var c = item.Categories;");
        var m = Regex.Match("item.Subject = \"x\";", AnyAssign);
        Assert.True(m.Success);
        Assert.Equal("Subject", m.Groups[1].Value);
    }

    // ---- Graph ----

    [Fact]
    public void NoGraphOrMsal()
    {
        AssertNone(Find(f => f.WithStrings, @"graph\.microsoft\.com|Microsoft\.Graph|\bMsal\w*|Microsoft\.Identity|login\.microsoftonline|\bGraphServiceClient\b",
            opts: RegexOptions.IgnoreCase), "Graph / MSAL / OAuth are forbidden.");

        var root = Scan.Value.Root;
        var bad = new List<string>();
        foreach (var p in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "Directory.Packages.props", SearchOption.AllDirectories)))
        {
            var lines = File.ReadAllLines(p);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"Microsoft\.Graph|Microsoft\.Identity|\bMsal", RegexOptions.IgnoreCase))
                {
                    bad.Add($"{Path.GetRelativePath(root, p)}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }
        AssertNone(bad, "Graph / identity package references are forbidden.");
    }

    // ---- Binding ----

    [Fact]
    public void NoWildcardBinding()
    {
        AssertNone(Find(f => f.Code, @"IPAddress\s*\.\s*(Any|IPv6Any)\b|\bListenAnyIP\b|\bUseUrls\b|\bIPv6Any\b"),
            "Wildcard binding is forbidden; bind IPAddress.Loopback only.");
        AssertNone(Find(f => f.WithStrings, @"0\.0\.0\.0|\[::\]|://\*|://\+"), "Wildcard address literal in src.");
    }

    [Fact]
    public void KestrelBindsLoopback()
    {
        var host = Scan.Value.Files.Single(f => f.Rel == "src/ClippysRevenge.Core/McpHttpHost.cs");
        Assert.Matches(@"\.Listen\s*\(\s*IPAddress\s*\.\s*Loopback\s*,", host.Code);
        AssertNone(Find(f => f.Code, @"\.\s*Listen\s*\(\s*(?!IPAddress\s*\.\s*Loopback\b)[^)]*\)"),
            "Every Listen( must use IPAddress.Loopback.");
    }

    // ---- Reply subject ----

    [Fact]
    public void ReplySubjects_OnlyViaReplySubject()
    {
        var hits = new List<string>();
        foreach (var f in Scan.Value.Files)
        {
            if (f.Rel.EndsWith("/ReplySubject.cs", StringComparison.Ordinal)) continue;
            foreach (var lit in f.Literals)
            {
                var bar = lit.IndexOf('|');
                var body = lit[(bar + 1)..];
                if (Regex.IsMatch(body, @"^\s*(re|fw|fwd)\s*:", RegexOptions.IgnoreCase))
                {
                    hits.Add($"{f.Rel}:{lit[..bar]}: \"{body}\"");
                }
            }
        }
        AssertNone(hits, "Reply/forward subject prefixes may only be built by ReplySubject.Normalize.");
    }

    [Fact]
    public void ReplySubject_UsedByReplyDraftPath()
    {
        Assert.Contains(Scan.Value.Files, f => f.Rel != "src/ClippysRevenge.Core/ReplySubject.cs"
            && Regex.IsMatch(f.Code, @"ReplySubject\s*\.\s*Normalize\s*\("));
    }

    // ---- The scanner itself ----

    [Fact]
    public void Strip_IgnoresCommentsAndStrings_KeepsLineNumbers()
    {
        const string src = "// x.Send()\nvar a = \"x.Send()\"; /* y.Send()\n z.Send() */ var b = @\"q\"\"\n.Send()\"; var c = '\"';\nreal.Send();\n";
        var code = Strip(src, blankStrings: true, lits: null);
        Assert.Single(Regex.Matches(code, @"\.Send\b"));
        Assert.Equal(src.Count(ch => ch == '\n'), code.Count(ch => ch == '\n'));
        Assert.Equal(5, LineOf(code, code.IndexOf(".Send", StringComparison.Ordinal)));

        var lits = new List<string>();
        var kept = Strip(src, blankStrings: false, lits);
        Assert.DoesNotContain("y.Send", kept);
        Assert.Contains(lits, l => l == "2|x.Send()");
    }

    private const string ApiKeySourcesFile = "src/ClippysRevenge.Core/ApiKeySources.cs";
    private const string ProgramFile = "src/ClippysRevenge.App/Program.cs";

    private static readonly Regex AnthropicLiteral = new("ANTHROPIC_");
    private static readonly Regex EnvTargetRegex = new(@"\bEnvironmentVariableTarget\b");
    private static readonly Regex ChildEnvRemoveRegex = new(
        @"\.Environment\s*\.\s*Remove\s*\(\s*EnvironmentApiKey\s*\.\s*VariableName\s*\)");

    /// <summary>"rel:line|text" of every literal containing ANTHROPIC_.</summary>
    internal static List<string> AnthropicLiteralHits(IEnumerable<(string Rel, string[] Literals)> files) =>
        files.SelectMany(f => f.Literals.Where(l => AnthropicLiteral.IsMatch(l)).Select(l => f.Rel + ":" + l)).ToList();

    [Fact]
    public void AnthropicApiKeyLiteral_OnlyInApiKeySources()
    {
        var hits = AnthropicLiteralHits(Scan.Value.Files.Select(f => (f.Rel, f.Literals)));
        Assert.All(hits, h => Assert.StartsWith(ApiKeySourcesFile + ":", h, StringComparison.Ordinal));
        var single = Assert.Single(hits);
        Assert.EndsWith("|ANTHROPIC_API_KEY", single, StringComparison.Ordinal);

        var planted = AnthropicLiteralHits([("x.cs", ["3|ANTHROPIC_BASE_URL"])]);
        Assert.Equal(["x.cs:3|ANTHROPIC_BASE_URL"], planted);
    }

    [Fact]
    public void EnvironmentVariableTarget_OnlyInProgram()
    {
        AssertNone(Find(x => x.Code, EnvTargetRegex.ToString(), x => x.Rel == ProgramFile),
            "EnvironmentVariableTarget may only appear in Program.cs.");
        Assert.Matches(EnvTargetRegex, "Environment.GetEnvironmentVariable(n, EnvironmentVariableTarget.User)");
        Assert.Matches(EnvTargetRegex, Scan.Value.Files.Single(x => x.Rel == ProgramFile).Code);
    }

    [Fact]
    public void Program_LogSecrets_IncludeEnvironmentKey()
    {
        var code = Scan.Value.Files.Single(x => x.Rel == ProgramFile).Code;
        Assert.Matches(@"Secrets\s*=[^;]*LastValid", code);
        Assert.DoesNotMatch(@"Secrets\s*=[^;]*LastValid", "Secrets = () => [tokens.Current, store.CachedApiKey];");
    }

    [Fact]
    public void Program_UsageIsRecordedOncePerCall()
    {
        // SPEC 19.13 (M22 review): one UsageRecordingModel per inner model, none around the switch.
        var code = Scan.Value.Files.Single(x => x.Rel == ProgramFile).Code;
        const string pattern = @"new\s+UsageRecordingModel\s*\(\s*theSwitch\b";
        Assert.DoesNotMatch(pattern, code);
        Assert.Matches(pattern, "draftModel = new UsageRecordingModel(theSwitch, () => x, aiUsage, log);");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(code, @"new\s+UsageRecordingModel\s*\(").Count);
    }

    [Fact]
    public void ClaudeCli_RemovesApiKeyFromChildEnvironment()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == ClaudeCliFile);
        Assert.Matches(ChildEnvRemoveRegex, f.Code);
        Assert.DoesNotMatch(ChildEnvRemoveRegex, "psi.Environment.Remove(\"ANTHROPIC_API_KEY\");");
        Assert.Matches(ChildEnvRemoveRegex, "psi.Environment.Remove(EnvironmentApiKey.VariableName);");
    }

    [Fact]
    public void AnthropicApi_UsesOnlyTheKeyItIsGiven()
    {
        const string model = "src/ClippysRevenge.Core/AnthropicApiModel.cs";
        var f = Scan.Value.Files.Single(x => x.Rel == model);
        var ctor = @"new\s+AnthropicClient\s*\(";
        Assert.Matches(ctor, f.Code);
        AssertNone(Find(x => x.Code, ctor, x => x.Rel == model), "AnthropicClient may only be built in AnthropicApiModel.cs.");
        foreach (var required in new[] { @"ApiKey\s*=", @"MaxRetries\s*=\s*0", @"BaseUrl\s*=\s*ApiBaseUrl", @"OpenTelemetry\s*=\s*false" })
            Assert.Matches(required, f.Code);
        foreach (var forbidden in new[]
        {
            @"\bAuthToken\s*=", @"\bCredentials\s*=", "AnthropicCredentials", @"\bThinking\s*=", @"\bTools\s*=",
            @"\bToolChoice\s*=", @"\bContainer\s*=", @"\.\s*Beta\b", "ANTHROPIC_",
        })
        {
            Assert.DoesNotMatch(forbidden, f.Code);
        }
        Assert.DoesNotMatch("ANTHROPIC_", f.WithStrings);
        AssertNone(Find(x => x.Code, "AnthropicCredentials", x => x.Rel == model), "AnthropicCredentials must not be used.");
    }

    // ---- AI drafting (SPEC 19.12) ----

    private static readonly Regex CredentialLiteral = new(@"\.credentials|claudeAiOauth|oauthAccount|sk-ant-oat", RegexOptions.IgnoreCase);

    private static readonly Regex AiForbiddenCall = new(@"\.\s*(Send|Display|Move|MoveTo)\s*\(|InvokeMember\s*\(\s*""(Send|Move|MoveTo)""|\bDelete\s*\(|\bPermanentDelete\s*\(");

    private static bool Hit(Regex re, string s) => re.IsMatch(s);

    internal static bool IsAiFile(string rel)
    {
        var name = Path.GetFileName(rel);
        return name.StartsWith("Draft", StringComparison.Ordinal) || name.StartsWith("Claude", StringComparison.Ordinal)
            || name.StartsWith("Style", StringComparison.Ordinal) || name.StartsWith("Anthropic", StringComparison.Ordinal)
            || name.StartsWith("Facts", StringComparison.Ordinal) || name.StartsWith("OutlookAiMailbox", StringComparison.Ordinal)
            || name.StartsWith("Related", StringComparison.Ordinal) || name.StartsWith("OutlookAttachmentSource", StringComparison.Ordinal);
    }

    /// <summary>Forbidden Outlook-style calls in AI file code; File./Directory. calls (temp files, atomic rename) are exempt.</summary>
    internal static List<string> AiForbiddenHits(string code)
    {
        var hits = new List<string>();
        foreach (Match m in AiForbiddenCall.Matches(code))
        {
            var lineStart = code.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
            // For ".Move(" the receiver precedes the match; for "Delete(" the receiver precedes a dot just before it.
            var prefix = code[lineStart..m.Index];
            if (!m.Value.StartsWith('.') && prefix.EndsWith('.')) prefix = prefix[..^1];
            if (Regex.IsMatch(prefix, @"\b(File|Directory)\s*$")) continue;
            hits.Add($"line {LineOf(code, m.Index)}: {m.Value.Trim()}");
        }
        return hits;
    }

    [Fact]
    public void AiFiles_SendDisplayMoveDelete_Absent()
    {
        var files = Scan.Value.Files.Where(f => IsAiFile(f.Rel)).ToList();
        Assert.Contains(files, f => f.Rel.EndsWith("/ClaudeCli.cs", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Rel.EndsWith("/OutlookAiMailbox.cs", StringComparison.Ordinal));
        var hits = files.SelectMany(f => AiForbiddenHits(f.Code).Select(h => f.Rel + ": " + h)).ToList();
        AssertNone(hits, "AI files must not call .Send(, .Display(, .Move( or Delete( (File./Directory. calls are exempt).");
    }

    [Fact]
    public void AiForbiddenHits_MatcherCatchesPlantedViolations()
    {
        Assert.NotEmpty(AiForbiddenHits("item.Send();"));
        Assert.NotEmpty(AiForbiddenHits("item . Display(false);"));
        Assert.NotEmpty(AiForbiddenHits("reply.Move(drafts);"));
        Assert.NotEmpty(AiForbiddenHits("item.Delete();"));
        Assert.NotEmpty(AiForbiddenHits("Delete(x);"));
        Assert.NotEmpty(AiForbiddenHits("File.Exists(a); item.Delete();"));
        Assert.Empty(AiForbiddenHits("File.Delete(tmp); File.Move(a, b, true); Directory.Delete(d, true);"));
        Assert.Empty(AiForbiddenHits("var x = list.Remove(y);"));
        Assert.True(IsAiFile("src/A/DraftWorker.cs"));
        Assert.True(IsAiFile("src/A/OutlookAiMailbox.cs"));
        Assert.True(IsAiFile("src/A/FactsFile.cs"));
        Assert.True(IsAiFile("src/A/FactsReporter.cs"));
        Assert.True(IsAiFile("src/A/RelatedMail.cs"));
        Assert.True(IsAiFile("src/A/DraftWorker.Related.cs"));
        Assert.True(IsAiFile("src/A/DraftReasonLine.cs"));
        Assert.True(IsAiFile("src/A/DraftWorker.Reason.cs"));
        Assert.True(IsAiFile("src/A/OutlookAttachmentSource.cs"));
        Assert.True(IsAiFile("src/A/DraftAttachments.Com.cs"));
        Assert.False(IsAiFile("src/A/OutlookMail.cs"));
    }

    [Fact]
    public void NoClaudeCredentialReferences_InStringLiterals()
    {
        var hits = new List<string>();
        foreach (var f in Scan.Value.Files)
        {
            hits.AddRange(f.Literals.Where(l => CredentialLiteral.IsMatch(l[(l.IndexOf('|') + 1)..])).Select(l => $"{f.Rel}:{l}"));
        }
        AssertNone(hits, "No literal may reference Claude credential stores (.credentials, claudeAiOauth, oauthAccount, sk-ant-oat).");
        Assert.True(Hit(CredentialLiteral, ".credentials.json"));
        Assert.True(Hit(CredentialLiteral, "sk-ant-oat01-abc"));
        Assert.True(Hit(CredentialLiteral, "claudeAiOauth"));
        Assert.True(Hit(CredentialLiteral, "oauthAccount"));
        Assert.False(Hit(CredentialLiteral, "sk-ant-api03-abc"));
    }

    [Fact]
    public void NoLiteralBareOrLogin_MatcherCatchesPlantedViolations()
    {
        var lits = new List<string>();
        Strip("var a = \"--bare\"; var b = \"login\"; var c = \"--json-schema\";", blankStrings: false, lits);
        var texts = lits.Select(l => l[(l.IndexOf('|') + 1)..]).ToList();
        Assert.Contains("--bare", texts);
        Assert.Contains("login", texts);
        Assert.Contains("--json-schema", texts);
    }

    [Fact]
    public void ModelGetsNoTools_ClaudeCliArgsAndApiCall()
    {
        var cli = Scan.Value.Files.Single(f => f.Rel == ClaudeCliFile);
        var lits = cli.Literals.Select(l => l[(l.IndexOf('|') + 1)..]).ToList();
        Assert.Contains("--tools", lits);
        Assert.DoesNotContain(lits, l => l is "--mcp-config" or "--allowedTools" or "--dangerously-skip-permissions");
        var api = Scan.Value.Files.Single(f => f.Rel == "src/ClippysRevenge.Core/AnthropicApiModel.cs");
        Assert.DoesNotMatch(@"\bTools\s*=|\bToolChoice\s*=|\bMcpServers\b", api.Code);
        Assert.Matches(@"\bTools\s*=", "Tools = x");
    }

    [Fact]
    public void AiOutput_ReachesOutlookOnlyThroughReplyDraftWriter()
    {
        // The model classes never touch COM; only OutlookAiMailbox (App) calls the reply-draft path.
        var comTypes = new Regex(@"\bOutlook\.|\bMarshal\b|\bMailItem\b|CreateReplyDraft");
        var core = Scan.Value.Files.Where(f => f.Rel.StartsWith("src/ClippysRevenge.Core/", StringComparison.Ordinal) && IsAiFile(f.Rel));
        var hits = core.Where(f => comTypes.IsMatch(f.Code)).Select(f => f.Rel).ToList();
        AssertNone(hits, "AI files in Core must not reference COM types or CreateReplyDraft.");
        Assert.True(Hit(comTypes, "x.CreateReplyDraft()"));
    }

    // ---- Log safety (SPEC 5.1, 11.11, 11.12) ----

    private static readonly Regex LogCall = new(@"\.Log(Trace|Debug|Information|Warning|Error|Critical)?\s*\(");
    private static readonly Regex LogArgBad = new(
        @"\b(sql|query|sender|recipient|subject|body|folder|date_from|date_to|attachment_name|attachment_ext|mailbox|group_by|order|text|id)\b|\.Rows\b|\.Columns\b(?!\.Count\b)");

    internal static List<string> LogArgumentHits(string code, string rel)
    {
        var hits = new List<string>();
        foreach (Match m in LogCall.Matches(code))
        {
            var end = code.IndexOf(';', m.Index);
            var call = code[m.Index..(end < 0 ? code.Length : end)];
            if (LogArgBad.IsMatch(call))
            {
                hits.Add($"{rel}:{LineOf(code, m.Index)}: {call.Trim()}");
            }
        }
        return hits;
    }

    [Fact]
    public void IndexQueryAndEmailStats_NeverLog()
    {
        foreach (var rel in new[] { "src/ClippysRevenge.Core/IndexQuery.cs", "src/ClippysRevenge.Core/EmailStats.cs" })
        {
            var f = Scan.Value.Files.SingleOrDefault(x => x.Rel == rel);
            Assert.NotNull(f);
            Assert.DoesNotMatch(@"\bILogger\b|\bLog(Trace|Debug|Information|Warning|Error|Critical)?\s*\(|\bConsole\.|\bDebug\.Write|\bTrace\.Write", f!.Code);
        }
    }

    [Fact]
    public void McpToolsLogCalls_NeverTakeSqlSearchTextOrCells()
    {
        var files = Scan.Value.Files.Where(f => f.Rel.StartsWith("src/ClippysRevenge.App/McpTools", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(files);
        var hits = files.SelectMany(f => LogArgumentHits(f.Code, f.Rel)).ToList();
        AssertNone(hits, "Log calls in McpTools*.cs must not take SQL, search text, cell values or column names.");
        var index = files.Single(f => f.Rel.EndsWith("McpTools.Index.cs", StringComparison.Ordinal));
        Assert.True(LogCall.Matches(index.Code).Count >= 2);
    }

    [Fact]
    public void LogArgumentMatcher_CatchesPlantedViolations()
    {
        Assert.Single(LogArgumentHits("log.LogDebug(\"\", sql);", "x"));
        Assert.Single(LogArgumentHits("log.LogDebug(\"\", r.Rows[0][1]);", "x"));
        Assert.Single(LogArgumentHits("log.LogDebug(\"\", r.Columns);", "x"));
        Assert.Single(LogArgumentHits("log.LogError(ex, \"\", query);", "x"));
        Assert.Empty(LogArgumentHits("log.LogDebug(\"\", r.RowCount, r.Columns.Count, MailboxLabel(key), r.ElapsedMs);", "x"));
    }

    [Fact]
    public void IndexTools_ReadOnly_CoreTexts_NoCom()
    {
        var f = Scan.Value.Files.Single(x => x.Rel.EndsWith("McpTools.Index.cs", StringComparison.Ordinal));
        foreach (var s in new[]
        {
            "Name = \"email_stats\", ReadOnly = true, Idempotent = true",
            "Name = \"query_index\", ReadOnly = true, Idempotent = true",
            "[Description(EmailStats.ToolDescription)]",
            "[Description(IndexQueryTexts.ToolDescription)]",
        })
        {
            Assert.Contains(s, f.WithStrings);
        }
        Assert.DoesNotMatch(@"\bworker\.|\bstores\.|\bRunAsync\b|\bEnsureResolvedAsync\b|\bOutlookMail\b", f.Code);
    }

    [Fact]
    public void HealthTools_ReadOnly_CoreTexts_NoCom()
    {
        var f = Scan.Value.Files.Single(x => x.Rel.EndsWith("McpTools.Health.cs", StringComparison.Ordinal));
        foreach (var s in new[]
        {
            "Name = \"explain_draft_decision\", ReadOnly = true, Idempotent = true",
            "Name = \"clippy_health\", ReadOnly = true, Idempotent = true",
            "[Description(DraftExplainTexts.ToolDescription)]",
            "[Description(ClippyHealthTexts.ToolDescription)]",
        })
        {
            Assert.Contains(s, f.WithStrings);
        }
        Assert.DoesNotMatch(@"\bworker\.|\bstores\.|\bRunAsync\b|\bEnsureResolvedAsync\b|\bOutlookMail\b|\bSend\(|\bMove\(", f.Code);
    }

    [Fact]
    public void HealthTools_LogNoArguments()
    {
        var f = Scan.Value.Files.Single(x => x.Rel.EndsWith("McpTools.Health.cs", StringComparison.Ordinal));
        Assert.Empty(LogArgumentHits(f.Code, f.Rel));
        Assert.Contains("log.LogDebug(\"explain_draft_decision: status {Status}, {Drafts} drafts, {Ms} ms\"", f.WithStrings);
        Assert.Contains("log.LogDebug(\"clippy_health: {Ms} ms\"", f.WithStrings);
    }

    [Fact]
    public void RecentLog_Wired()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == ProgramFile);
        Assert.Contains("new RecentLogProvider(", f.Code);
        Assert.True(Regex.Matches(f.Code, Regex.Escape(".AddProvider(recentLog)")).Count >= 2);
        Assert.Contains("Secrets = logSecrets", f.Code);
        Assert.Contains("new RecentLogProvider(logSecrets", f.Code);
    }

    // ---- Attachment links (M17.3, SPEC 24.6) ----

    private static bool IsLinkFile(string rel)
    {
        var name = Path.GetFileName(rel);
        return name.StartsWith("AttachmentLinks", StringComparison.Ordinal)
            || name is "FilesEndpoint.cs" or "PrivateFolder.cs" or "UploadLinks.cs" or "UploadsEndpoint.cs";
    }

    private static readonly Regex LinkLogArgBad = new(
        @"\b(token|Token|tempPath|TempPath|path|Path|FileName|fileName|filename|original|originalName|url|Url|Folder|folder|link|id)\b");

    /// <summary>Log calls whose arguments (text up to the first ';', strings blanked) name a token, path, url or file name.</summary>
    internal static List<string> LinkLogHits(string code, string rel)
    {
        var hits = new List<string>();
        foreach (Match m in LogCall.Matches(code))
        {
            var end = code.IndexOf(';', m.Index);
            var call = code[m.Index..(end < 0 ? code.Length : end)];
            if (LinkLogArgBad.IsMatch(call))
            {
                hits.Add($"{rel}:{LineOf(code, m.Index)}: {call.Trim()}");
            }
        }
        return hits;
    }

    [Fact]
    public void LinkFiles_NeverTouchTheIndex()
    {
        var files = Scan.Value.Files.Where(f => IsLinkFile(f.Rel)).ToList();
        foreach (var rel in new[]
        {
            "src/ClippysRevenge.Core/AttachmentLinks.cs",
            "src/ClippysRevenge.Core/AttachmentLinks.Helpers.cs",
            "src/ClippysRevenge.Core/AttachmentLinks.Tool.cs",
            "src/ClippysRevenge.Core/FilesEndpoint.cs",
            "src/ClippysRevenge.App/PrivateFolder.cs",
            "src/ClippysRevenge.Core/UploadLinks.cs",
            "src/ClippysRevenge.Core/UploadsEndpoint.cs",
        })
        {
            Assert.Contains(files, f => f.Rel == rel);
        }
        var hits = files.Where(f => Regex.IsMatch(f.Code, @"\b(EmailIndex|MailboxIndexes|UpsertBatch|SetThreadMeta)\b"))
            .Select(f => f.Rel).ToList();
        AssertNone(hits, "Attachment link files must never touch the email index (attachment content never enters the index).");
    }

    [Fact]
    public void LinkFiles_LogNoTokenPathOrName()
    {
        var files = Scan.Value.Files.Where(f => IsLinkFile(f.Rel)).ToList();
        AssertNone(files.SelectMany(f => LinkLogHits(f.Code, f.Rel)).ToList(),
            "Link files must not log a token, path, url or file name.");
        foreach (var rel in new[]
                 {
                     "src/ClippysRevenge.Core/AttachmentLinks.cs", "src/ClippysRevenge.Core/AttachmentLinks.Tool.cs",
                     "src/ClippysRevenge.Core/UploadLinks.cs", "src/ClippysRevenge.Core/UploadsEndpoint.cs",
                 })
        {
            Assert.True(LogCall.Matches(files.Single(f => f.Rel == rel).Code).Count >= 1, rel);
        }
    }

    [Fact]
    public void LinkLogMatcher_CatchesPlantedViolations()
    {
        Assert.Single(LinkLogHits("_log?.LogDebug(\"\", link.Token);", "x"));
        Assert.Single(LinkLogHits("log.LogWarning(\"\", tempPath);", "x"));
        Assert.Single(LinkLogHits("log.LogDebug(\"\", Path.GetFileName(p));", "x"));
        Assert.Single(LinkLogHits("log.LogInformation(\"\", url);", "x"));
        Assert.Single(LinkLogHits("log.LogDebug(\"\", saved.FileName);", "x"));
        Assert.Single(LinkLogHits("log.LogDebug(\"\", id);", "x"));
        Assert.Empty(LinkLogHits("_log?.LogDebug(\"\", expired, _links.Count);", "x"));
        Assert.Empty(LinkLogHits("log.LogWarning(\"\", ex.GetType().Name);", "x"));
        Assert.Empty(LinkLogHits("log.LogDebug(\"\", saved.Size, _links.OpenCount);", "x"));
        Assert.Empty(LinkLogHits("log.LogDebug(\"\", ex.Reason);", "x"));
    }

    [Fact]
    public void SaveAsFile_OnlyInOutlookMailAttachments()
    {
        const string rel = "src/ClippysRevenge.App/OutlookMail.Attachments.cs";
        // Two for the links and the plain saves, one (SaveForAi) for ReadAttachmentForAi (M19.7, SPEC 26.11).
        AssertNone(Find(f => f.Code, @"\bSaveAsFile\s*\(", f => f.Rel == rel),
            "SaveAsFile( is only allowed in OutlookMail.Attachments.cs.");
        var inFile = Find(f => f.Code, @"\bSaveAsFile\s*\(", f => f.Rel != rel);
        Assert.Equal(3, inFile.Count);
    }

    [Fact]
    public void FilesRoute_MappedOnce()
    {
        const string host = "src/ClippysRevenge.Core/McpHttpHost.cs";
        const string endpoint = "src/ClippysRevenge.Core/FilesEndpoint.cs";
        var mapCalls = Find(f => f.Code, @"FilesEndpoint\s*\.\s*Map\s*\(");
        Assert.Single(mapCalls);
        Assert.StartsWith(host + ":", mapCalls[0]);

        // OneDriveMap.Map maps a cloud link to a synced file (M19.3), not an HTTP route.
        // The other route is PUT /uploads/{token} (SPEC 32.4), mapped the same way.
        var routes = Find(f => f.Code, @"(?<!FilesEndpoint|UploadsEndpoint|OneDriveMap)\s*\.\s*Map(Get|Post|Put|Patch|Delete|Methods|Fallback)?\s*\(");
        Assert.Equal(2, routes.Count);
        Assert.Single(routes, r => r.StartsWith(endpoint + ":", StringComparison.Ordinal));
        Assert.Single(routes, r => r.StartsWith("src/ClippysRevenge.Core/UploadsEndpoint.cs:", StringComparison.Ordinal));

        var literals = Scan.Value.Files
            .Where(f => f.Literals.Any(l => l[(l.IndexOf('|') + 1)..].StartsWith("/files", StringComparison.Ordinal)))
            .Select(f => f.Rel).ToList();
        Assert.All(literals, rel => Assert.True(
            rel is "src/ClippysRevenge.Core/AttachmentLinks.cs" or "src/ClippysRevenge.Core/RollingFileLogger.cs", rel));
    }

    [Fact]
    public void UploadsRoute_MappedOnce()
    {
        var mapCalls = Find(f => f.Code, @"UploadsEndpoint\s*\.\s*Map\s*\(");
        Assert.Single(mapCalls);
        Assert.StartsWith("src/ClippysRevenge.Core/McpHttpHost.cs:", mapCalls[0]);
        var literals = Scan.Value.Files
            .Where(f => f.Literals.Any(l => l[(l.IndexOf('|') + 1)..].StartsWith("/uploads", StringComparison.Ordinal)))
            .Select(f => f.Rel).ToList();
        Assert.All(literals, rel => Assert.True(
            rel is "src/ClippysRevenge.Core/UploadLinks.cs" or "src/ClippysRevenge.Core/RollingFileLogger.cs", rel));
    }

    [Fact]
    public void UploadLinkTool_Registered()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/AttachmentTools.cs");
        Assert.Contains("Name = \"upload_link\", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false", f.WithStrings);
        Assert.Contains("[Description(UploadTexts.ToolDescription)]", f.WithStrings);
    }

    [Fact]
    public void Program_WiresUploads()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Program.cs");
        Assert.Contains("Uploads = uploadLinks", f.Code);
        Assert.Contains("uploads.Clear()", f.Code);
        Assert.Contains("uploadLinks.Dispose()", f.Code);
        Assert.Contains("uploadLinks.CleanUpOldUploads()", f.Code);
    }

    [Fact]
    public void AttachmentLinkTool_Registered()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/AttachmentTools.cs");
        Assert.Contains("Name = \"attachment_link\", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false", f.WithStrings);
        Assert.Contains("[Description(LinkTexts.ToolDescription)]", f.WithStrings);
        var start = f.Code.IndexOf("AttachmentLink(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = f.Code.IndexOf("=>", start, StringComparison.Ordinal);
        Assert.True(end > start);
        Assert.DoesNotContain("save_dir", f.WithStrings[f.WithStrings.IndexOf("AttachmentLink(", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void PrivateFolder_StaysSmall()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/PrivateFolder.cs");
        Assert.Matches(@"SetAccessRuleProtection\s*\(\s*isProtected:\s*true", f.Code);
        Assert.Matches(@"\bLinkTarget\b", f.Code);
        Assert.DoesNotMatch(@"\bProcess\b|\bDelete\s*\(|\bMove\s*\(|\bLog\w*\s*\(", f.Code);
        Assert.DoesNotContain(f.Literals, l => l.Contains("icacls", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Program_CleansLinksBeforeTheHostStarts()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Program.cs");
        var clean = f.Code.IndexOf("attachmentLinks.CleanUpAtStart(", StringComparison.Ordinal);
        var start = f.Code.IndexOf("StartHostAsync(host", StringComparison.Ordinal);
        Assert.True(clean >= 0, "CleanUpAtStart missing");
        Assert.True(start > clean, "CleanUpAtStart must run before StartHostAsync(host");
        Assert.Contains("Links = attachmentLinks", f.Code);
        Assert.Contains("links.Clear()", f.Code);
        Assert.Contains("attachmentLinks.Dispose()", f.Code);
    }

    // ---- Attachment text for AI drafts (M19.7, SPEC 26.11) ----

    private const string AttachmentsAppFile = "src/ClippysRevenge.App/OutlookMail.Attachments.cs";
    private const string AttachmentsForbiddenCall = @"\.\s*(Save|Display|Send|Move|MoveTo|Copy)\s*\(";
    private const string AttachmentsForbiddenDelete = @"(?<!File\s*\.\s*)\b(Delete|PermanentDelete)\s*\(";
    private const string IndexNetworkProcessRegex =
        @"\b(UpsertBatch|SetThreadMeta|UpsertDecision|AddAiCall|RecordAiDraft|MailboxIndexes|HttpClient|HttpWebRequest|WebRequest|WebClient|Process|ProcessStartInfo|UseShellExecute)\b";
    private const string ReadLogArgBad =
        @"\b(path|Path|tempPath|FileName|fileName|filename|Name|name|DisplayName|url|Url|Uri|uri|MountPoint|UrlPrefix|Folder|folder|link|Link|EntryId|entryId|id|Subject|subject|Body|body|text|Text|Message)\b";
    private const string RegistryWriteRegex =
        @"\b(CreateSubKey|SetValue|DeleteValue|DeleteSubKey|DeleteSubKeyTree|SetAccessControl)\b|writable\s*:\s*true|RegistryKeyPermissionCheck\s*\.\s*ReadWriteSubTree";

    /// <summary>Violations of the SPEC 26.11 rules for OutlookMail.Attachments.cs; empty when it complies.</summary>
    internal static List<string> AttachmentsFileViolations(string code)
    {
        var v = new List<string>();
        foreach (Match m in Regex.Matches(code, @"\.\s*Close\s*\("))
        {
            if (!Regex.IsMatch(code[(m.Index + m.Length)..], @"\A\s*Outlook\s*\.\s*OlInspectorClose\s*\.\s*olDiscard\s*\)"))
                v.Add($"line {LineOf(code, m.Index)}: Close must be Close(Outlook.OlInspectorClose.olDiscard)");
        }
        foreach (Match m in Regex.Matches(code, AttachmentsForbiddenCall))
            v.Add($"line {LineOf(code, m.Index)}: {m.Value.Trim()}");
        foreach (Match m in Regex.Matches(code, AttachmentsForbiddenDelete))
            v.Add($"line {LineOf(code, m.Index)}: {m.Value.Trim()}");
        foreach (Match m in LogCall.Matches(code))
            v.Add($"line {LineOf(code, m.Index)}: log call");
        return v;
    }

    internal static bool IsAttachmentReadFile(string rel)
    {
        var name = Path.GetFileName(rel);
        return name.StartsWith("AttachmentText", StringComparison.Ordinal)
            || name.StartsWith("OneDrive", StringComparison.Ordinal)
            || name.StartsWith("DraftAttachments", StringComparison.Ordinal)
            || name is "OutlookAttachmentSource.cs" or "AiFiles.cs";
    }

    /// <summary>Log calls whose arguments (up to ';', GetType().Name removed) name a path, name, url, id or text.</summary>
    internal static List<string> AttachmentReadLogHits(string code, string rel)
    {
        var hits = new List<string>();
        foreach (Match m in LogCall.Matches(code))
        {
            var end = code.IndexOf(';', m.Index);
            var call = code[m.Index..(end < 0 ? code.Length : end)];
            call = Regex.Replace(call, @"GetType\(\)\s*\.\s*Name", "");
            if (Regex.IsMatch(call, ReadLogArgBad)) hits.Add($"{rel}:{LineOf(code, m.Index)}: {call.Trim()}");
        }
        return hits;
    }

    [Fact]
    public void OpenSharedItem_OnlyOnceInOutlookMailAttachments()
    {
        var hits = Find(f => f.Code, @"\bOpenSharedItem\s*\(");
        Assert.True(hits.Count == 1 && hits[0].StartsWith(AttachmentsAppFile + ":", StringComparison.Ordinal),
            "OpenSharedItem( is allowed once, in OutlookMail.Attachments.cs. Found:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void AttachmentsFile_OnlyReads()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == AttachmentsAppFile);
        var v = AttachmentsFileViolations(f.Code);
        Assert.True(v.Count == 0, string.Join(Environment.NewLine, v));
        Assert.Contains("Close(Outlook.OlInspectorClose.olDiscard)", f.Code);
    }

    [Theory]
    [InlineData("mi.Close(Outlook.OlInspectorClose.olSave);")]
    [InlineData("mi.Close(0);")]
    [InlineData("mi.Save();")]
    [InlineData("mi.Copy();")]
    [InlineData("mi.Delete();")]
    [InlineData("mi . Move (f);")]
    [InlineData("_log?.LogDebug(\"\", 1);")]
    public void AttachmentsFileMatcher_CatchesPlantedViolations(string code) =>
        Assert.NotEmpty(AttachmentsFileViolations(code));

    [Fact]
    public void AttachmentsFileMatcher_AcceptsTheCompliantShape() =>
        Assert.Empty(AttachmentsFileViolations(
            "mi.Close(Outlook.OlInspectorClose.olDiscard); File.Delete(p); files.Discard(p); att.SaveAsFile(p); DeleteQuietly(p);"));

    [Fact]
    public void AttachmentReadFiles_NoIndexWritesNoNetworkNoProcess()
    {
        var files = Scan.Value.Files.Where(f => IsAttachmentReadFile(f.Rel)).ToList();
        foreach (var rel in new[]
        {
            "src/ClippysRevenge.Core/AttachmentText.cs", "src/ClippysRevenge.Core/OneDriveMap.cs",
            "src/ClippysRevenge.Core/OneDriveScopes.cs", "src/ClippysRevenge.Core/OneDriveLinks.cs",
            "src/ClippysRevenge.Core/DraftAttachments.cs", "src/ClippysRevenge.Core/DraftAttachments.Com.cs",
            "src/ClippysRevenge.Core/AiFiles.cs", "src/ClippysRevenge.App/OutlookAttachmentSource.cs",
            "src/ClippysRevenge.App/OneDriveRegistry.cs",
        })
            Assert.Contains(files, f => f.Rel == rel);

        var re = new Regex(IndexNetworkProcessRegex);
        var hits = files.SelectMany(f => re.Matches(f.Code).Select(m => $"{f.Rel}:{LineOf(f.Code, m.Index)}: {m.Value}")).ToList();
        AssertNone(hits, "Attachment read files must not write the index, use the network or start a process.");
        AssertNone(files.Where(f => Path.GetFileName(f.Rel).StartsWith("DraftAttachments", StringComparison.Ordinal)
                && Regex.IsMatch(f.Code, @"\bEmailIndex\b")).Select(f => f.Rel).ToList(),
            "DraftAttachments*.cs never reference EmailIndex.");

        Assert.Matches(IndexNetworkProcessRegex, "new HttpClient()");
        Assert.Matches(IndexNetworkProcessRegex, "Process.Start(x)");
        Assert.Matches(IndexNetworkProcessRegex, "ix.UpsertDecision(d)");
        Assert.Matches(IndexNetworkProcessRegex, "MailboxIndexes m");
    }

    [Fact]
    public void AttachmentReadFiles_LogNoNamesPathsOrText()
    {
        var files = Scan.Value.Files.Where(f => IsAttachmentReadFile(f.Rel)).ToList();
        AssertNone(files.SelectMany(f => AttachmentReadLogHits(f.Code, f.Rel)).ToList(),
            "Attachment read files must not log a path, name, URL, entry id, subject, body or text.");

        foreach (var planted in new[]
        {
            "_logger?.LogWarning(\"\", item.Name);", "log.LogDebug(\"\", local.Path);", "log.LogDebug(\"\", link.Url);",
            "log.LogDebug(\"\", text);", "log.LogWarning(\"\", ex.Message);", "log.LogDebug(\"\", root.MountPoint);",
            "log.LogDebug(\"\", p.EntryId);",
        })
            Assert.Single(AttachmentReadLogHits(planted, "x"));
        foreach (var fine in new[]
        {
            "_logger?.LogWarning(\"\", e.GetType().Name);",
            "_log?.LogDebug(\"\", c.Read, c.Truncated, c.Chars, c.ElapsedMs);",
            "_logger?.LogWarning(\"\", errorType);", "log.LogDebug(\"\", count);",
        })
            Assert.Empty(AttachmentReadLogHits(fine, "x"));
    }

    [Fact]
    public void OneDriveRegistry_ReadOnly()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/OneDriveRegistry.cs");
        Assert.Contains("OpenSubKey(", f.Code);
        Assert.DoesNotMatch(RegistryWriteRegex, f.Code);
        Assert.Matches(RegistryWriteRegex, "k.SetValue(\"a\", 1)");
        Assert.Matches(RegistryWriteRegex, "OpenSubKey(p, writable: true)");
    }

    [Fact]
    public void Program_WiresAttachmentReading()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Program.cs");
        var clean = f.Code.IndexOf("aiFiles.CleanUpAtStart(", StringComparison.Ordinal);
        var worker = f.Code.IndexOf("new DraftWorker(", StringComparison.Ordinal);
        Assert.True(clean >= 0 && worker > clean, "aiFiles.CleanUpAtStart( must come before new DraftWorker(");
        foreach (var s in new[] { "AiFilePaths.Default(", "new OutlookAttachmentSource(", "new DraftAttachments(", "Attachments: draftAttachments" })
            Assert.Contains(s, f.Code);
    }

    [Fact]
    public void SettingsForm_BindsReadAttachments()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Tray/SettingsForm.Ai.cs");
        Assert.Contains("AiTabTexts.ReadAttachmentsText", f.Code);
        Assert.Matches(@"AiDraft\s*\.\s*ReadAttachments\s*=", f.Code);
        Assert.Matches(@"\.Checked\s*=\s*d\s*\.\s*ReadAttachments", f.Code);
    }

    // ---- Learning from edits (M20.1, SPEC 27) ----

    private const string EditLearningFile = "src/ClippysRevenge.Core/EditLearning.cs";
    private const string EditIndexFile = "src/ClippysRevenge.Core/EmailIndex.Edits.cs";
    private const string EditWorkerFile = "src/ClippysRevenge.Core/DraftWorker.Edits.cs";

    private static readonly Regex EditsForbiddenType = new(
        @"\b(IAiMailbox|IReplyDraftWriter|IMailSource|IReconcileSource|IAttachmentSource|IFreeBusySource|IDraftModel|ComWorker)\b|Microsoft\.Office\.Interop");

    private static readonly Regex EditsLogStatement = new(@"\bLog(Debug|Information|Warning|Error|Trace|Critical)\s*\(");
    private static readonly Regex EditsLogBad = new(@"Text|Body|Html|Imid|InReplyTo|EntryId", RegexOptions.IgnoreCase);

    /// <summary>Log statements (up to their ");") whose arguments, with string literals removed, name a text or an id.</summary>
    internal static List<string> EditLogHits(string code, string rel)
    {
        var hits = new List<string>();
        foreach (Match m in EditsLogStatement.Matches(code))
        {
            var end = code.IndexOf(");", m.Index, StringComparison.Ordinal);
            var call = code[m.Index..(end < 0 ? code.Length : end)];
            if (EditsLogBad.IsMatch(call)) hits.Add($"{rel}:{LineOf(code, m.Index)}: {call.Trim()}");
        }
        return hits;
    }

    [Fact]
    public void EditLearning_IsIndexOnly()
    {
        foreach (var rel in new[] { EditLearningFile, EditIndexFile })
        {
            var f = Scan.Value.Files.Single(x => x.Rel == rel);
            Assert.DoesNotMatch(EditsForbiddenType, f.Code);
        }
        Assert.Matches(EditsForbiddenType, "private readonly IAiMailbox _m;");
        Assert.Matches(EditsForbiddenType, "using Microsoft.Office.Interop.Outlook;");
        Assert.Matches(EditsForbiddenType, "ComWorker w;");

        var ctors = typeof(EditLearning).GetConstructors();
        Assert.NotEmpty(ctors);
        foreach (var p in ctors.SelectMany(c => c.GetParameters()))
            Assert.False(p.ParameterType.IsInterface && p.ParameterType != typeof(Microsoft.Extensions.Logging.ILogger),
                "EditLearning must not take a COM-side interface: " + p.ParameterType.Name);
    }

    // ---- Learning from edits, style prompt (M20.2, SPEC 27.6) ----

    [Fact]
    public void SettingsForm_BindsLearnFromEdits()
    {
        var f = Scan.Value.Files.Single(x => x.Rel == "src/ClippysRevenge.App/Tray/SettingsForm.Ai.cs");
        Assert.Contains("AiTabTexts.LearnFromEditsText", f.Code);
        Assert.Matches(@"AiDraft\s*\.\s*LearnFromEdits\s*=", f.Code);
        Assert.Matches(@"\.Checked\s*=\s*d\s*\.\s*LearnFromEdits", f.Code);
    }

    private static readonly string[] StyleEditsBadTokens = ["DraftText", "SentText", "Pairs[", "EditsBlock", "UserPrompt"];

    /// <summary>Log statements (up to their ");", string literals removed) that name an edit text or the prompt.</summary>
    internal static List<string> StyleEditLogHits(string code, string rel)
    {
        var hits = new List<string>();
        foreach (Match m in EditsLogStatement.Matches(code))
        {
            var end = code.IndexOf(");", m.Index, StringComparison.Ordinal);
            var call = code[m.Index..(end < 0 ? code.Length : end)];
            if (StyleEditsBadTokens.Any(t => call.Contains(t, StringComparison.Ordinal)))
                hits.Add($"{rel}:{LineOf(code, m.Index)}: {call.Trim()}");
        }
        return hits;
    }

    [Fact]
    public void StyleEdits_LogNoTexts()
    {
        const string rel = "src/ClippysRevenge.Core/StyleSkill.cs";
        var f = Scan.Value.Files.Single(x => x.Rel == rel);
        AssertNone(StyleEditLogHits(f.Code, rel), "Log statements in StyleSkill.cs must not take an edit text or the prompt.");
        Assert.Single(StyleEditLogHits(Strip("_logger?.LogDebug(\"x {T}\", edits.Pairs[0].DraftText);", true, null), "x"));
        Assert.Single(StyleEditLogHits(Strip("_logger?.LogDebug(\"x {T}\", StylePrompt.EditsBlock(e));", true, null), "x"));
        Assert.Empty(StyleEditLogHits(Strip("_logger?.LogDebug(\"x {A}\", e.Pairs.Count);", true, null), "x"));
    }

    [Fact]
    public void EditFiles_LogNoTexts()
    {
        var hits = new List<string>();
        foreach (var rel in new[] { EditLearningFile, EditIndexFile, EditWorkerFile })
        {
            var f = Scan.Value.Files.Single(x => x.Rel == rel);
            hits.AddRange(EditLogHits(f.Code, rel));
        }
        AssertNone(hits, "Log statements in the edit-learning files must not take a text, body, imid or entry id.");
        Assert.Single(EditLogHits("_log?.LogWarning(\"x {T}\", sentText);", "x"));
        Assert.Single(EditLogHits("_log?.LogDebug(\"x\", row.InReplyTo);", "x"));
        Assert.Single(EditLogHits("_log?.LogWarning(\"x\", made.EntryId);", "x"));
        Assert.Empty(EditLogHits("_log?.LogWarning(\"x {Type}\", ex.GetType().Name);", "x"));
    }
}
