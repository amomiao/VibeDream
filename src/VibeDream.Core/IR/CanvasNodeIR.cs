using System.Text;

namespace VibeDream.Core.IR;

/// <summary> 节点内部可配置输入/输出槽位或模块节点矮窄条目 </summary>
public sealed class NodeSlotIR {
    public string SlotId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary> 对应 ConfigIR NodeTypeFlag (Null/Boolean/Number/String/Object/Array) 或媒体类型 (image/video/text/audio/any) </summary>
    public string DataType { get; set; } = "String";

    /// <summary> 标量值或默认值预览（模块节点条目回显用） </summary>
    public string? ValuePreview { get; set; }

    /// <summary> ConfigIR 节点绝对路径（模块节点双向写回用） </summary>
    public string? ConfigIrPath { get; set; }

    /// <summary> 可选 ConfigIR 渲染微件 Tag（如 vibe.widget = "color"） </summary>
    public string? Widget { get; set; }

    /// <summary> 可选本地化/中文显示译名（对应 ConfigIR vibe.label Tag，不篡改底层配置键 Name） </summary>
    public string? DisplayLabel { get; set; }

    /// <summary> 可选字段说明与译注（对应 ConfigIR vibe.desc Tag，可源自 _comment 或术语词典） </summary>
    public string? Description { get; set; }

    /// <summary> 可选自定义 ConfigIR 标签映射 </summary>
    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.Ordinal);

    public bool AllowInput { get; set; }
    public bool AllowOutput { get; set; }

    /// <summary> 允许接入的媒体/数据类型白名单（执行节点配置用） </summary>
    public List<string> AcceptTypes { get; set; } = new();

    /// <summary> 此槽位连线的默认语义（模块指向类定义时为 TypeAssociation 蓝色） </summary>
    public EdgeSemanticKind PreferredEdgeSemantic { get; set; } = EdgeSemanticKind.Normal;
}

/// <summary> 执行节点产物小尾巴的结构化微回执（本地耗时/显存/温度 或 云端费用/剩余额度） </summary>
public sealed class TailReceiptIR {
    public double? ElapsedSec { get; set; }
    public string? Resolution { get; set; }
    public int? Frames { get; set; }
    public double? PeakVramMb { get; set; }
    public double? WddmSharedMb { get; set; }
    public double? PeakTempC { get; set; }
    public bool? VramCleaned { get; set; }
    public string? ProviderId { get; set; }
    public string? JobId { get; set; }
    public double? CloudCost { get; set; }
    public double? RemainingQuota { get; set; }
    public string? QuotaCurrency { get; set; }
    public string? QuotaNote { get; set; }
}

/// <summary> 执行节点多产物小尾巴中的单个输出页签项（如 UVR 人声/伴奏分离、多图/多轨输出） </summary>
public sealed class TailOutputItemIR {
    public string OutputId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string OutputKind { get; set; } = "file";
    public string? FileRelativePath { get; set; }
    public string? MimeType { get; set; }
    public string? TextPreview { get; set; }
    public string? CompareLeftPath { get; set; }
    public string? CompareRightPath { get; set; }
    public string? HeatmapPath { get; set; }
    public string? SheetMetaPath { get; set; }
}

/// <summary> 执行节点右侧“拉出小尾巴”附属产物定义（小尾巴作为发的元素连接下游） </summary>
public sealed class TailAttachmentIR {
    public string TailId { get; set; } = string.Empty;
    public string Title { get; set; } = "执行产物";
    public string OutputKind { get; set; } = "text";
    public string? TextPreview { get; set; }
    public string? FileRelativePath { get; set; }
    public string? MimeType { get; set; }
    public string? CompareLeftPath { get; set; }
    public string? CompareRightPath { get; set; }
    public string? HeatmapPath { get; set; }
    public string? SheetMetaPath { get; set; }
    public int ExitCode { get; set; }
    public long UpdatedAtMs { get; set; }
    public TailReceiptIR? Receipt { get; set; }
    /// <summary> 多产物输出页签列表（为空时表示单产物，使用顶层字段） </summary>
    public List<TailOutputItemIR> Outputs { get; set; } = new();
    /// <summary> 当前选中的输出页签索引 </summary>
    public int ActiveOutputIndex { get; set; }
}

/// <summary> 原生执行节点的脚本与 IO 配置 </summary>
public sealed class ExecutionSpecIR {
    public ExecutionScriptKind ScriptKind { get; set; } = ExecutionScriptKind.PowerShell;

    /// <summary> 内联脚本文本或相对工作区脚本路径 </summary>
    public string ScriptContent { get; set; } = string.Empty;

    /// <summary> 可选外部脚本文件相对路径（如 mods/text-alchemy/scripts/word_stats.ps1） </summary>
    public string? ScriptFilePath { get; set; }

    /// <summary> 可选配置文件/参数预设 ID（对应 Updream 模型选择，映射到具体配置文件预设） </summary>
    public string ModelPresetId { get; set; } = "default";

    /// <summary> 配置文件显示名或相对路径（如 configs/video_magi2.json） </summary>
    public string ConfigProfileName { get; set; } = "默认脚本配置";

    /// <summary> 执行节点快捷提示词 / 指令文本（在 Updream 底部 Composer 编辑） </summary>
    public string PromptText { get; set; } = string.Empty;

    /// <summary> 用户可编辑的参数表（如 duration / aspectRatio / resolution / customKey） </summary>
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);

    public int TimeoutMs { get; set; } = 30000;
    public string LastStdout { get; set; } = string.Empty;
    public string LastStderr { get; set; } = string.Empty;
    public int LastExitCode { get; set; }
}

/// <summary> 行为节点专用配置（状态机/行为树分支守卫与 AI 补全元数据） </summary>
public sealed class BehaviorSpecIR {
    public BTControlKind ControlKind { get; set; } = BTControlKind.Condition;

    /// <summary> 人类可读的自然语言条件/动作意图（Look First 展示） </summary>
    public string IntentExpression { get; set; } = string.Empty;

    /// <summary> 黑板判定键名（用于内置数据驱动判定，如 hp / score / ready） </summary>
    public string BlackboardKey { get; set; } = "ready";

    /// <summary> 比较操作符（eq / ne / gt / ge / lt / le / contains / truthy） </summary>
    public string CompareOp { get; set; } = "truthy";

    /// <summary> 比较目标值 </summary>
    public string CompareValue { get; set; } = "true";

    /// <summary> 若为 Action 节点，执行时写入的黑板键与值 </summary>
    public string? WriteBlackboardKey { get; set; }
    public string? WriteBlackboardValue { get; set; }

    /// <summary> 叶子节点操作名（对齐 Momos.BehaviorTree Condition/Action OpName） </summary>
    public string OpName { get; set; } = string.Empty;

    /// <summary> SubTree 叶子引用的同工作区子画布 ID 或路径 </summary>
    public string SubTreeId { get; set; } = string.Empty;

    /// <summary> Parallel 组合节点的成功/失败收敛策略 </summary>
    public BTParallelPolicy ParallelSuccessPolicy { get; set; } = BTParallelPolicy.RequireAll;
    public BTParallelPolicy ParallelFailPolicy { get; set; } = BTParallelPolicy.RequireOne;

    /// <summary> Repeater 修饰节点循环次数（<=0 表示按上限循环）与单 Tick 最大步数 </summary>
    public int RepeatCount { get; set; } = 3;
    public int MaxStepsPerTick { get; set; } = 64;

    /// <summary> Cooldown / Timeout 修饰节点持续时间（秒） </summary>
    public double DurationSec { get; set; } = 5.0;

    /// <summary> AI 补全生成的守卫脚本或 C# 代码片段 </summary>
    public string? AiCompletedGuardCode { get; set; }
}

/// <summary> 人机审批 / 挂起门禁配置 (core.human_gate) </summary>
public sealed class HumanGateSpecIR {
    /// <summary> pause_for_human | auto_pass | checklist_only </summary>
    public string GateMode { get; set; } = "pause_for_human";

    /// <summary> pending | approved | rejected </summary>
    public string ApprovalStatus { get; set; } = "pending";

    /// <summary> 人类审批批注或打回理由 </summary>
    public string HumanFeedback { get; set; } = string.Empty;

    /// <summary> 审批结果自动回写的黑板键名（默认 human_gate_passed） </summary>
    public string WriteBlackboardKey { get; set; } = "human_gate_passed";

    /// <summary> 面向审批人的审阅说明/要点提示 </summary>
    public string PromptSummary { get; set; } = string.Empty;
}

/// <summary> 视觉分组框 / 阶段泳道容器配置 (core.group) </summary>
public sealed class GroupSpecIR {
    public string FillColor { get; set; } = "rgba(56, 189, 248, 0.08)";
    public string StageTag { get; set; } = string.Empty;
    public bool Collapsed { get; set; }
}

/// <summary> 可勾选核查清单单条项目 (core.checklist) </summary>
public sealed class ChecklistItemIR {
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary> todo | verified_live | simulated_only | unverified | failed </summary>
    public string Status { get; set; } = "todo";

    public string Note { get; set; } = string.Empty;
}

/// <summary> 所有硬编码节点与配置多态节点的统一运行时 IR 实例 </summary>
public sealed class CanvasNodeIR {
    public string NodeId { get; set; } = string.Empty;

    /// <summary> 所属模组 ID（"core" 表示硬编码核心包，其余对应 mods/<modId>） </summary>
    public string ModId { get; set; } = "core";

    /// <summary> 原型 ID（如 core.text / core.file.image / core.execution / core.module / core.behavior / text-alchemy.word_stats） </summary>
    public string PrototypeId { get; set; } = "core.text";

    public NodePrimitiveKind PrimitiveKind { get; set; } = NodePrimitiveKind.TextContainer;
    public FileMediaSubKind FileSubKind { get; set; } = FileMediaSubKind.Generic;
    public FlowParadigmKind FlowMode { get; set; } = FlowParadigmKind.PipelineDag;
    public PortDirection PortDirection { get; set; } = PortDirection.InputOutput;

    public string Title { get; set; } = "未命名节点";
    public string Summary { get; set; } = string.Empty;
    public string TextContent { get; set; } = string.Empty;

    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 280;
    public double Height { get; set; } = 190;

    /// <summary> C 态悬浮框「边框换色」持久化颜色（空串表示主题默认色） </summary>
    public string BorderColor { get; set; } = string.Empty;

    /// <summary> 节点顶部或主题强调色（由模组原型可覆写） </summary>
    public string AccentColor { get; set; } = string.Empty;

    /// <summary> 文字/文本文件节点 C 态字体大小（px） </summary>
    public int FontSize { get; set; } = 13;

    /// <summary> FileContainer 绑定的相对工作区路径（或外部目录/文件路径）与 SHA-256 脏校验 </summary>
    public string? FilePath { get; set; }
    public string? SourceFileHash { get; set; }
    public bool IsFileDirty { get; set; }
    public int? FolderFileCount { get; set; }
    public List<string>? FolderEntriesPreview { get; set; }
    /// <summary> 可选内容切片锚点（如 #L10-L80 或 #二级标题） </summary>
    public string? ContentSliceAnchor { get; set; }
    /// <summary> 可选外部源码/文档定位引用（如 path/to/file.cs:42） </summary>
    public string? SourceRef { get; set; }

    /// <summary> ModuleContainer 专属：是否展开为子图视图、展示粒度、绑定的存档特殊 .ir 相对路径 </summary>
    public bool IsExpanded { get; set; }
    public ModuleViewMode ModuleViewMode { get; set; } = ModuleViewMode.AsClassShowMembers;
    public string? ConfigIrFilePath { get; set; }

    /// <summary> 节点内部槽位 / 模块节点下缀矮窄条目列表 </summary>
    public List<NodeSlotIR> Slots { get; set; } = new();

    /// <summary> ExecutionContainer 专属：脚本 IO、当前激活小尾巴及多结果历史（拖尾弹窗切换） </summary>
    public ExecutionSpecIR? Execution { get; set; }
    public TailAttachmentIR? TailAttachment { get; set; }
    public List<TailAttachmentIR> TailHistory { get; set; } = new();
    public int ActiveTailIndex { get; set; } = -1;

    /// <summary> BehaviorContainer 专属：条件/动作意图与黑板配置 </summary>
    public BehaviorSpecIR? Behavior { get; set; }

    /// <summary> HumanGateContainer 专属：人机审批门禁配置 </summary>
    public HumanGateSpecIR? HumanGate { get; set; }

    /// <summary> GroupContainer 专属：视觉分组框 / 阶段泳道配置 </summary>
    public GroupSpecIR? Group { get; set; }

    /// <summary> ChecklistContainer 专属：可勾选核查清单条目列表 </summary>
    public List<ChecklistItemIR>? Checklist { get; set; }

    /// <summary> CanvasPortalContainer 专属：目标子画布 ID </summary>
    public string? TargetCanvasId { get; set; }

    /// <summary> 运行时最新执行状态（执行节点与行为节点共用） </summary>
    public BTExecutionState ExecutionState { get; set; } = BTExecutionState.Inactive;

    public long CreatedAtMs { get; set; }
    public long UpdatedAtMs { get; set; }

    /// <summary> 生成面向人类与 AI Agent 的结构化自解释上下文描述 </summary>
    public string BuildExplainablePrompt() {
        if (string.IsNullOrWhiteSpace(NodeId)) {
            return string.Empty;
        }

        StringBuilder sb = new();
        sb.Append($"[{PrimitiveKind}:{PrototypeId}] ({NodeId}) \"{Title}\"");
        if (!string.IsNullOrWhiteSpace(Summary)) {
            sb.Append($" | 摘要: {Summary}");
        }

        if (PrimitiveKind == NodePrimitiveKind.FileContainer && !string.IsNullOrWhiteSpace(FilePath)) {
            if (FileSubKind == FileMediaSubKind.Folder) {
                sb.Append($" | 目录: {FilePath}");
                if (FolderFileCount.HasValue) sb.Append($" ({FolderFileCount.Value} 项)");
            }
            else {
                sb.Append($" | 文件({FileSubKind}): {FilePath}");
                if (!string.IsNullOrWhiteSpace(ContentSliceAnchor)) {
                    sb.Append($" {ContentSliceAnchor}");
                }
                if (IsFileDirty) {
                    sb.Append(" [已标脏]");
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(SourceRef)) {
            sb.Append($" | 来源: {SourceRef}");
        }
        if (PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
            sb.Append($" | ConfigIR: {ConfigIrFilePath ?? "inline"} | 成员条目: {Slots.Count}");
        }
        else if (PrimitiveKind == NodePrimitiveKind.ExecutionContainer) {
            sb.Append($" | 输入槽位: {Slots.Count} | 状态: {ExecutionState}");
            if (TailAttachment != null) {
                sb.Append($" | 小尾巴产物: {TailAttachment.Title} ({TailAttachment.OutputKind})");
            }
        }
        else if (PrimitiveKind == NodePrimitiveKind.BehaviorContainer && Behavior != null) {
            sb.Append($" | 行为({Behavior.ControlKind}): {Behavior.IntentExpression} | 状态: {ExecutionState}");
        }
        else if (PrimitiveKind == NodePrimitiveKind.HumanGateContainer && HumanGate != null) {
            sb.Append($" | 门禁模式: {HumanGate.GateMode} | 审批: {HumanGate.ApprovalStatus} | 写黑板: {HumanGate.WriteBlackboardKey}");
            if (!string.IsNullOrWhiteSpace(HumanGate.HumanFeedback)) {
                sb.Append($" | 批注: {HumanGate.HumanFeedback}");
            }
        }
        else if (PrimitiveKind == NodePrimitiveKind.GroupContainer && Group != null) {
            sb.Append($" | 视觉分组框 ({Width:0}x{Height:0})");
            if (!string.IsNullOrWhiteSpace(Group.StageTag)) sb.Append($" | 阶段: {Group.StageTag}");
        }
        else if (PrimitiveKind == NodePrimitiveKind.ChecklistContainer && Checklist != null) {
            int live = Checklist.Count(c => string.Equals(c.Status, "verified_live", StringComparison.OrdinalIgnoreCase));
            int sim = Checklist.Count(c => string.Equals(c.Status, "simulated_only", StringComparison.OrdinalIgnoreCase));
            int fail = Checklist.Count(c => string.Equals(c.Status, "failed", StringComparison.OrdinalIgnoreCase));
            sb.Append($" | 清单({Checklist.Count} 项: 实测={live}, 模拟={sim}, 失败={fail})");
        }
        else if (PrimitiveKind == NodePrimitiveKind.CanvasPortalContainer) {
            sb.Append($" | 子画布传送门 -> {TargetCanvasId ?? "<未绑定>"}");
        }

        return sb.ToString();
    }
}
