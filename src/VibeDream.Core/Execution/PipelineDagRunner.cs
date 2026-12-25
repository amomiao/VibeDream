using VibeDream.Core.IR;

namespace VibeDream.Core.Execution;

/// <summary> 模组运行态本机环境解析上下文（目录 + 模组级配置文件路径 + 键值 + 环境变量映射） </summary>
public sealed class ModRuntimeContext {
    public string? ModDirectory { get; set; }
    public string? ModConfigPath { get; set; }
    public Dictionary<string, string> ModConfig { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> ModEnvOverrides { get; set; } = new(StringComparer.Ordinal);
}

/// <summary> 推进式 DAG 执行器：假设前序必然为 true 推进，执行完成后自动在节点右侧拉出小尾巴 </summary>
public sealed class PipelineDagRunner {
    private readonly IExecutionDriver _driver;
    private readonly Func<string, string?>? _modDirectoryResolver;
    private readonly Func<string, ModRuntimeContext?>? _modContextResolver;

    public PipelineDagRunner(
        IExecutionDriver driver,
        Func<string, string?>? modDirectoryResolver = null,
        Func<string, ModRuntimeContext?>? modContextResolver = null) {
        _driver = driver;
        _modDirectoryResolver = modDirectoryResolver;
        _modContextResolver = modContextResolver;
    }

    /// <summary> 执行单个指定执行节点（自动收集其上游连线输入、Composer 载荷、模组目录与前序小尾巴产物） </summary>
    public async Task<ExecutionRunResult> ExecuteSingleNodeAsync(
        CanvasGraphIR graph,
        string nodeId,
        string workspaceRoot,
        Action<string, string>? onNodeLog,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null) {
        CanvasNodeIR? node = graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId);
        if (node == null) {
            return new ExecutionRunResult(false, -1, string.Empty, $"未找到节点: {nodeId}", null);
        }

        if (node.PrimitiveKind != NodePrimitiveKind.ExecutionContainer) {
            return new ExecutionRunResult(false, -1, string.Empty, "仅执行节点支持脚本运行。", null);
        }

        ExecutionInputPayload payload = CollectInputsForNode(graph, node, workspaceRoot, _modDirectoryResolver, _modContextResolver);
        string runDir = Path.Combine(workspaceRoot, ".runtime", "runs", node.NodeId);
        node.ExecutionState = BTExecutionState.Running;

        ExecutionRunResult result = await _driver.ExecuteAsync(
            node,
            payload,
            runDir,
            line => onNodeLog?.Invoke(node.NodeId, line),
            ct,
            onProgress);

        node.Execution ??= new ExecutionSpecIR();
        node.Execution.LastStdout = result.Stdout;
        node.Execution.LastStderr = result.Stderr;
        node.Execution.LastExitCode = result.ExitCode;
        node.ExecutionState = result.Succeeded
            ? BTExecutionState.Success
            : (ct.IsCancellationRequested ? BTExecutionState.Aborted : BTExecutionState.Failure);

        // 门禁/执行节点回执自动写入画布黑板（驱动下游 BehaviorContainer Condition 自动路由）
        if (result.BlackboardWrites is { Count: > 0 }) {
            graph.Blackboard ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in result.BlackboardWrites) {
                if (!string.IsNullOrWhiteSpace(kv.Key)) {
                    graph.Blackboard[kv.Key] = kv.Value ?? string.Empty;
                }
            }
        }

        if (result.Succeeded && result.Tail != null) {
            node.TailHistory ??= new List<TailAttachmentIR>();
            node.TailHistory.Add(result.Tail);
            if (node.TailHistory.Count > 20) {
                node.TailHistory.RemoveRange(0, node.TailHistory.Count - 20);
            }

            node.ActiveTailIndex = node.TailHistory.Count - 1;
            node.TailAttachment = result.Tail;
        }

        node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return result;
    }

    /// <summary> 按拓扑序依次推进图中所有执行节点 </summary>
    public async Task<List<(string NodeId, ExecutionRunResult Result)>> ExecuteDagAsync(
        CanvasGraphIR graph,
        string workspaceRoot,
        Action<string, string>? onNodeLog,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null) {
        List<CanvasNodeIR> execNodes = graph.Nodes
            .Where(n => n.PrimitiveKind == NodePrimitiveKind.ExecutionContainer)
            .ToList();

        List<CanvasNodeIR> ordered = TopologicalSort(execNodes, graph.Edges);
        List<(string, ExecutionRunResult)> results = new();

        for (int i = 0; i < ordered.Count; i++) {
            CanvasNodeIR node = ordered[i];
            ExecutionRunResult res = await ExecuteSingleNodeAsync(graph, node.NodeId, workspaceRoot, onNodeLog, ct, onProgress);
            results.Add((node.NodeId, res));
            if (!res.Succeeded) {
                break;
            }
        }

        return results;
    }

    private static ExecutionInputPayload CollectInputsForNode(
        CanvasGraphIR graph,
        CanvasNodeIR target,
        string workspaceRoot,
        Func<string, string?>? modDirResolver,
        Func<string, ModRuntimeContext?>? modCtxResolver) {
        ExecutionSpecIR execSpec = target.Execution ?? new ExecutionSpecIR();
        ModRuntimeContext? modCtx = modCtxResolver?.Invoke(target.ModId);
        ExecutionInputPayload payload = new() {
            NodeId = target.NodeId,
            Title = target.Title,
            ModId = target.ModId,
            ModDirectory = modCtx?.ModDirectory ?? modDirResolver?.Invoke(target.ModId),
            ModConfigPath = modCtx?.ModConfigPath,
            ModConfig = modCtx?.ModConfig != null
                ? new Dictionary<string, string>(modCtx.ModConfig, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal),
            ModEnvOverrides = modCtx?.ModEnvOverrides != null
                ? new Dictionary<string, string>(modCtx.ModEnvOverrides, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal),
            WorkspaceRoot = workspaceRoot,
            Blackboard = new Dictionary<string, string>(graph.Blackboard, StringComparer.Ordinal),
            Execution = new ExecutionContextPayload {
                PromptText = execSpec.PromptText ?? string.Empty,
                ModelPresetId = string.IsNullOrWhiteSpace(execSpec.ModelPresetId) ? "default" : execSpec.ModelPresetId,
                ConfigProfileName = execSpec.ConfigProfileName ?? string.Empty,
                Parameters = execSpec.Parameters != null
                    ? new Dictionary<string, string>(execSpec.Parameters, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal)
            }
        };

        Dictionary<string, CanvasNodeIR> nodeMap = graph.Nodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        foreach (CanvasEdgeIR edge in graph.Edges) {
            if (!string.Equals(edge.TargetNodeId, target.NodeId, StringComparison.Ordinal)) {
                continue;
            }

            if (!nodeMap.TryGetValue(edge.SourceNodeId, out CanvasNodeIR? src)) {
                continue;
            }

            string? textVal = src.TextContent;
            string? absFile = null;
            string kind = src.PrimitiveKind.ToString();

            if (src.PrimitiveKind == NodePrimitiveKind.FileContainer && !string.IsNullOrWhiteSpace(src.FilePath)) {
                kind = src.FileSubKind.ToString().ToLowerInvariant();
                absFile = Path.IsPathRooted(src.FilePath)
                    ? src.FilePath
                    : Path.GetFullPath(Path.Combine(workspaceRoot, src.FilePath));
                if (src.FileSubKind is FileMediaSubKind.Text or FileMediaSubKind.Code && File.Exists(absFile)) {
                    textVal = File.ReadAllText(absFile);
                }
            }
            else if (src.PrimitiveKind == NodePrimitiveKind.ExecutionContainer && src.TailAttachment != null) {
                // 上游执行节点通过右侧“小尾巴”或多产物页签发出的产物
                TailOutputItemIR? matchedOut = null;
                if (src.TailAttachment.Outputs is { Count: > 0 }) {
                    if (!string.IsNullOrWhiteSpace(edge.SourceSlotId)
                        && !string.Equals(edge.SourceSlotId, "__tail__", StringComparison.Ordinal)) {
                        matchedOut = src.TailAttachment.Outputs.FirstOrDefault(
                            o => string.Equals(o.OutputId, edge.SourceSlotId, StringComparison.OrdinalIgnoreCase));
                    }
                    matchedOut ??= src.TailAttachment.Outputs[
                        Math.Clamp(src.TailAttachment.ActiveOutputIndex, 0, src.TailAttachment.Outputs.Count - 1)];
                }

                if (matchedOut != null) {
                    kind = matchedOut.OutputKind;
                    textVal = matchedOut.TextPreview ?? src.TailAttachment.TextPreview;
                    if (!string.IsNullOrWhiteSpace(matchedOut.FileRelativePath)) {
                        absFile = Path.GetFullPath(Path.Combine(workspaceRoot, matchedOut.FileRelativePath));
                    }
                }
                else {
                    kind = src.TailAttachment.OutputKind;
                    textVal = src.TailAttachment.TextPreview;
                    if (!string.IsNullOrWhiteSpace(src.TailAttachment.FileRelativePath)) {
                        absFile = Path.GetFullPath(Path.Combine(workspaceRoot, src.TailAttachment.FileRelativePath));
                    }
                }
            }
            else if (src.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                NodeSlotIR? slot = !string.IsNullOrWhiteSpace(edge.SourceSlotId)
                    ? src.Slots.FirstOrDefault(s => s.SlotId == edge.SourceSlotId)
                    : null;
                if (slot != null) {
                    kind = slot.DataType;
                    textVal = $"{slot.Name}={slot.ValuePreview}";
                }
                else {
                    // 模块大头连线仅作结构指向，不向下游提供数据内容
                    kind = "reference";
                    textVal = string.Empty;
                }
            }

            payload.Inputs.Add(new ExecutionInputItem {
                SlotId = edge.TargetSlotId ?? "default",
                SourceNodeId = src.NodeId,
                SourceTitle = src.Title,
                Kind = kind,
                TextValue = textVal,
                FileAbsolutePath = absFile
            });
        }

        return payload;
    }

    private static List<CanvasNodeIR> TopologicalSort(List<CanvasNodeIR> execNodes, List<CanvasEdgeIR> edges) {
        HashSet<string> ids = execNodes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, int> inDegree = execNodes.ToDictionary(n => n.NodeId, _ => 0, StringComparer.Ordinal);
        Dictionary<string, List<string>> adj = execNodes.ToDictionary(n => n.NodeId, _ => new List<string>(), StringComparer.Ordinal);

        foreach (CanvasEdgeIR e in edges) {
            if (ids.Contains(e.SourceNodeId) && ids.Contains(e.TargetNodeId)) {
                adj[e.SourceNodeId].Add(e.TargetNodeId);
                inDegree[e.TargetNodeId]++;
            }
        }

        Queue<string> queue = new();
        foreach (CanvasNodeIR n in execNodes) {
            if (inDegree[n.NodeId] == 0) {
                queue.Enqueue(n.NodeId);
            }
        }

        Dictionary<string, CanvasNodeIR> map = execNodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        List<CanvasNodeIR> ordered = new();
        while (queue.Count > 0) {
            string curr = queue.Dequeue();
            ordered.Add(map[curr]);
            foreach (string nxt in adj[curr]) {
                inDegree[nxt]--;
                if (inDegree[nxt] == 0) {
                    queue.Enqueue(nxt);
                }
            }
        }

        // 若存在未入队节点按原序补齐
        foreach (CanvasNodeIR n in execNodes) {
            if (!ordered.Contains(n)) {
                ordered.Add(n);
            }
        }

        return ordered;
    }
}
