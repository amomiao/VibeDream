using VibeDream.Core.IR;

namespace VibeDream.Core.Execution;

/// <summary> 执行节点运行输入载荷（写入 run_input.json 透传给本地/模组脚本） </summary>
public sealed class ExecutionInputPayload {
    public string NodeId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ModId { get; set; } = "core";
    public string? ModDirectory { get; set; }
    public string? ModConfigPath { get; set; }
    public Dictionary<string, string> ModConfig { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> ModEnvOverrides { get; set; } = new(StringComparer.Ordinal);
    public string WorkspaceRoot { get; set; } = string.Empty;
    public Dictionary<string, string> Blackboard { get; set; } = new();
    public ExecutionContextPayload Execution { get; set; } = new();
    public List<ExecutionInputItem> Inputs { get; set; } = new();
}

/// <summary> 底部 Composer 编辑内容与当前执行配置文件参数的透传载荷 </summary>
public sealed class ExecutionContextPayload {
    public string PromptText { get; set; } = string.Empty;
    public string ModelPresetId { get; set; } = "default";
    public string ConfigProfileName { get; set; } = string.Empty;
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ExecutionInputItem {
    public string SlotId { get; set; } = string.Empty;
    public string SourceNodeId { get; set; } = string.Empty;
    public string SourceTitle { get; set; } = string.Empty;
    public string Kind { get; set; } = "text";
    public string? TextValue { get; set; }
    public string? FileAbsolutePath { get; set; }
}

/// <summary> 标准 stdout 结构化进度行载荷（协议：VIBEDREAM_PROGRESS:{...}，含可选 GPU 遥测与 WDDM 溢出告警） </summary>
public sealed class ExecutionProgressEvent {
    public string NodeId { get; set; } = string.Empty;
    public double Percent { get; set; }
    public string Stage { get; set; } = string.Empty;
    public int? Step { get; set; }
    public int? TotalSteps { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? JobId { get; set; }
    public double? VramUsedMb { get; set; }
    public double? VramTotalMb { get; set; }
    public double? WddmSharedMb { get; set; }
    public double? PowerW { get; set; }
    public double? TempC { get; set; }
    public bool SpillWarning { get; set; }
    public string? SpillReason { get; set; }
    public long UpdatedAtMs { get; set; }
}

/// <summary> 不可变值类型执行回执（遵循 AICodeStyle：多返回值用 readonly struct 不用 Tuple） </summary>
public readonly struct ExecutionRunResult {
    public bool Succeeded { get; }
    public int ExitCode { get; }
    public string Stdout { get; }
    public string Stderr { get; }
    public TailAttachmentIR? Tail { get; }
    public IReadOnlyDictionary<string, string>? BlackboardWrites { get; }
    public string? GraphPatchPath { get; }

    public ExecutionRunResult(
        bool succeeded,
        int exitCode,
        string stdout,
        string stderr,
        TailAttachmentIR? tail,
        IReadOnlyDictionary<string, string>? blackboardWrites = null,
        string? graphPatchPath = null) {
        Succeeded = succeeded;
        ExitCode = exitCode;
        Stdout = stdout ?? string.Empty;
        Stderr = stderr ?? string.Empty;
        Tail = tail;
        BlackboardWrites = blackboardWrites;
        GraphPatchPath = graphPatchPath;
    }
}

/// <summary> 外部执行驱动边界契约 </summary>
public interface IExecutionDriver {
    Task<ExecutionRunResult> ExecuteAsync(
        CanvasNodeIR node,
        ExecutionInputPayload payload,
        string runWorkingDir,
        Action<string>? onLogLine,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null);
}
