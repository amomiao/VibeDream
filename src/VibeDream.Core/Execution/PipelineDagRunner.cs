using VibeDream.Core.IR;
using VibeDream.Core.Mods;
using VibeDream.Core.Workspace;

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
    private readonly ModRegistryController? _modRegistry;
    private readonly WorkspaceArchiveController? _archiveController;

    public PipelineDagRunner(
        IExecutionDriver driver,
        Func<string, string?>? modDirectoryResolver = null,
        Func<string, ModRuntimeContext?>? modContextResolver = null,
        ModRegistryController? modRegistry = null,
        WorkspaceArchiveController? archiveController = null) {
        _driver = driver;
        _modDirectoryResolver = modDirectoryResolver;
        _modContextResolver = modContextResolver;
        _modRegistry = modRegistry;
        _archiveController = archiveController;
    }

    /// <summary> 执行单个指定执行节点（自动收集其上游连线输入、Composer 载荷、模组目录与前序小尾巴产物） </summary>
    public async Task<ExecutionRunResult> ExecuteSingleNodeAsync(
        CanvasGraphIR graph,
        string nodeId,
        string workspaceRoot,
        Action<string, string>? onNodeLog,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null,
        IEnumerable<string>? allowedReadOnlyRoots = null,
        VibeProjectManifest? manifest = null) {
        CanvasNodeIR? node = graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId);
        if (node == null) {
            return new ExecutionRunResult(false, -1, string.Empty, $"未找到节点: {nodeId}", null);
        }

        if (node.PrimitiveKind == NodePrimitiveKind.HumanGateContainer) {
            BTExecutionState gateState = EvaluateHumanGate(graph, node);
            node.ExecutionState = gateState;
            node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string statusMsg = gateState switch {
                BTExecutionState.Success => $"人机门禁放行 ({node.HumanGate?.GateMode}/{node.HumanGate?.ApprovalStatus})",
                BTExecutionState.Running => "人机门禁已挂起，等待人工通过/打回审批",
                _ => $"人机门禁已打回: {node.HumanGate?.HumanFeedback}"
            };
            onNodeLog?.Invoke(node.NodeId, statusMsg);
            bool ok = gateState == BTExecutionState.Success;
            return new ExecutionRunResult(ok, ok ? 0 : (gateState == BTExecutionState.Running ? 2 : 1), statusMsg, ok ? string.Empty : statusMsg, null);
        }

        if (node.PrimitiveKind != NodePrimitiveKind.ExecutionContainer) {
            return new ExecutionRunResult(false, -1, string.Empty, "仅执行节点与人机门禁节点支持运行。", null);
        }

        ExecutionInputPayload payload = CollectInputsForNode(graph, node, workspaceRoot, _modDirectoryResolver, _modContextResolver, allowedReadOnlyRoots);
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

        // 若执行节点产出了受控工作区内 graphPatchPath，自动幂等物化到当前画布内存态（如反推生成的配置类模块节点）
        if (result.Succeeded
            && !string.IsNullOrWhiteSpace(result.GraphPatchPath)
            && File.Exists(result.GraphPatchPath)
            && FileHashWatchHelper.IsPathInsideRoot(workspaceRoot, result.GraphPatchPath)
            && _modRegistry != null
            && _archiveController != null
            && manifest != null) {
            try {
                string patchJson = File.ReadAllText(result.GraphPatchPath);
                CanvasLayoutAndPatchHelper.PatchApplyResult applied =
                    CanvasLayoutAndPatchHelper.ApplyGraphPatchInMemory(graph, manifest, workspaceRoot, _modRegistry, _archiveController, patchJson);
                onNodeLog?.Invoke(node.NodeId, $"已物化画布补丁: +{applied.AddedNodes} 节点 / ~{applied.UpdatedNodes} 更新 / +{applied.AddedEdges} 连线");
            }
            catch (Exception ex) {
                onNodeLog?.Invoke(node.NodeId, $"[警告] 应用 graphPatchPath 失败: {ex.Message}");
            }
        }

        node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return result;
    }

    /// <summary> 评估人机审批门禁状态并自动回写黑板键值 </summary>
    public static BTExecutionState EvaluateHumanGate(CanvasGraphIR graph, CanvasNodeIR gateNode) {
        gateNode.HumanGate ??= new HumanGateSpecIR();
        HumanGateSpecIR spec = gateNode.HumanGate;
        string mode = (spec.GateMode ?? "pause_for_human").Trim().ToLowerInvariant();
        string status = (spec.ApprovalStatus ?? "pending").Trim().ToLowerInvariant();
        string bbKey = string.IsNullOrWhiteSpace(spec.WriteBlackboardKey) ? "human_gate_passed" : spec.WriteBlackboardKey.Trim();

        graph.Blackboard ??= new Dictionary<string, string>(StringComparer.Ordinal);
        if (mode == "auto_pass") {
            graph.Blackboard[bbKey] = "true";
            return BTExecutionState.Success;
        }

        if (mode == "checklist_only") {
            bool passed = status != "rejected";
            graph.Blackboard[bbKey] = passed ? "true" : "false";
            return passed ? BTExecutionState.Success : BTExecutionState.Failure;
        }

        // pause_for_human 模式
        if (status == "approved") {
            graph.Blackboard[bbKey] = "true";
            return BTExecutionState.Success;
        }

        if (status == "rejected") {
            graph.Blackboard[bbKey] = "false";
            return BTExecutionState.Failure;
        }

        // pending -> 挂起等待人工决策
        return BTExecutionState.Running;
    }

    /// <summary> 按拓扑序依次推进图中所有执行节点与人机门禁节点 </summary>
    public async Task<List<(string NodeId, ExecutionRunResult Result)>> ExecuteDagAsync(
        CanvasGraphIR graph,
        string workspaceRoot,
        Action<string, string>? onNodeLog,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null,
        IEnumerable<string>? allowedReadOnlyRoots = null,
        VibeProjectManifest? manifest = null) {
        List<CanvasNodeIR> execNodes = graph.Nodes
            .Where(n => n.PrimitiveKind is NodePrimitiveKind.ExecutionContainer or NodePrimitiveKind.HumanGateContainer)
            .ToList();

        List<CanvasNodeIR> ordered = TopologicalSort(execNodes, graph.Edges);
        List<(string, ExecutionRunResult)> results = new();

        for (int i = 0; i < ordered.Count; i++) {
            CanvasNodeIR node = ordered[i];
            ExecutionRunResult res = await ExecuteSingleNodeAsync(graph, node.NodeId, workspaceRoot, onNodeLog, ct, onProgress, allowedReadOnlyRoots, manifest);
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
        Func<string, ModRuntimeContext?>? modCtxResolver,
        IEnumerable<string>? allowedReadOnlyRoots = null) {
        // 合并显式传入的只读根白名单与当前画布中已绑定的 core.file.folder 目录
        List<string> effectiveReadOnlyRoots = new();
        if (allowedReadOnlyRoots != null) {
            effectiveReadOnlyRoots.AddRange(allowedReadOnlyRoots.Where(r => !string.IsNullOrWhiteSpace(r)));
        }
        foreach (CanvasNodeIR n in graph.Nodes) {
            if (n.PrimitiveKind == NodePrimitiveKind.FileContainer
                && n.FileSubKind == FileMediaSubKind.Folder
                && !string.IsNullOrWhiteSpace(n.FilePath)
                && Directory.Exists(n.FilePath)) {
                effectiveReadOnlyRoots.Add(Path.GetFullPath(n.FilePath));
            }
        }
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
                    ? Path.GetFullPath(src.FilePath)
                    : Path.GetFullPath(Path.Combine(workspaceRoot, src.FilePath));
                if (src.FileSubKind == FileMediaSubKind.Folder) {
                    // 目录绑定节点 (core.file.folder) 显式透传已绑定的本机目录绝对路径供下游脚本消费
                    textVal = absFile;
                }
                else {
                    if (!FileHashWatchHelper.IsPathAllowedForRead(workspaceRoot, effectiveReadOnlyRoots, absFile)) {
                        throw new UnauthorizedAccessException($"拒绝读取工作区外的外部文件: {src.FilePath}");
                    }
                    if (src.FileSubKind is FileMediaSubKind.Text or FileMediaSubKind.Code && File.Exists(absFile)) {
                        string raw = File.ReadAllText(absFile);
                        textVal = FileHashWatchHelper.ExtractContentSlice(raw, src.ContentSliceAnchor);
                    }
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
                if (!string.IsNullOrWhiteSpace(src.ConfigIrFilePath)) {
                    string irCandidate = Path.IsPathRooted(src.ConfigIrFilePath)
                        ? Path.GetFullPath(src.ConfigIrFilePath)
                        : Path.GetFullPath(Path.Combine(workspaceRoot, src.ConfigIrFilePath));
                    if (FileHashWatchHelper.IsPathInsideRoot(workspaceRoot, irCandidate) && File.Exists(irCandidate)) {
                        absFile = irCandidate;
                    }
                }

                NodeSlotIR? slot = !string.IsNullOrWhiteSpace(edge.SourceSlotId)
                    ? src.Slots.FirstOrDefault(s => s.SlotId == edge.SourceSlotId)
                    : null;
                if (slot != null) {
                    kind = slot.DataType;
                    textVal = $"{slot.Name}={slot.ValuePreview}";
                }
                else {
                    // 模块大头连线仅作结构指向（若绑定 .ir 则附带文件定位供下游 ConfigIR 节点读取）
                    kind = !string.IsNullOrEmpty(absFile) ? "module" : "reference";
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
