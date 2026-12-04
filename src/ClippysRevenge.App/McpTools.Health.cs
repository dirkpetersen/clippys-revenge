using System.ComponentModel;
using System.Diagnostics;
using ClippysRevenge.Core;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace ClippysRevenge.App;

internal sealed partial class McpTools
{
    [McpServerTool(Name = "explain_draft_decision", ReadOnly = true, Idempotent = true)]
    [Description(DraftExplainTexts.ToolDescription)]
    public DraftExplanationDto ExplainDraftDecision(
        Optional<DraftExplain> explain,
        [Description(DraftExplainTexts.IdParameterDescription)] string id)
    {
        var sw = Stopwatch.StartNew();
        var r = explain.Required().Explain(id);
        log.LogDebug("explain_draft_decision: status {Status}, {Drafts} drafts, {Ms} ms",
            r.Status, r.Drafts.Count, sw.ElapsedMilliseconds);
        return r;
    }

    [McpServerTool(Name = "clippy_health", ReadOnly = true, Idempotent = true)]
    [Description(ClippyHealthTexts.ToolDescription)]
    public ClippyHealthDto Health(ClippyHealth health, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var r = health.Snapshot(cancellationToken);
        log.LogDebug("clippy_health: {Ms} ms", sw.ElapsedMilliseconds);
        return r;
    }
}
