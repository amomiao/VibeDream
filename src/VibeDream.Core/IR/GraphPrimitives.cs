namespace VibeDream.Core.IR;

/// <summary> 画布节点硬编码原语类别（4 大基础容器原语 + 行为控制节点） </summary>
public enum NodePrimitiveKind {
    /// <summary> 文本容器（收 | 发，Look First 实时展示） </summary>
    TextContainer,

    /// <summary> 文件容器（仅发，依据扩展名自动多态为文本/图片/视频/音乐/源码文件） </summary>
    FileContainer,

    /// <summary> 执行容器（可配置收 | 发，原生通过 .bat/.ps1 完成 OS IO，执行后右侧拉出小尾巴） </summary>
    ExecutionContainer,

    /// <summary> 模块容器（文本大头 + 下缀 ConfigIR 矮窄小条目，支持折叠↔展开与每行独立收|发） </summary>
    ModuleContainer,

    /// <summary> 行为节点（借鉴 Momos.BehaviorTree，区分 True/False 出口分支与 Running 状态） </summary>
    BehaviorContainer
}

/// <summary> 文件容器基于扩展名自动嗅探的多态媒体子类型 </summary>
public enum FileMediaSubKind {
    Generic,
    Text,
    Image,
    Video,
    Audio,
    Code
}

/// <summary> 节点端口连接方向约束 </summary>
public enum PortDirection {
    None,
    InputOnly,
    OutputOnly,
    InputOutput
}

/// <summary> 连线视觉与逻辑语义 </summary>
public enum EdgeSemanticKind {
    /// <summary> 普通关联或数据传递（默认色） </summary>
    Normal,

    /// <summary> 强类型约束或实例指向类/Schema 定义（蓝色） </summary>
    TypeAssociation,

    /// <summary> 状态机/行为树控制流转边（支持 True/False 条件标签） </summary>
    StateTransition
}

/// <summary> 行为节点输出分支类别 </summary>
public enum EdgeBranchKind {
    Default,
    TrueBranch,
    FalseBranch
}

/// <summary> 模块容器的展示粒度 </summary>
public enum ModuleViewMode {
    AsClassShowMembers,
    AsModuleShowClasses
}

/// <summary> 行为节点控制拓扑类别（完整对齐 Momos.BehaviorTree 14 类节点 + State 兼容） </summary>
public enum BTControlKind {
    // 组合节点 (Composite — 5 种)
    Sequence,
    Selector,
    ReactiveSequence,
    ReactiveSelector,
    Parallel,

    // 修饰节点 (Decorator — 6 种)
    Inverter,
    Succeeder,
    Failer,
    Repeater,
    Cooldown,
    Timeout,

    // 叶子节点 (Leaf — 3 种)
    Condition,
    Action,
    SubTree,

    // 向下兼容旧版状态节点
    State
}

/// <summary> Parallel 并行节点成功/失败收敛策略（对齐 Momos.BehaviorTree.BTParallelPolicy） </summary>
public enum BTParallelPolicy {
    RequireAll,
    RequireOne
}

/// <summary> 行为节点及执行节点运行状态（紧凑枚举） </summary>
public enum BTExecutionState : byte {
    Inactive = 0,
    Running = 1,
    Success = 2,
    Failure = 3,
    Aborted = 4
}

/// <summary> 执行节点脚本运行器类型（支持 Python / DotNet / PowerShell / Batch） </summary>
public enum ExecutionScriptKind {
    PowerShell,
    Batch,
    Python,
    DotNet,
    ModDriver
}

/// <summary> 推进式 DAG 与状态机/行为树双范式标识 </summary>
public enum FlowParadigmKind {
    None,
    PipelineDag,
    BehaviorTree
}
