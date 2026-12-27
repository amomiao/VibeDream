using VibeDream.Core.IR;

namespace VibeDream.Core.Workspace;

/// <summary> 单工作区内的一张画布条目（支持嵌套树形结构，对齐 MDSet Studio 页面树） </summary>
public sealed class CanvasPageEntry {
    public string CanvasId { get; set; } = string.Empty;
    public string Title { get; set; } = "主画布";
    public string RelativePath { get; set; } = "canvases/main.json";
    public long CreatedAtMs { get; set; }
    public long UpdatedAtMs { get; set; }
    public List<CanvasPageEntry> Children { get; set; } = new();
}

/// <summary> 项目工作目录总清单 (*.vibedream &amp; manifest.json) — 声明项目启用的模组、多画布树与模板来源 </summary>
public sealed class VibeProjectManifest {
    public int SchemaVersion { get; set; } = 3;
    public string ProjectId { get; set; } = string.Empty;
    public string Title { get; set; } = "未命名工作台";
    public string Description { get; set; } = string.Empty;
    public string TemplateId { get; set; } = "blank";

    /// <summary> 本项目已启用的模组 ID 列表（仅启用的模组节点可在画布中被调用） </summary>
    public List<string> EnabledMods { get; set; } = new() { "core" };

    /// <summary> 受控只读外部目录白名单（仅放行 core.file.text / core.file.image 只读热读取，写操作与脚本执行仍严守 workspaceRoot） </summary>
    public List<string> AllowedReadOnlyRoots { get; set; } = new();

    /// <summary> 当前激活画布 ID </summary>
    public string ActiveCanvasId { get; set; } = string.Empty;

    /// <summary> 工作区内包含的多张画布树 </summary>
    public List<CanvasPageEntry> Canvases { get; set; } = new();

    public long CreatedAtMs { get; set; }
    public long UpdatedAtMs { get; set; }
}

/// <summary> 打开或创建工作区返回句柄 </summary>
public sealed class WorkspaceOpenResult {
    public string RootDir { get; set; } = string.Empty;
    public string ProjectFilePath { get; set; } = string.Empty;
    public string ManifestPath { get; set; } = string.Empty;
    public string GraphPath { get; set; } = string.Empty;
    public string ActiveCanvasId { get; set; } = string.Empty;
    public VibeProjectManifest Manifest { get; set; } = new();
    public CanvasGraphIR Graph { get; set; } = new();
}

/// <summary> Unity Hub 风格最近项目列表条目 </summary>
public sealed class RecentProjectEntry {
    public string ProjectId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string RootDir { get; set; } = string.Empty;
    public string ProjectFilePath { get; set; } = string.Empty;
    public string TemplateId { get; set; } = "blank";
    public bool Pinned { get; set; }
    public int NodeCount { get; set; }
    public int CanvasCount { get; set; }
    public int EnabledModCount { get; set; }
    public long LastOpenedAtMs { get; set; }
}
