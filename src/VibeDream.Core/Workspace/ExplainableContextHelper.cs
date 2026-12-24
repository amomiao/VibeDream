using System.Text;
using VibeDream.Core.IR;

namespace VibeDream.Core.Workspace;

/// <summary> AI 自解释上下文导出门面：让右侧 Agent 与 CLI 秒级看懂画布拓扑、模组与 ConfigIR 模块 </summary>
public static class ExplainableContextHelper {
    public static string BuildGraphSummary(VibeProjectManifest manifest, CanvasGraphIR graph) {
        StringBuilder sb = new();
        sb.AppendLine($"# VibeDream 工作台: {manifest.Title} ({manifest.ProjectId})");
        sb.AppendLine($"- 已启用模组: {string.Join(", ", manifest.EnabledMods)}");
        sb.AppendLine($"- 节点数: {graph.Nodes.Count} | 连线数: {graph.Edges.Count}");
        sb.AppendLine();
        sb.AppendLine("## 节点清单");
        foreach (CanvasNodeIR node in graph.Nodes) {
            sb.AppendLine("- " + node.BuildExplainablePrompt());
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
}
