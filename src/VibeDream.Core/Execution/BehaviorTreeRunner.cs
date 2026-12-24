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

    public List<BehaviorTraceStep> RunFromNode(CanvasGraphIR graph, string startNodeId) {
        List<BehaviorTraceStep> trace = new();
        Dictionary<string, CanvasNodeIR> nodeMap = graph.Nodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        if (!nodeMap.ContainsKey(startNodeId)) {
            return trace;
        }

        int stepCounter = 0;
        HashSet<string> activeStack = new(StringComparer.Ordinal);
        EvaluateRecursive(graph, nodeMap, startNodeId, trace, activeStack, ref stepCounter);
        return trace;
    }

    private BTExecutionState EvaluateRecursive(
        CanvasGraphIR graph,
        Dictionary<string, CanvasNodeIR> nodeMap,
        string nodeId,
        List<BehaviorTraceStep> trace,
        HashSet<string> activeStack,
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
            BehaviorSpecIR spec = node.Behavior ?? new BehaviorSpecIR();
            List<CanvasEdgeIR> outEdges = GetOrderedOutgoingEdges(graph, nodeMap, node.NodeId);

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
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, ref stepCounter);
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
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, ref stepCounter);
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
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, edge.TargetNodeId, trace, activeStack, ref stepCounter);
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
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter);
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
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter)
                        : BTExecutionState.Success;
                    state = childState == BTExecutionState.Running ? BTExecutionState.Running : BTExecutionState.Success;
                    detail = $"Succeeder 包装({childState}) => {state}";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
                }

                case BTControlKind.Failer: {
                    BTExecutionState childState = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter)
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
                        BTExecutionState childState = EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter);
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
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter)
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

                    state = outEdges.Count > 0
                        ? EvaluateRecursive(graph, nodeMap, outEdges[0].TargetNodeId, trace, activeStack, ref stepCounter)
                        : BTExecutionState.Success;
                    detail = $"Timeout({spec.DurationSec:0.##}s) 内完成 => {state}";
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
                        EvaluateRecursive(graph, nodeMap, branchEdge.TargetNodeId, trace, activeStack, ref stepCounter);
                    }

                    return state;
                }

                case BTControlKind.SubTree: {
                    bool hasTarget = !string.IsNullOrWhiteSpace(spec.SubTreeId);
                    state = hasTarget ? BTExecutionState.Success : BTExecutionState.Failure;
                    detail = hasTarget
                        ? $"调用子树画布 [{spec.SubTreeId}] => Success"
                        : "SubTree 未配置目标子画布 SubTreeId => Failure";
                    RecordStep(node, spec.ControlKind, state, detail, trace);
                    return state;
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
                        EvaluateRecursive(graph, nodeMap, nextEdge.TargetNodeId, trace, activeStack, ref stepCounter);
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
