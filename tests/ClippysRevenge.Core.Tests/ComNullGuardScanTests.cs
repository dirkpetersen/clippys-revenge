using System.Text.RegularExpressions;
using Xunit;

namespace ClippysRevenge.Core.Tests;

/// <summary>
/// Source scan (SPEC 29.5): Outlook can yield null from a COM collection while busy, so every element
/// taken from a collection in the App is checked for null and skipped.
/// </summary>
public class ComNullGuardScanTests
{
    private static readonly Regex ForeachHeader = new(
        @"foreach\s*\(\s*Outlook\.\w+\s+(\w+)\s+in\b[^)]*\)", RegexOptions.Compiled);

    private static readonly Regex InteropUser = new(@"(?<!\w)Outlook\.", RegexOptions.Compiled);

    private static readonly Regex Indexer = new(
        @"(?<![.<>!=\w])(?:var\s+)?(\w+)\s*=\s*(?:\(\s*Outlook\.\w+\s*\)\s*)?\w+\s*\[\s*[A-Za-z_]\w*\s*\]\s*;",
        RegexOptions.Compiled);

    /// <summary>Violations as "rel:line: text" in files that use Outlook interop. Code is comment-stripped, strings blanked.</summary>
    internal static List<string> NullGuardHits(IEnumerable<(string Rel, string Code)> files)
    {
        var hits = new List<string>();
        foreach (var (rel, code) in files)
        {
            if (!InteropUser.IsMatch(code)) continue;

            foreach (Match m in ForeachHeader.Matches(code))
            {
                var v = Regex.Escape(m.Groups[1].Value);
                var guard = new Regex(@"\G\s*\{\s*if\s*\(\s*" + v + @"\s+is\s+null\s*\)\s*continue\s*;");
                if (!guard.IsMatch(code, m.Index + m.Length)) hits.Add(Format(rel, code, m));
            }

            foreach (Match m in Indexer.Matches(code))
            {
                var v = Regex.Escape(m.Groups[1].Value);
                var guard = new Regex(@"\G\s*if\s*\(\s*" + v + @"\s+is\s+null\s*\)\s*continue\s*;");
                if (!guard.IsMatch(code, m.Index + m.Length)) hits.Add(Format(rel, code, m));
            }
        }
        return hits;
    }

    private static string Format(string rel, string code, Match m)
    {
        var line = 1;
        for (var i = 0; i < m.Index; i++) if (code[i] == '\n') line++;
        return $"{rel}:{line}: {Regex.Replace(m.Value.Trim(), @"\s+", " ")}";
    }

    private static List<string> Hits(string source)
        => NullGuardHits([("planted.cs", SafetySourceScanTests.Strip(source, blankStrings: true, lits: null))]);

    [Fact]
    public void AppSources_GuardEveryComElement()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !(Directory.Exists(Path.Combine(dir.FullName, "src")) && File.Exists(Path.Combine(dir.FullName, "SPEC.md"))))
            dir = dir.Parent;
        Assert.True(dir is not null, "Repo root not found above " + AppContext.BaseDirectory);
        var app = Path.Combine(dir!.FullName, "src", "ClippysRevenge.App");
        var files = new List<(string, string)>();
        foreach (var f in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(dir.FullName, f).Replace('\\', '/');
            if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
            files.Add((rel, SafetySourceScanTests.Strip(File.ReadAllText(f), blankStrings: true, lits: null)));
        }
        Assert.NotEmpty(files);
        var hits = NullGuardHits(files);
        Assert.True(hits.Count == 0, "Unguarded COM collection elements:\n" + string.Join("\n", hits));
    }

    private const string Foreach =
        "using Outlook = X;\nforeach (Outlook.Store store in stores)\n{\n {0} try {{ var n = store.DisplayName; }} finally {{ Marshal.ReleaseComObject(store); }}\n}}";

    private static string Foreach_(string first) => Foreach.Replace("{0}", first).Replace("{{", "{").Replace("}}", "}");

    [Fact]
    public void Planted_ForeachWithoutGuard_IsHit()
    {
        var hits = Hits(Foreach_(""));
        var hit = Assert.Single(hits);
        Assert.StartsWith("planted.cs:2:", hit);
    }

    [Fact]
    public void Planted_ForeachWithGuard_IsClean()
        => Assert.Empty(Hits(Foreach_("if (store is null) continue;")));

    [Fact]
    public void Planted_ForeachGuardOnOtherVariable_IsHit()
        => Assert.Single(Hits(Foreach_("if (other is null) continue;")));

    [Fact]
    public void Planted_ForeachGuardAfterTry_IsHit()
        => Assert.Single(Hits(
            "using Outlook = X;\nforeach (Outlook.Store store in stores)\n{\n try { if (store is null) continue; var n = store.DisplayName; } finally { Marshal.ReleaseComObject(store); }\n}"));

    [Fact]
    public void Planted_IndexerWithoutGuard_IsHit()
        => Assert.Single(Hits(
            "using Outlook = X;\nOutlook.Recipients recipients = null;\nfor (var i = 1; i <= n; i++) { var r = recipients[i]; var t = r.Type; }"));

    [Fact]
    public void Planted_IndexerCastWithGuard_IsClean()
        => Assert.Empty(Hits(
            "using Outlook = X;\nvar child = (Outlook.Folder)children[i];\nif (child is null) continue;"));

    [Fact]
    public void Planted_IndexerInFileWithoutOutlook_IsIgnored()
        => Assert.Empty(Hits("for (var i = 0; i < n; i++) { lastTool = events[i]; }"));

    [Fact]
    public void Planted_IndexerWithLiteralIndex_IsIgnored()
        => Assert.Empty(Hits("using Outlook = X;\nOutlook.Recipients recipients = null;\nvar x = arr[0];"));

    [Fact]
    public void Planted_CommentedGuard_DoesNotCount()
        => Assert.Single(Hits(
            "using Outlook = X;\nOutlook.Recipients recipients = null;\nvar r = recipients[i];\n// if (r is null) continue;\nvar t = r.Type;"));
}
