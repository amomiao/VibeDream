using System.Diagnostics;
using System.Globalization;
using VibeDream.Core.IR;

namespace VibeDream.Core.Execution;

/// <summary> 单步行为树/状态机轨迹记录 </summary>
public sealed class BehaviorTraceStep {
    public string NodeId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public BTControlKind ControlKind { get; set; }
    public BTExecutionState ResultState { get; set; }
    public EdgeBranchKind TakenBranch { get; set; }
    public string Detail { get; set; } = string.Empty;
}

/// <summary>
/// 完整 Momos.BehaviorTree 14 类行为树执行引擎：
/// - 组合节点 (5): Sequence / Selector / ReactiveSequence / ReactiveSelector / Parallel
/// - 修饰节点 (6): Inverter / Succeeder / Failer / Repeater / Cooldown / Timeout
/// - 叶子节点 (3): Condition / Action / SubTree（向下兼容 State 与 True/False 分支路由）
/// </summary>
public sealed class BehaviorTreeRunner {
    public const int MaxExecutionSteps = 64;

    public List<BehaviorTraceStep> RunFromNode(
        CanvasGraphIR graph,
        string startNodeId,
        Func<string, CanvasGraphIR?>? subTreeResolver = null) {
        List<BehaviorTraceStep> trace = new();
        Dictionary<string, CanvasNodeIR> nodeMap = graph.Nodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        if (!nodeMap.ContainsKey(startNodeId)) {
            return trace;
        }

        int stepCounter = 0;
        HashSet<string> activeStack = new(StringComparer.Ordinal);
        HashSet<string> activeSubTrees = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(graph.GraphId)) {
            activeSubTrees.Add(graph.GraphId);
        }
        EvaluateRecursive(graph, nodeMap, startNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
        return trace;
    }

    private BTExecutionState EvaluateRecursive(
        CanvasGraphIR graph,
        Dictionary<string, CanvasNodeIR> nodeMap,
        string nodeId,
        List<BehaviorTraceStep> trace,
        HashSet<string> activeStack,
        HashSet<string> activeSubTrees,
        Func<string, CanvasGraphIR?>? subTreeResolver,
        ref int stepCounter) {
        if (stepCounter >= MaxExecutionSteps) {
            return BTExecutionState.Aborted;
        }

        if (!nodeMap.TryGetValue(nodeId, out CanvasNodeIR? node)) {
            return BTExecutionState.Failure;
        }

        if (!activeStack.Add(nodeId)) {
            RecordStep(node, node.Behavior?.ControlKind ?? BTControlKind.Action, BTExecutionState.Aborted, "检测到成环引用，中止当前分支", trace);
            return BTExecutionState.Aborted;
        }

        try {
            stepCounter++;
            List<CanvasEdgeIR> outEdges = GetOrderedOutgoingEdges(graph, nodeMap, node.NodeId);

            if (node.PrimitiveKind == NodePrimitiveKind.HumanGateContainer) {
                BTExecutionState gateState = PipelineDagRunner.EvaluateHumanGate(graph, node);
                string gateDetail = gateState switch {
                    BTExecutionState.Success => $"HumanGate ({node.HumanGate?.GateMode}) 放行 => Success",
                    BTExecutionState.Running => "HumanGate 挂起等待人工审批 => Running",
                    _ => $"HumanGate 已打回 ({node.HumanGate?.HumanFeedback}) => Failure"
                };
                RecordStep(node, BTControlKind.Condition, gateState, gateDetail, trace);
                if (gateState is BTExecutionState.Success or BTExecutionState.Failure) {
                    EdgeBranchKind taken = gateState == BTExecutionState.Success ? EdgeBranchKind.TrueBranch : EdgeBranchKind.FalseBranch;
                    CanvasEdgeIR? next = outEdges.FirstOrDefault(e =>
                        e.BranchKind == taken || (taken == EdgeBranchKind.TrueBranch && e.BranchKind == EdgeBranchKind.Default));
                    if (next != null) {
                        EvaluateRecursive(graph, nodeMap, next.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                    }
                }
                return gateState;
            }

            BehaviorSpecIR spec = node.Behavior ?? new BehaviorSpecIR();

            BTExecutionState state;
            string detail;

            switch (spec.ControlKind) {
                // ---------------- 组合节点 (Composite) ----------------
                case BTControlKind.Sequence:
                case BTControlKind.ReactiveSequence: {
                    if (outEdges.Count == 0) {
                        state = BTExecutionState.Success;
                        detail = $"{spec.ControlKind} 无子节点，默认返回 Success";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    state = BTExecutionState.Success;
                    int passed = 0;
                    foreach (CanvasEdgeIR edge in outEdges) {
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                        if (childState == BTExecutionState.Failure || childState == BTExecutionState.Aborted) {
                            state = childState;
                            break;
                        }

                        if (childState == BTExecutionState.Running) {
                            state = BTExecutionState.Running;
                            break;
                        }

                        passed++;
                    }

                    detail = $"{spec.ControlKind} 依次评估 {passed}/{outEdges.Count} 个子节点 => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Selector:
                case BTControlKind.ReactiveSelector: {
                    if (outEdges.Count == 0) {
                        state = BTExecutionState.Failure;
                        detail = $"{spec.ControlKind} 无子节点，返回 Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    state = BTExecutionState.Failure;
                    int tried = 0;
                    foreach (CanvasEdgeIR edge in outEdges) {
                        tried++;
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                        if (childState == BTExecutionState.Success || childState == BTExecutionState.Running) {
                            state = childState;
                            break;
                        }
                    }

                    detail = $"{spec.ControlKind} 尝试 {tried}/{outEdges.Count} 个分支 => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Parallel: {
                    if (outEdges.Count == 0) {
                        state = BTExecutionState.Success;
                        RecordStep(node, spec.ControlKind, state, "Parallel 无子节点 => Success", trace);
                        return state;
                    }

                    int succCount = 0;
                    int failCount = 0;
                    foreach (CanvasEdgeIR edge in outEdges) {
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                        if (childState == BTExecutionState.Success) succCount++;
                        else if (childState is BTExecutionState.Failure or BTExecutionState.Aborted) failCount++;
                    }

                    bool failed = spec.ParallelFailPolicy == BTParallelPolicy.RequireOne
                        ? failCount >= 1
                        : failCount == outEdges.Count;
                    bool succeeded = spec.ParallelSuccessPolicy == BTParallelPolicy.RequireOne
                        ? succCount >= 1
                        : succCount == outEdges.Count;

                    state = failed
                        ? BTExecutionState.Failure
                        : succeeded
                            ? BTExecutionState.Success
                            : BTExecutionState.Running;
                    detail = $"Parallel(成功={succCount}, 失败={failCount}, 策略={spec.ParallelSuccessPolicy}/{spec.ParallelFailPolicy}) => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                // ---------------- 修饰节点 (Decorator) ----------------
                case BTControlKind.Inverter: {
                    if (outEdges.Count > 0) {
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                        state = childState switch {
                            BTExecutionState.Success => BTExecutionState.Failure,
                            BTExecutionState.Failure => BTExecutionState.Success,
                            _ => childState
                        };
                        detail = $"Inverter 反转子节点({childState}) => {state}";
                    }
                    else {
                        graph.Blackboard.TryGetValue(spec.BlackboardKey, out string? actual);
                        bool matched = !EvaluateCompare(actual, spec.CompareOp, spec.CompareValue);
                        state = matched ? BTExecutionState.Success : BTExecutionState.Failure;
                        detail = $"Inverter 取反黑板 [{spec.BlackboardKey}] => {state}";
                    }

                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Succeeder: {
                    BTExecutionState childState = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter)
                        : BTExecutionState.Success;
                    state = childState == BTExecutionState.Running ? BTExecutionState.Running : BTExecutionState.Success;
                    detail = $"Succeeder 包装({childState}) => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Failer: {
                    BTExecutionState childState = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter)
                        : BTExecutionState.Failure;
                    state = childState == BTExecutionState.Running ? BTExecutionState.Running : BTExecutionState.Failure;
                    detail = $"Failer 包装({childState}) => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Repeater: {
                    int maxLoops = Math.Clamp(spec.RepeatCount > 0 ? spec.RepeatCount : 1, 1, Math.Max(1, Math.Min(spec.MaxStepsPerTick, 16)));
                    if (outEdges.Count == 0) {
                        state = BTExecutionState.Success;
                        RecordStep(node, spec.ControlKind, state, $"Repeater({maxLoops}次) 无子节点 => Success", trace);
                        return state;
                    }

                    state = BTExecutionState.Success;
                    int executed = 0;
                    for (int i = 0; i < maxLoops && stepCounter < MaxExecutionSteps; i++) {
                        executed++;
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                        if (childState is BTExecutionState.Failure or BTExecutionState.Aborted) {
                            state = childState;
                            break;
                        }
                    }

                    detail = $"Repeater 循环执行 {executed}/{maxLoops} 次 => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Cooldown: {
                    string cdKey = $"_bt_cd_{node.NodeId}";
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    long cdMs = (long)Math.Max(0, spec.DurationSec * 1000.0);
                    if (graph.Blackboard.TryGetValue(cdKey, out string? lastRaw)
                        && long.TryParse(lastRaw, out long lastMs)
                        && nowMs - lastMs < cdMs) {
                        state = BTExecutionState.Failure;
                        detail = $"Cooldown 冷却中（剩余 {((cdMs - (nowMs - lastMs)) / 1000.0):0.1}s）=> Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    state = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter)
                        : BTExecutionState.Success;
                    if (state == BTExecutionState.Success) {
                        graph.Blackboard[cdKey] = nowMs.ToString(CultureInfo.InvariantCulture);
                    }

                    detail = $"Cooldown({spec.DurationSec:0.##}s) 放行 => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Timeout: {
                    if (spec.DurationSec <= 0) {
                        state = BTExecutionState.Failure;
                        detail = "Timeout 时限 <= 0，直接超时 Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    string toKey = $"_bt_to_{node.NodeId}";
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    long limitMs = (long)Math.Ceiling(spec.DurationSec * 1000.0);
                    if (graph.Blackboard.TryGetValue(toKey, out string? startRaw)
                        && long.TryParse(startRaw, out long startMs)
                        && nowMs - startMs >= limitMs) {
                        graph.Blackboard.Remove(toKey);
                        state = BTExecutionState.Failure;
                        detail = $"Timeout({spec.DurationSec:0.###}s) 已超时 ({nowMs - startMs}ms >= {limitMs}ms) => Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    if (!graph.Blackboard.ContainsKey(toKey)) {
                        graph.Blackboard[toKey] = nowMs.ToString(CultureInfo.InvariantCulture);
                    }

                    Stopwatch sw = Stopwatch.StartNew();
                    state = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter)
                        : BTExecutionState.Success;
                    sw.Stop();

                    if (sw.Elapsed.TotalSeconds > spec.DurationSec) {
                        graph.Blackboard.Remove(toKey);
                        state = BTExecutionState.Failure;
                        detail = $"Timeout({spec.DurationSec:0.###}s) 执行耗时 {sw.Elapsed.TotalSeconds:0.###}s 超时 => Failure";
                    }
                    else {
                        if (state != BTExecutionState.Running) {
                            graph.Blackboard.Remove(toKey);
                        }
                        detail = $"Timeout({spec.DurationSec:0.###}s) 内完成 ({sw.Elapsed.TotalMilliseconds:0.#}ms) => {state}";
                    }
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                // ---------------- 叶子节点 (Leaf) ----------------
                case BTControlKind.Condition: {
                    graph.Blackboard.TryGetValue(spec.BlackboardKey, out string? actual);
                    bool matched = EvaluateCompare(actual, spec.CompareOp, spec.CompareValue);
                    state = matched ? BTExecutionState.Success : BTExecutionState.Failure;
                    string opTag = string.IsNullOrWhiteSpace(spec.OpName) ? string.Empty : $"<{spec.OpName}> ";
                    detail = $"条件 {opTag}[{spec.BlackboardKey} {spec.CompareOp} {spec.CompareValue}] 实测='{actual ?? "<null>"}' => {(matched ? "True" : "False")}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);

                    // 兼容显式 TrueBranch / FalseBranch 路由连线
                    EdgeBranchKind takenBranch = matched ? EdgeBranchKind.TrueBranch : EdgeBranchKind.FalseBranch;
                    CanvasEdgeIR? branchEdge = outEdges.FirstOrDefault(e =>
                        e.BranchKind == takenBranch
                        || (takenBranch == EdgeBranchKind.TrueBranch && e.BranchKind == EdgeBranchKind.Default));
                    if (branchEdge != null) {
                        EvaluateRecursive(graph, nodeMap, branchEdge.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                    }

                    return state;
                }

                case BTControlKind.SubTree: {
                    if (string.IsNullOrWhiteSpace(spec.SubTreeId)) {
                        state = BTExecutionState.Failure;
                        detail = "SubTree 未配置目标子画布 SubTreeId => Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    if (!activeSubTrees.Add(spec.SubTreeId)) {
                        state = BTExecutionState.Failure;
                        detail = $"SubTree 检测到循环引用 [{spec.SubTreeId}] => Failure";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }

                    try {
                        CanvasGraphIR? subGraph = subTreeResolver?.Invoke(spec.SubTreeId);
                        if (subGraph == null) {
                            state = BTExecutionState.Failure;
                            detail = $"SubTree 未找到目标子画布 [{spec.SubTreeId}] => Failure";
                            RecordStep(node, spec.ControlKind, state, detail, trace);
                            return state;
                        }

                        CanvasNodeIR? entryNode = subGraph.Nodes.FirstOrDefault(n => n.PrimitiveKind == NodePrimitiveKind.BehaviorContainer);
                        if (entryNode == null) {
                            state = BTExecutionState.Failure;
                            detail = $"SubTree 目标子画布 [{spec.SubTreeId}] 不含可执行行为节点 => Failure";
                            RecordStep(node, spec.ControlKind, state, detail, trace);
                            return state;
                        }

                        // 共享主图黑板，递归求值子树
                        subGraph.Blackboard = graph.Blackboard;
                        Dictionary<string, CanvasNodeIR> subMap = subGraph.Nodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
                        state = EvaluateRecursive(subGraph, subMap, entryNode.NodeId, trace, new HashSet<string>(StringComparer.Ordinal), activeSubTrees, subTreeResolver, ref stepCounter);
                        detail = $"SubTree [{spec.SubTreeId}] 执行完成 => {state}";
                        RecordStep(node, spec.ControlKind, state, detail, trace);
                        return state;
                    }
                    finally {
                        activeSubTrees.Remove(spec.SubTreeId);
                    }
                }

                case BTControlKind.Action:
                case BTControlKind.State:
                default: {
                    if (!string.IsNullOrWhiteSpace(spec.WriteBlackboardKey)) {
                        graph.Blackboard[spec.WriteBlackboardKey] = spec.WriteBlackboardValue ?? string.Empty;
                        detail = $"动作写入黑板 {spec.WriteBlackboardKey} = '{spec.WriteBlackboardValue}'";
                    }
                    else if (!string.IsNullOrWhiteSpace(spec.OpName)) {
                        detail = $"动作操作 '{spec.OpName}' 执行完成";
                    }
                    else {
                        detail = $"状态/动作节点 '{node.Title}' 执行完成";
                    }

                    state = BTExecutionState.Success;
                    RecordStep(node, spec.ControlKind, state, detail, trace);

                    // 若为状态机链式连线，允许继续沿 True/Default 边推进
                    CanvasEdgeIR? nextEdge = outEdges.FirstOrDefault(e =>
                        e.BranchKind == EdgeBranchKind.TrueBranch || e.BranchKind == EdgeBranchKind.Default);
                    if (nextEdge != null) {
                        EvaluateRecursive(graph, nodeMap, nextEdge.TargetNodeId, trace, activeStack, activeSubTrees, subTreeResolver, ref stepCounter);
                    }

                    return state;
                }
            }
        }
        finally {
            activeStack.Remove(nodeId);
        }
    }

    private static List<CanvasEdgeIR> GetOrderedOutgoingEdges(
        CanvasGraphIR graph,
        Dictionary<string, CanvasNodeIR> nodeMap,
        string sourceNodeId) {
        return graph.Edges
            .Where(e => string.Equals(e.SourceNodeId, sourceNodeId, StringComparison.Ordinal))
            .OrderBy(e => nodeMap.TryGetValue(e.TargetNodeId, out CanvasNodeIR? target) ? target.Y : 0)
            .ThenBy(e => nodeMap.TryGetValue(e.TargetNodeId, out CanvasNodeIR? target) ? target.X : 0)
            .ToList();
    }

    private static void RecordStep(
        CanvasNodeIR node,
        BTControlKind kind,
        BTExecutionState state,
        string detail,
        List<BehaviorTraceStep> trace) {
        node.ExecutionState = state;
        node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        trace.Add(new BehaviorTraceStep {
            NodeId = node.NodeId,
            Title = node.Title,
            ControlKind = kind,
            ResultState = state,
            TakenBranch = state == BTExecutionState.Success ? EdgeBranchKind.TrueBranch : EdgeBranchKind.FalseBranch,
            Detail = detail
        });
    }

    public static bool EvaluateCompare(string? actual, string op, string expected) {
        string lhs = actual ?? string.Empty;
        string rhs = expected ?? string.Empty;

        string normalizedOp = (op ?? "eq").Trim().ToLowerInvariant();
        switch (normalizedOp) {
            case "truthy":
                return !string.IsNullOrWhiteSpace(lhs)
                    && !string.Equals(lhs, "false", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(lhs, "0", StringComparison.OrdinalIgnoreCase);
            case "eq":
                return string.Equals(lhs, rhs, StringComparison.OrdinalIgnoreCase);
            case "ne":
                return !string.Equals(lhs, rhs, StringComparison.OrdinalIgnoreCase);
            case "contains":
                return lhs.Contains(rhs, StringComparison.OrdinalIgnoreCase);
            case "gt":
            case "ge":
            case "lt":
            case "le": {
                if (!double.TryParse(lhs, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
                    || !double.TryParse(rhs, NumberStyles.Float, CultureInfo.InvariantCulture, out double b)) {
                    return false;
                }

                return normalizedOp switch {
                    "gt" => a > b,
                    "ge" => a >= b,
                    "lt" => a < b,
                    "le" => a <= b,
                    _ => false
                };
            }
            default:
                return string.Equals(lhs, rhs, StringComparison.OrdinalIgnoreCase);
        }
    }
}
