namespace ClippysRevenge.Core.Tests;

/// <summary>M23.7: the system prompt split into a stable (cacheable) part and a per-email tail (SPEC 29.7).</summary>
public class DraftPromptCacheTests
{
    public static TheoryData<bool, bool, bool, bool, bool> Combinations()
    {
        var d = new TheoryData<bool, bool, bool, bool, bool>();
        foreach (var facts in new[] { false, true })
            for (var i = 0; i < 16; i++)
                d.Add((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, facts);
        return d;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Parts_full_equals_prompt_and_stable_ends_with_style(bool related, bool attachments, bool manual, bool meeting, bool facts)
    {
        var parts = DraftPrompt.SystemParts("Ann", "a@x.org", manual, "S", meeting, facts ? "F1" : null, related, false, attachments);
        Assert.Equal(DraftPrompt.SystemPrompt("Ann", "a@x.org", manual, "S", meeting, facts ? "F1" : null, related, false, attachments), parts.Full);
        Assert.EndsWith("</writing_style>", parts.Stable);
        Assert.Equal(!(related || attachments || manual), parts.Tail.Length == 0);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void Without_tail_notes_the_prompt_is_the_pre_M23_text(bool meeting, bool reason, bool facts)
    {
        var sb = new System.Text.StringBuilder(DraftPrompt.SystemTemplate.Replace("{name}", "Ann").Replace("{smtp}", "a@x.org"));
        if (meeting) sb.Append("\n\n").Append(DraftPrompt.MeetingNote.Replace("{name}", "Ann"));
        if (reason) sb.Append("\n\n").Append(DraftPrompt.ReasonNote.Replace("{name}", "Ann"));
        if (facts) sb.Append("\n\n").Append(DraftPrompt.FactsIntro.Replace("{name}", "Ann")).Append("\n\n<about_me>\nF1\n</about_me>");
        sb.Append("\n\n<writing_style>\nS\n</writing_style>");
        Assert.Equal(sb.ToString(), DraftPrompt.SystemPrompt("Ann", "a@x.org", false, "S", meeting, facts ? "F1" : null, false, reason, false));
    }

    [Fact]
    public void Tail_order_is_related_attachments_manual()
    {
        var parts = DraftPrompt.SystemParts("Ann", "a@x.org", true, "S", related: true, attachments: true);
        Assert.Equal("\n\n" + DraftPrompt.RelatedNote.Replace("{name}", "Ann") + "\n\n" + DraftPrompt.AttachmentsNote
            + "\n\n" + DraftPrompt.ManualNote.Replace("{name}", "Ann"), parts.Tail);
    }

    [Fact]
    public void Stable_is_the_same_for_emails_that_differ_only_in_tail_notes()
    {
        var a = DraftPrompt.SystemParts("Ann", "a@x.org", false, "S", true, "F1");
        var b = DraftPrompt.SystemParts("Ann", "a@x.org", true, "S", true, "F1", related: true, attachments: true);
        Assert.Equal(a.Stable, b.Stable);
        Assert.NotEqual(a.Tail, b.Tail);
    }

    [Fact]
    public void Revisit_parts_never_have_the_manual_note()
    {
        var plain = DraftPrompt.RevisitSystemParts("Ann", "a@x.org", "S", true, "F1");
        Assert.Equal("", plain.Tail);
        Assert.EndsWith("</writing_style>", plain.Stable);
        var rel = DraftPrompt.RevisitSystemParts("Ann", "a@x.org", "S", true, "F1", related: true);
        Assert.Equal("\n\n" + DraftPrompt.RelatedNote.Replace("{name}", "Ann"), rel.Tail);
        Assert.DoesNotContain(DraftPrompt.ManualNote.Replace("{name}", "Ann"), rel.Full);
        Assert.Equal(DraftPrompt.RevisitSystemPrompt("Ann", "a@x.org", "S", true, "F1", true), rel.Full);
    }

    [Fact]
    public void Null_style_guide_throws()
    {
        Assert.Throws<ArgumentNullException>(() => DraftPrompt.SystemParts("Ann", "a@x.org", false, null!));
        Assert.Throws<ArgumentNullException>(() => DraftPrompt.RevisitSystemParts("Ann", "a@x.org", null!));
    }
}
