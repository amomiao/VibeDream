using System.Text;
using VibeDream.Core.IR;

namespace VibeDream.Core.Workspace;

/// <summary> AI 自解释上下文导出门面：支持按视觉分组框 (core.group) 分章输出、核查清单摘要、人机审批门禁状态与子画布传送门路径 </summary>
public static class ExplainableContextHelper {
    public static string BuildGraphSummary(VibeProjectManifest manifest, CanvasGraphIR graph) {
        StringBuilder sb = new();
        sb.AppendLine($"# VibeDream 工作台: {manifest.Title} ({manifest.ProjectId})");
        sb.AppendLine($"- 已启用模组: {string.Join(", ", manifest.EnabledMods)}");
        sb.AppendLine($"- 节点数: {graph.Nodes.Count} | 连线数: {graph.Edges.Count}");

        List<CanvasPageEntry> allCanvases = WorkspaceArchiveController.FlattenCanvases(manifest.Canvases);
        Dictionary<string, CanvasPageEntry> canvasMap = allCanvases
            .GroupBy(c => c.CanvasId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        List<CanvasNodeIR> groups = graph.Nodes
            .Where(n => n.PrimitiveKind == NodePrimitiveKind.GroupContainer)
            .OrderBy(n => n.X)
            .ThenBy(n => n.Y)
            .ToList();
        List<CanvasNodeIR> regularNodes = graph.Nodes
            .Where(n => n.PrimitiveKind != NodePrimitiveKind.GroupContainer)
            .ToList();

        sb.AppendLine();
        sb.AppendLine("## 节点清单");

        if (groups.Count > 0) {
            HashSet<string> groupedIds = new(StringComparer.Ordinal);
            foreach (CanvasNodeIR grp in groups) {
                string stageSuffix = !string.IsNullOrWhiteSpace(grp.Group?.StageTag)
                    ? $" [{grp.Group!.StageTag}]"
                    : string.Empty;
                sb.AppendLine();
                sb.AppendLine($"### 阶段分组: {grp.Title}{stageSuffix} ({grp.NodeId})");
                List<CanvasNodeIR> members = regularNodes
                    .Where(n => IsNodeCenterInsideGroup(n, grp))
                    .OrderBy(n => n.X)
                    .ThenBy(n => n.Y)
                    .ToList();
                if (members.Count == 0) {
                    sb.AppendLine("- (暂无归属节点)");
                }
                else {
                    foreach (CanvasNodeIR m in members) {
                        groupedIds.Add(m.NodeId);
                        AppendNodeExplainLine(sb, m, canvasMap);
                    }
                }
            }

            List<CanvasNodeIR> ungrouped = regularNodes.Where(n => !groupedIds.Contains(n.NodeId)).ToList();
            if (ungrouped.Count > 0) {
                sb.AppendLine();
                sb.AppendLine("### 未分组节点");
                foreach (CanvasNodeIR n in ungrouped) {
                    AppendNodeExplainLine(sb, n, canvasMap);
                }
            }
        }
        else {
            foreach (CanvasNodeIR node in graph.Nodes) {
                AppendNodeExplainLine(sb, node, canvasMap);
            }
        }

        if (graph.Edges.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("## 拓扑关系");
            foreach (CanvasEdgeIR edge in graph.Edges) {
                string branchTag = edge.BranchKind == EdgeBranchKind.Default ? string.Empty : $" [{edge.BranchKind}]";
                string labelTag = string.IsNullOrWhiteSpace(edge.Label) ? string.Empty : $" \"{edge.Label}\"";
                sb.AppendLine($"- {edge.SourceNodeId} --({edge.SemanticKind}{branchTag}{labelTag})--> {edge.TargetNodeId}");
            }
        }

        if (graph.Blackboard.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("## 黑板变量 (Blackboard)");
            foreach (KeyValuePair<string, string> kvp in graph.Blackboard) {
                sb.AppendLine($"- {kvp.Key} = {kvp.Value}");
            }
        }

        return sb.ToString();
    }

    public static bool IsNodeCenterInsideGroup(CanvasNodeIR node, CanvasNodeIR group) {
        double cx = node.X + node.Width / 2.0;
        double cy = node.Y + node.Height / 2.0;
        return cx >= group.X
            && cx <= group.X + group.Width
            && cy >= group.Y
            && cy <= group.Y + group.Height;
    }

    /// <summary> 将 core.checklist 节点导出为结构化 Markdown 交付验收表 </summary>
    public static string BuildChecklistMarkdown(CanvasNodeIR node) {
        StringBuilder sb = new();
        sb.AppendLine($"# {node.Title}");
        sb.AppendLine();
        sb.AppendLine("| 编号 | 核查项 | 状态 | 备注 |");
        sb.AppendLine("| --- | --- | --- | --- |");
        List<ChecklistItemIR> items = node.Checklist ?? new List<ChecklistItemIR>();
        foreach (ChecklistItemIR item in items) {
            string statusLabel = item.Status switch {
                "verified_live" => "✅ 已实测",
                "simulated_only" => "🧪 仅模拟",
                "unverified" => "⚠️ 未验",
                "failed" => "❌ 失败",
                _ => "⬜ 待办"
            };
            string safeText = (item.Text ?? string.Empty).Replace("|", "\\|");
            string safeNote = (item.Note ?? string.Empty).Replace("|", "\\|");
            sb.AppendLine($"| `{item.Id}` | {safeText} | {statusLabel} | {safeNote} |");
        }
        return sb.ToString();
    }

    /// <summary> 将画布导出为含 Mermaid 拓扑图（含分组 subgraph）的纯净 Markdown 文档，便于回灌 MDSet 文集 </summary>
    public static string BuildMermaidDocumentMarkdown(VibeProjectManifest manifest, CanvasGraphIR graph) {
        StringBuilder sb = new();
        sb.AppendLine($"# {manifest.Title}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(manifest.Description)) {
            sb.AppendLine($"> {manifest.Description}");
            sb.AppendLine();
        }
        sb.AppendLine($"- **节点数**: {graph.Nodes.Count}");
        sb.AppendLine($"- **连线数**: {graph.Edges.Count}");
        sb.AppendLine($"- **已启用模组**: {string.Join(", ", manifest.EnabledMods)}");
        sb.AppendLine();

        // Mermaid topology diagram with group subgraphs
        sb.AppendLine("## 拓扑概览");
        sb.AppendLine();
        sb.AppendLine("```mermaid");
        sb.AppendLine("flowchart LR");

        Dictionary<string, string> idAlias = new(StringComparer.Ordinal);
        int aliasIdx = 1;
        foreach (CanvasNodeIR n in graph.Nodes) {
            idAlias[n.NodeId] = $"N{aliasIdx++}";
        }

        List<CanvasNodeIR> groups = graph.Nodes
            .Where(n => n.PrimitiveKind == NodePrimitiveKind.GroupContainer)
            .OrderBy(n => n.X)
            .ThenBy(n => n.Y)
            .ToList();
        List<CanvasNodeIR> regular = graph.Nodes
            .Where(n => n.PrimitiveKind != NodePrimitiveKind.GroupContainer)
            .ToList();

        HashSet<string> groupedIds = new(StringComparer.Ordinal);
        int gIdx = 1;
        foreach (CanvasNodeIR grp in groups) {
            string gLabel = EscapeMermaidLabel(grp.Title);
            sb.AppendLine($"  subgraph G{gIdx++}[\"{gLabel}\"]");
            List<CanvasNodeIR> members = regular.Where(n => IsNodeCenterInsideGroup(n, grp)).ToList();
            foreach (CanvasNodeIR m in members) {
                groupedIds.Add(m.NodeId);
                sb.AppendLine($"    {idAlias[m.NodeId]}[\"{EscapeMermaidLabel(m.Title)}\"]");
            }
            sb.AppendLine("  end");
        }

        foreach (CanvasNodeIR n in regular.Where(n => !groupedIds.Contains(n.NodeId))) {
            sb.AppendLine($"  {idAlias[n.NodeId]}[\"{EscapeMermaidLabel(n.Title)}\"]");
        }

        foreach (CanvasEdgeIR e in graph.Edges) {
            if (!idAlias.TryGetValue(e.SourceNodeId, out string? src) || !idAlias.TryGetValue(e.TargetNodeId, out string? dst)) {
                continue;
            }

            string arrow = e.SemanticKind switch {
                EdgeSemanticKind.Reference => "-.->",
                EdgeSemanticKind.Bidirectional => "<-->",
                _ => "-->"
            };
            if (!string.IsNullOrWhiteSpace(e.Label)) {
                sb.AppendLine($"  {src} {arrow}|\"{EscapeMermaidLabel(e.Label)}\"| {dst}");
            }
            else {
                sb.AppendLine($"  {src} {arrow} {dst}");
            }
        }

        sb.AppendLine("```");
        sb.AppendLine();

        // Detailed sections
        sb.AppendLine("## 节点详情");
        sb.AppendLine();
        foreach (CanvasNodeIR n in regular) {
            sb.AppendLine($"### {n.Title}");
            sb.AppendLine();
            sb.AppendLine($"- **ID**: `{n.NodeId}` | **类型**: `{n.PrimitiveKind}`");
            if (!string.IsNullOrWhiteSpace(n.FilePath)) {
                string slice = !string.IsNullOrWhiteSpace(n.ContentSliceAnchor) ? n.ContentSliceAnchor : string.Empty;
                sb.AppendLine($"- **文件**: `{n.FilePath}{slice}`");
            }
            if (!string.IsNullOrWhiteSpace(n.SourceRef)) {
                sb.AppendLine($"- **来源**: `{n.SourceRef}`");
            }
            if (!string.IsNullOrWhiteSpace(n.TextContent)) {
                sb.AppendLine();
                sb.AppendLine(n.TextContent.Trim());
            }
            else if (n.PrimitiveKind == NodePrimitiveKind.ChecklistContainer && n.Checklist is { Count: > 0 }) {
                sb.AppendLine();
                sb.AppendLine(BuildChecklistMarkdown(n).Trim());
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static string EscapeMermaidLabel(string raw) =>
        (raw ?? string.Empty).Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim();

    private static void AppendNodeExplainLine(
        StringBuilder sb,
        CanvasNodeIR node,
        Dictionary<string, CanvasPageEntry> canvasMap) {
        sb.Append("- ").Append(node.BuildExplainablePrompt());
        if (node.PrimitiveKind == NodePrimitiveKind.CanvasPortalContainer
            && !string.IsNullOrWhiteSpace(node.TargetCanvasId)
            && canvasMap.TryGetValue(node.TargetCanvasId, out CanvasPageEntry? target)) {
            sb.Append($" (目标画布: \"{target.Title}\" @ {target.RelativePath})");
        }
        sb.AppendLine();

        if (node.PrimitiveKind == NodePrimitiveKind.ChecklistContainer && node.Checklist is { Count: > 0 }) {
            foreach (ChecklistItemIR item in node.Checklist) {
                string noteSuffix = string.IsNullOrWhiteSpace(item.Note) ? string.Empty : $" — {item.Note}";
                sb.AppendLine($"  - [{item.Status}] ({item.Id}) {item.Text}{noteSuffix}");
            }
        }
    }
}
