using VibeDream.Core.IR;

namespace VibeDream.Core.Mods;

/// <summary> 模组中声明的槽位原型规则 </summary>
public sealed class ModSlotPrototype {
    public string SlotId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Direction { get; set; } = "input";
    public string DataType { get; set; } = "String";
    public List<string> AcceptTypes { get; set; } = new();
    public EdgeSemanticKind EdgeSemantic { get; set; } = EdgeSemanticKind.Normal;
    public string? DefaultValue { get; set; }
    /// <summary> 可选微件渲染提示（如 "color"，将自动映射为 ConfigIR vibe.widget 标签） </summary>
    public string? Widget { get; set; }
    /// <summary> 可选扩展 ConfigIR 标签映射（如 vibe.group / vibe.unit 等） </summary>
    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.Ordinal);
}

/// <summary> 模组级本机环境配置项定义（声明在 mod.toml [[settings]]，由 GUI 模组管理页编辑并按机持久化） </summary>
public sealed class ModSettingField {
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string FieldType { get; set; } = "string"; // string | file | dir | url | secret | number | boolean
    public string DefaultValue { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? EnvVar { get; set; }
    public string? Placeholder { get; set; }
}

/// <summary> 执行配置文件中单个参数的控件类型与约束声明（声明在 profiles/*.json 的 parameter_schemas） </summary>
public sealed class ModParameterSchema {
    public string Label { get; set; } = string.Empty;
    /// <summary> select | boolean | range | chips | number | string </summary>
    public string ControlType { get; set; } = "string";
    public List<string> Options { get; set; } = new();
    /// <summary> 可选项本地化展示标签映射（如 "rife_2x" -> "仅 2× 补帧"） </summary>
    public Dictionary<string, string> OptionLabels { get; set; } = new(StringComparer.Ordinal);
    public double? Min { get; set; }
    public double? Max { get; set; }
    public double? Step { get; set; }
    public string? Unit { get; set; }
    public string? Description { get; set; }
}

/// <summary> 模组声明的执行配置文件（来自 mods/&lt;modId&gt;/profiles/index.json + *.json 或 mod.toml [[profiles]]） </summary>
public sealed class ModExecutionProfile {
    public string Id { get; set; } = string.Empty;
    public string ModId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ConfigFile { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Category { get; set; } = "general";
    public string Status { get; set; } = "ready";
    public string Description { get; set; } = string.Empty;
    public int? EstimatedRuntimeSec { get; set; }
    public int? DefaultRefMediaCount { get; set; }
    public int? TimeoutMs { get; set; }
    /// <summary> 各媒体类型输入数量上限（如 image: 3, video: 0, audio: 0, text: 2） </summary>
    public Dictionary<string, int> InputLimits { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string>> Options { get; set; } = new(StringComparer.Ordinal);
    /// <summary> 参数 UI 控件约束（下拉、开关、Range 滑条等），避免前端大量退化为自由文本框 </summary>
    public Dictionary<string, ModParameterSchema> ParameterSchemas { get; set; } = new(StringComparer.Ordinal);
}

/// <summary> 模组声明的单个多态节点原型 </summary>
public sealed class NodePrototypeManifest {
    public string PrototypeId { get; set; } = string.Empty;
    public string ModId { get; set; } = "core";
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "通用";
    public NodePrimitiveKind Extends { get; set; } = NodePrimitiveKind.ExecutionContainer;
    public FlowParadigmKind FlowMode { get; set; } = FlowParadigmKind.PipelineDag;
    public PortDirection PortDirection { get; set; } = PortDirection.InputOutput;
    public string AccentColor { get; set; } = "#4F8CFF";
    public bool AllowTailAttachment { get; set; } = true;
    public bool Expandable { get; set; }
    public List<string> AutoMatchExtensions { get; set; } = new();
    public List<ModSlotPrototype> Slots { get; set; } = new();

    /// <summary> 执行节点绑定脚本（支持相对模组目录路径或内联模板） </summary>
    public ExecutionScriptKind ScriptKind { get; set; } = ExecutionScriptKind.PowerShell;
    public string? ScriptRelativePath { get; set; }
    public string? InlineScript { get; set; }

    /// <summary> 执行节点默认超时时间（ms；0 表示不限时，默认 30000） </summary>
    public int TimeoutMs { get; set; } = 30000;

    /// <summary> 执行节点默认绑定的模组配置文件 ID（可选，未设时回退到模组 default_profile_id） </summary>
    public string? DefaultProfileId { get; set; }

    /// <summary> 用户取消或异常退出时的可选显存/进程清理脚本相对路径 </summary>
    public string? OnAbortCleanupScript { get; set; }

    /// <summary> 行为节点默认控制类别 </summary>
    public BTControlKind? DefaultBehaviorKind { get; set; }
}

/// <summary> 模组或模板加载异常记录（替代静默 catch，供前端可视化诊断） </summary>
public sealed class ModLoadIssue {
    public string Path { get; set; } = string.Empty;
    public string Kind { get; set; } = "mod";
    public string Message { get; set; } = string.Empty;
    public long TimestampMs { get; set; }
}

/// <summary> 外部模组包清单 (mods/<modId>/mod.toml) </summary>
public sealed class ModManifest {
    public string ModId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "VibeDream";
    public string Description { get; set; } = string.Empty;
    public bool IsCore { get; set; }
    public string SourceScope { get; set; } = "builtin";
    public string RootDirectory { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public long LastModifiedAtMs { get; set; }
    public List<string> Tags { get; set; } = new();
    public List<string> Dependencies { get; set; } = new();
    public List<string> ConflictsWith { get; set; } = new();
    public string? DefaultProfileId { get; set; }
    public List<ModSettingField> SettingsSchema { get; set; } = new();
    public List<ModExecutionProfile> Profiles { get; set; } = new();
    public List<NodePrototypeManifest> Nodes { get; set; } = new();
}

/// <summary> 模板整合包清单 (mods/templates/*.template.json) — 声明需要哪些模组、初始节点与可选递归子画布 </summary>
public sealed class TemplatePackManifest {
    public string TemplateId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "通用工作流";
    /// <summary> 模板归属模组 ID（根 templates/ 下的基础与技术栈模板为 "core"） </summary>
    public string OwnerModId { get; set; } = string.Empty;
    /// <summary> 模板归属模组显示名（供前端分组页首展示） </summary>
    public string OwnerModName { get; set; } = string.Empty;
    /// <summary> 有限语义标签集合（基础 / 技术栈 / 模组开发 / 配置工程 / 游戏开发 / AI多媒体） </summary>
    public List<string> Tags { get; set; } = new();
    public List<string> RequiredMods { get; set; } = new();
    public List<TemplateSeedNode> SeedNodes { get; set; } = new();
    public List<TemplateSeedEdge> SeedEdges { get; set; } = new();
    /// <summary> 随模板一键垂直挂载的子画布列表（支持内联节点或按 mountTemplateId 引用子模板） </summary>
    public List<TemplateSubCanvasManifest> SubCanvases { get; set; } = new();
}

/// <summary> 模板内置子画布定义（兼容 game-dev v4.0.0 模板契约） </summary>
public sealed class TemplateSubCanvasManifest {
    public string CanvasKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary> 可选引用另一份模板 ID（当 seedNodes 为空时自动按该模板实例化） </summary>
    public string? MountTemplateId { get; set; }
    public List<TemplateSeedNode> SeedNodes { get; set; } = new();
    public List<TemplateSeedEdge> SeedEdges { get; set; } = new();
    public List<TemplateSubCanvasManifest> SubCanvases { get; set; } = new();
}

/// <summary> 模板种子节点对行为树参数的覆写项 </summary>
public sealed class TemplateBehaviorOverride {
    public BTControlKind? ControlKind { get; set; }
    public string? IntentExpression { get; set; }
    public string? BlackboardKey { get; set; }
    public string? CompareOp { get; set; }
    public string? CompareValue { get; set; }
    public string? WriteBlackboardKey { get; set; }
    public string? WriteBlackboardValue { get; set; }
    public string? OpName { get; set; }
    public string? SubTreeId { get; set; }
    public double? DurationSec { get; set; }
    public int? RepeatCount { get; set; }
}

public sealed class TemplateSeedNode {
    public string RefKey { get; set; } = string.Empty;
    public string PrototypeId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string? TextContent { get; set; }
    public string? FilePath { get; set; }
    public string? TargetCanvasId { get; set; }
    public HumanGateSpecIR? HumanGate { get; set; }
    public GroupSpecIR? Group { get; set; }
    public List<ChecklistItemIR>? Checklist { get; set; }
    /// <summary> 可选覆盖模块槽位默认值（按 slotId 或槽位名称匹配） </summary>
    public Dictionary<string, string>? SlotOverrides { get; set; }
    /// <summary> 可选指定执行节点默认配置文件 ID </summary>
    public string? ExecutionProfileId { get; set; }
    /// <summary> 可选覆盖执行节点运行参数键值 </summary>
    public Dictionary<string, string>? ExecutionParams { get; set; }
    /// <summary> 可选覆盖执行节点脚本语言（Python / PowerShell / Batch / DotNet） </summary>
    public ExecutionScriptKind? ExecutionScriptKind { get; set; }
    /// <summary> 可选覆盖执行节点内联脚本源码 </summary>
    public string? ExecutionScriptContent { get; set; }
    /// <summary> 可选覆盖执行节点超时时间（毫秒） </summary>
    public int? ExecutionTimeoutMs { get; set; }
    /// <summary> 可选覆盖行为节点黑板条件、意图或写入动作 </summary>
    public TemplateBehaviorOverride? BehaviorOverrides { get; set; }
}

public sealed class TemplateSeedEdge {
    public string SourceRefKey { get; set; } = string.Empty;
    public string TargetRefKey { get; set; } = string.Empty;
    public EdgeSemanticKind SemanticKind { get; set; } = EdgeSemanticKind.Normal;
    public EdgeBranchKind BranchKind { get; set; } = EdgeBranchKind.Default;
    public string? Label { get; set; }
}
