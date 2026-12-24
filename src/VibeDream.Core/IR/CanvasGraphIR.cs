namespace VibeDream.Core.IR;

/// <summary> 画布连线 IR（支持节点级端口、模块条目级端口、执行节点小尾巴发端及 True/False 条件边） </summary>
public sealed class CanvasEdgeIR {
    public string EdgeId { get; set; } = string.Empty;
    public string SourceNodeId { get; set; } = string.Empty;

    /// <summary> 可选源槽位 ID（模块条目 SlotId、执行节点小尾巴 "__tail__"、或行为节点 "true"/"false"） </summary>
    public string? SourceSlotId { get; set; }

    public string TargetNodeId { get; set; } = string.Empty;

    /// <summary> 可选目标槽位 ID（执行节点配置槽位或模块条目 SlotId） </summary>
    public string? TargetSlotId { get; set; }

    public EdgeSemanticKind SemanticKind { get; set; } = EdgeSemanticKind.Normal;
    public EdgeBranchKind BranchKind { get; set; } = EdgeBranchKind.Default;

    /// <summary> 状态机/行为树或关联边的可读标签（例如 "血量 < 20%"） </summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary> 画布视口状态 </summary>
public sealed class GraphViewportIR {
    public double X { get; set; } = 120;
    public double Y { get; set; } = 80;
    public double Zoom { get; set; } = 0.9;
}

/// <summary> 画布完整图快照 IR（前后端 IPC 与工作目录 graph.json 唯一权威结构） </summary>
public sealed class CanvasGraphIR {
    public int SchemaVersion { get; set; } = 2;
    public string GraphId { get; set; } = string.Empty;
    public GraphViewportIR Viewport { get; set; } = new();
    public List<CanvasNodeIR> Nodes { get; set; } = new();
    public List<CanvasEdgeIR> Edges { get; set; } = new();

    /// <summary> 运行时共享黑板（行为节点与执行节点均可读写） </summary>
    public Dictionary<string, string> Blackboard { get; set; } = new(StringComparer.Ordinal);
}
