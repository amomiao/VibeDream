---
name: vibedream-mod-authoring
description: >-
  Use this skill when creating, expanding, debugging, or testing VibeDream Mods (mods/<modId>/mod.toml), execution scripts (.ps1/.bat), ConfigIR module node extensions, Momos.BehaviorTree custom behavior nodes, or Template Packs (mods/templates/*.template.json) for VibeDream Studio.
---

# VibeDream Mod 与模板整合包编写 Skill

**适用版本**：VibeDream 2.0（.NET 8 WPF + WebView2 + React 18 + ConfigIR + `vibedream.exe` CLI）  
**权威源码溯源**：`src/VibeDream.Core/Mods/ModRegistryController.cs`、`ModManifestModels.cs`、`PrototypeFactoryHelper.cs`、`src/VibeDream.Core/Execution/ShellProcessDriver.cs`、`PipelineDagRunner.cs`、`BehaviorTreeRunner.cs`、`src/vibedream-web/src/lib/nodeCatalogTree.ts`

---

## 1. 核心设计原则（写 Mod 前必读）

1. **Core 硬编码原语 vs Mod 软配置多态**：
   - 程序本体 `core` 包只硬编码 **5 类容器原语**（`TextContainer`、`FileContainer`、`ExecutionContainer`、`ModuleContainer`、`BehaviorContainer`）及 14 类 `Momos.BehaviorTree` 行为树基础节点。
   - **所有外部 Mod 均通过声明式 `mod.toml` + 可执行脚本（`.ps1` / `.bat`）对这 5 类原语进行多态特化**，无需重新编译 C# 或前端代码。
2. **复用靠执行节点，定值靠模块节点**：
   - **可复用能力（视频生成、文本加工、FFmpeg 剪辑、Python/ComfyUI/外部 CLI 调用）**：一律继承 `ExecutionContainer`，通过脚本完成本机 OS IO，执行后自动在节点右侧拉出「产物小尾巴（`TailAttachmentIR`）」并记录进 `TailHistory` 支持拖尾弹窗切换多份结果。
   - **定制化数据结构（类定义、配置表映射）**：继承 `ModuleContainer`，随存档在 `modules/*.ir` 独立持久化（ConfigIR 6 种 `NodeTypeFlag`：`Null / Boolean / Number / String / Object / Array`），成员槽位指向类型定义时使用 `edge_semantic = "TypeAssociation"`（蓝色关联线）。
3. **禁止强行绑定参考媒体用途**：
   - 对于视频/多模态执行节点，输入槽应命名为通用自由参考（如 `参考媒体 1/2/3`），**严禁把某张参考图写死为“仅首帧”或“仅角色图”**；具体用途由用户在执行节点下方悬浮 Composer 的提示词中通过 `@素材名` 自由编排。
4. **项目级隔离原则**：
   - Mod 默认不污染其他项目；仅当项目的 `manifest.json` 中 `enabledMods` 包含该 `modId` 时，其声明的节点原型才会出现在右键「模组节点 ▸」与顶部 Ribbon「节点」多级菜单中（`core` 锁定永不可禁用）。

---

## 2. 目录扫描规则与标准文件布局

### 2.1 Mod 与模板搜索根路径
`CanvasBridgeController` 按顺序扫描两个目录（后扫描的用户目录同 `modId` 可覆写内置目录）：
1. **内置模组目录（`sourceScope = "builtin"`）**：`<AppDir>/mods/`（开发态为仓库根 `mods/`，发布态为 `dist/VibeDreamDesktop/mods/`）
2. **用户扩展模组目录（`sourceScope = "user"`）**：`%USERPROFILE%\Documents\VibeDream\mods\`（可在设置中随数据根目录迁移）
3. **模板整合包目录**：上述任意搜索根下的 `templates/*.template.json`

### 2.2 标准 Mod 目录结构

```text
mods/
├── my-mod/                        # 文件夹名建议与 [mod].id 一致（kebab-case）
│   ├── mod.toml                   # [必需] UTF-8 无 BOM，由 ConfigIR TommoAdapter 解析
│   └── scripts/                   # [可选] 外部脚本目录（推荐放独立脚本而非把长脚本塞进 inline_script）
│       ├── run_task.ps1           # PowerShell 5.1 兼容脚本（UTF-8 无 BOM）
│       └── call_ffmpeg.bat        # Batch 脚本（推荐 ANSI/GBK + chcp 936 >nul）
└── templates/
    └── my-workflow.template.json  # [可选] 配套模板整合包（声明依赖的 requiredMods 与初始图）
```

---

## 3. `mod.toml` 完整字段契约（严格对齐 `ModRegistryController.cs`）

### 3.1 `[mod]` 元数据节（必需）

| 字段 | 类型 | 必需 | 默认值 | 说明 |
| --- | --- | --- | --- | --- |
| `id` | String | 是 | 文件夹名 | 模组全局唯一 ID（推荐小写短横线，如 `text-alchemy`，禁止使用 `core`） |
| `name` | String | 是 | 文件夹名 | 模组管理页与二级菜单显示的友好名称 |
| `version` | String | 否 | `"1.0.0"` | 语义化版本号 |
| `author` | String | 否 | `"Community"` | 作者名 |
| `description` | String | 否 | `""` | 模组详情页说明文案 |
| `tags` | String[] | 否 | `[]` | 搜索与标签筛选用（如 `["video", "ffmpeg"]`） |
| `dependencies` | String[] | 否 | `[]` | 前置依赖的其他 `modId` 列表（供管理页提示） |
| `conflicts_with` | String[] | 否 | `[]` | 冲突的 `modId` 列表（供管理页提示） |

### 3.2 `[[nodes]]` 节点原型数组（可声明多个）

| 字段 | 类型 | 默认值 | 允许枚举 / 说明 |
| --- | --- | --- | --- |
| `id` | String | *(必需)* | 全局唯一原型 ID，规范为 `<modId>.<node_key>`（如 `text-alchemy.word_stats`） |
| `display_name` | String | `id` | 画布菜单与新建节点默认标题（保持简洁，避免括号冗余解释） |
| `description` | String | `""` | 节点简介（悬浮 Tooltip 与摘要） |
| `category` | String | `modId` | 节点分类名（用于在多级菜单中归类） |
| `extends` | String | `"ExecutionContainer"` | `TextContainer` \| `FileContainer` \| `ExecutionContainer` \| `ModuleContainer` \| `BehaviorContainer` |
| `flow_mode` | String | `"PipelineDag"` | `None` \| `PipelineDag` \| `BehaviorTree` |
| `accent_color` | String | `"#4F8CFF"` | 十六进制色值（菜单圆点与强调色） |
| `allow_tail_attachment` | Boolean | `true` | 是否允许执行后右侧拉出产物小尾巴 |
| `expandable` | Boolean | `false` | 模块节点是否支持展开子图 |
| `auto_match_extensions` | String[] | `[]` | 关联文件扩展名列表（如 `[".cs", ".json"]`） |
| `script_kind` | String | `"PowerShell"` | `PowerShell` \| `Batch` \| `ModDriver` |
| `script_file` | String | `null` | 相对本 Mod 目录的脚本路径（如 `"scripts/word_stats.ps1"`），加载时自动读入 |
| `inline_script` | String | `null` | 内联脚本文本（若同时提供 `script_file` 且文件存在，以 `script_file` 为准） |
| `behavior_kind` | String | `null` | 仅 `BehaviorContainer` 生效，支持全部 14 种 `Momos.BehaviorTree`：`Sequence` / `Selector` / `ReactiveSequence` / `ReactiveSelector` / `Parallel` / `Inverter` / `Succeeder` / `Failer` / `Repeater` / `Cooldown` / `Timeout` / `Condition` / `Action` / `SubTree`（及兼容 `State`） |

### 3.3 `[[nodes.slots]]` 节点内部槽位数组（可选）

| 字段 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `id` | String | `"slot_N"` | 槽位唯一键（运行脚本时作为 `inputs[i].slotId` 传入） |
| `name` | String | `"参数 N"` | 槽位显示名 |
| `direction` | String | `"input"` | `"input"`（仅收）\| `"output"`（仅发）\| `"inout"`（收发） |
| `data_type` | String | `"String"` | ConfigIR 类型（`Null`/`Boolean`/`Number`/`String`/`Object`/`Array`）或媒体类型（`Image`/`Video`/`Audio`） |
| `accept_types` | String[] | `[]` | 允许接入类型提示（如 `["image", "video"]`、`["text", "any"]`） |
| `edge_semantic` | String | `"Normal"` | `"Normal"` \| `"TypeAssociation"`（蓝色类型关联线）\| `"StateTransition"` |
| `default_value` | String | `null` | 模块节点成员默认预览值 |

> [!WARNING]
> **ConfigIR TOML 解析注意事项**：
> - `mod.toml` 由项目内置 `ConfigIR` 的 `TommoAdapter` 解析，**务必使用标准 `[[nodes]]` / `[[nodes.slots]]` 表格语法**，不要在字符串数组内写尾逗号，不要使用复杂的嵌套 Inline Table `{ a = { b = 1 } }`。
> - `mod.toml` 必须保存为 **UTF-8 无 BOM**。
> - 若解析失败，不会静默吞错：引擎会将具体行错写入 `ModRegistryController.LoadIssues`，可在软件内 **模组管理页顶部诊断横幅** 直接查看报错路径与原因。

---

## 4. 执行节点脚本 IO 契约（PowerShell 5.1 & Batch）

当用户运行一个 `ExecutionContainer` 节点（单节点运行或 DAG 拓扑推进）时，`PipelineDagRunner` + `ShellProcessDriver` 会为其创建独立运行目录 `<WorkspaceRoot>/.runtime/runs/<nodeId>/` 与输出目录 `out/`，并注入以下 **4 个标准环境变量**：

| 环境变量 | 含义 |
| --- | --- |
| `VIBEDREAM_INPUT_JSON` | 本次运行自动聚合的上游输入 JSON 文件绝对路径（`run_input.json`） |
| `VIBEDREAM_OUTPUT_DIR` | 本次运行的产物输出目录绝对路径（`out/`），**必须在此写入 `run_output.json` 或产物文件** |
| `VIBEDREAM_NODE_ID` | 当前正在执行的 `nodeId` |
| `VIBEDREAM_WORKSPACE_ROOT` | 当前 VibeDream 工作区根目录绝对路径 |

### 4.1 输入契约：`run_input.json` 结构

```json
{
  "nodeId": "node_a1b2c3d4e5",
  "title": "文本字数与词频分析",
  "workspaceRoot": "C:\\Users\\Demo\\Documents\\VibeDream\\workspaces\\MyProj",
  "blackboard": {
    "ready": "true"
  },
  "inputs": [
    {
      "slotId": "source_text",
      "sourceNodeId": "node_001",
      "sourceTitle": "脚本草稿",
      "kind": "textContainer",
      "textValue": "上游文本或上游执行小尾巴的文本内容",
      "fileAbsolutePath": null
    },
    {
      "slotId": "ref_media_1",
      "sourceNodeId": "node_002",
      "sourceTitle": "首帧.png",
      "kind": "image",
      "textValue": "",
      "fileAbsolutePath": "C:\\Users\\Demo\\Documents\\VibeDream\\workspaces\\MyProj\\assets\\ref_01.png"
    }
  ]
}
```

> 提示：若上游是另一个执行节点，引擎会**自动采集其右侧当前激活的「小尾巴」产物**（`TailAttachment.TextPreview` 与 `TailAttachment.FileRelativePath` 解析后的绝对路径），因此多段执行节点可直接串联！

### 4.2 输出契约：`run_output.json` 与自动小尾巴规则

脚本退出码为 **`0`** 视为成功，非 `0` 视为失败。成功时 `ShellProcessDriver` 按以下优先级构建右侧小尾巴（并自动追加进 `TailHistory` 支持拖尾弹窗多结果切换）：

1. **优先读取 `%VIBEDREAM_OUTPUT_DIR%\run_output.json`**（推荐！可控度最高）：
   ```json
   {
     "outputKind": "text",
     "title": "分析报告 (128 字)",
     "textPreview": "这里写展示在拖尾卡片里的摘要文本",
     "fileRelativePath": ".runtime/runs/node_xxx/out/result.png",
     "mimeType": "image/png"
   }
   ```
   - `outputKind` 常用值：`"text"` \| `"image"` \| `"video"` \| `"audio"` \| `"file"`
   - 若产出图片/视频等文件，务必填写**相对于 `VIBEDREAM_WORKSPACE_ROOT` 的正斜杠路径** `fileRelativePath`，桌面端将通过 `vibedream://asset/...` 安全协议直接在节点与拖尾中渲染缩略图！
2. **回退策略 A（无 `run_output.json` 但输出了产物文件）**：自动取 `VIBEDREAM_OUTPUT_DIR` 中首个非 `run_output.json` 文件挂载为文件小尾巴。
3. **回退策略 B（仅打印标准输出）**：自动将 `stdout` 文本封装为文本小尾巴。

### 4.3 PowerShell 5.1 黄金脚本模板（防中文乱码 / 防 PS7 语法报错）

> **强制铁律**：Windows 原生 `powershell.exe` 是 **PowerShell 5.1**！
> - **禁止**使用 `&&`、`||`、`??`、`?:` 三元运算符。
> - **禁止**用 `Set-Content -Encoding UTF8`（PS5.1 会写出带 BOM 的 JSON），写 `run_output.json` 一律用 `[System.IO.File]::WriteAllText(..., [System.Text.UTF8Encoding]::new($false))`。
> - 仓库里的 `.ps1` 源码保持 **UTF-8 无 BOM**（`ShellProcessDriver` 执行时会自动为临时运行副本补 UTF-8 BOM 以确保中文字符串字面量无乱码）。

```powershell
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

# 1. 读取上游输入载荷
$payload = Get-Content -LiteralPath $env:VIBEDREAM_INPUT_JSON -Raw -Encoding UTF8 | ConvertFrom-Json
$texts = @()
$files = @()
foreach ($item in $payload.inputs) {
    if ($null -ne $item.textValue -and $item.textValue.Length -gt 0) {
        $texts += [string]$item.textValue
    }
    if ($null -ne $item.fileAbsolutePath -and (Test-Path -LiteralPath $item.fileAbsolutePath)) {
        $files += [string]$item.fileAbsolutePath
    }
}

# 2. 执行你的业务逻辑（也可在此调用 python / ffmpeg / curl / 本地模型 CLI）
$summary = "收到文本 $($texts.Count) 段、文件 $($files.Count) 个 | 时间 $(Get-Date -Format 'HH:mm:ss')"

# 3. 写出标准 run_output.json（UTF-8 无 BOM）
$outObj = @{
    outputKind  = 'text'
    title       = '处理产物'
    textPreview = $summary
}
$outPath = Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($outPath, ($outObj | ConvertTo-Json -Depth 6), $utf8NoBom)

# 4. 实时日志（前端运行日志实时流接收）
Write-Output $summary
```

### 4.4 Batch (`.bat`) 调用外部工具模板（如 FFmpeg / Python）

```bat
@echo off
chcp 936 >nul
echo [MyMod] 正在调用外部脚本...
python "%~dp0worker.py" "%VIBEDREAM_INPUT_JSON%" "%VIBEDREAM_OUTPUT_DIR%"
if errorlevel 1 (
    echo [MyMod] 执行失败，退出码 %ERRORLEVEL% 1>&2
    exit /b %ERRORLEVEL%
)
echo [MyMod] 执行完成
exit /b 0
```

---

## 5. 三类典型 Mod 完整范例

### 范例 A：可执行外部 CLI / 媒体工具 Mod（`ExecutionContainer`）

```toml
[mod]
id = "ffmpeg-kit"
name = "FFmpeg 本地音视频工具箱"
version = "1.0.0"
author = "YourName"
description = "调用本机 FFmpeg 进行视频抽帧、格式转换与音频分离。"
tags = ["video", "audio", "ffmpeg"]

[[nodes]]
id = "ffmpeg-kit.extract_frame"
display_name = "提取视频首帧"
description = "截取上游视频第 1 秒画面并输出 PNG 图片小尾巴"
category = "视频处理"
extends = "ExecutionContainer"
flow_mode = "PipelineDag"
accent_color = "#8B5CF6"
allow_tail_attachment = true
script_kind = "PowerShell"
script_file = "scripts/extract_frame.ps1"

[[nodes.slots]]
id = "source_video"
name = "源视频"
direction = "input"
data_type = "Video"
accept_types = ["video"]
```

### 范例 B：ConfigIR 架构模块扩展 Mod（`ModuleContainer`）

```toml
[mod]
id = "game-data-schema"
name = "游戏数值表 Schema 模组"
version = "1.0.0"
author = "YourName"
description = "提供可绑定存档 .ir 的角色/技能模块节点，支持蓝色类型关联线。"
tags = ["schema", "configir"]

[[nodes]]
id = "game-data-schema.skill_def"
display_name = "技能配置模块"
description = "定义技能 ID、冷却与效果列表，成员条目可独立收发"
category = "数值表"
extends = "ModuleContainer"
flow_mode = "None"
accent_color = "#06B6D4"
expandable = true
auto_match_extensions = [".ir"]

[[nodes.slots]]
id = "skill_id"
name = "SkillId"
direction = "inout"
data_type = "String"
default_value = "SK_001"

[[nodes.slots]]
id = "cooldown"
name = "CooldownSec"
direction = "inout"
data_type = "Number"
default_value = "3.5"

[[nodes.slots]]
id = "effects"
name = "Effects"
direction = "inout"
data_type = "Array"
edge_semantic = "TypeAssociation"
```

### 范例 C：自定义行为树节点 Mod（`BehaviorContainer`）

```toml
[mod]
id = "qa-guard-bt"
name = "自动化质检行为树节点"
version = "1.0.0"
author = "YourName"
description = "基于 Momos.BehaviorTree 扩展的质检守卫与重试节点。"
tags = ["behavior-tree", "qa"]

[[nodes]]
id = "qa-guard-bt.score_check"
display_name = "评分门禁"
description = "判断黑板 score 是否达标，区分 True/False 分支"
category = "质检守卫"
extends = "BehaviorContainer"
flow_mode = "BehaviorTree"
accent_color = "#FACC15"
behavior_kind = "Condition"

[[nodes]]
id = "qa-guard-bt.retry_loop"
display_name = "自动抽卡重试"
description = "使用 Repeater 修饰器重复尝试子分支"
category = "质检守卫"
extends = "BehaviorContainer"
flow_mode = "BehaviorTree"
accent_color = "#FB923C"
behavior_kind = "Repeater"
```

---

## 6. 配套模板整合包（`*.template.json`）编写规范

模板整合包类似 PCL2 的整合包概念：声明一个开箱即用的工作流需要**自动启用哪些 Mod**，以及**初始化画布的默认节点与连线**。文件放在 `mods/templates/<templateId>.template.json`：

```json
{
  "templateId": "ffmpeg-starter",
  "name": "FFmpeg 视频抽帧模板",
  "description": "自动启用 ffmpeg-kit 模组，预置视频输入与首帧提取管线。",
  "category": "视频工作流",
  "requiredMods": ["core", "ffmpeg-kit"],
  "seedNodes": [
    {
      "refKey": "v_in",
      "prototypeId": "core.file.video",
      "title": "待处理视频",
      "x": 80,
      "y": 140
    },
    {
      "refKey": "extract",
      "prototypeId": "ffmpeg-kit.extract_frame",
      "title": "提取视频首帧",
      "x": 500,
      "y": 140
    }
  ],
  "seedEdges": [
    {
      "sourceRefKey": "v_in",
      "targetRefKey": "extract",
      "semanticKind": "normal",
      "branchKind": "default",
      "label": ""
    }
  ]
}
```

- `seedEdges[].semanticKind` 可选：`"normal"` \| `"typeAssociation"` \| `"stateTransition"`
- `seedEdges[].branchKind` 可选：`"default"` \| `"trueBranch"` \| `"falseBranch"`

---

## 7. 前端菜单与交互自动联动说明

无需改动任何前端代码，只要 `mod.toml` 被成功加载且当前项目启用了该模组：
1. **右键画布菜单** → 自动出现在 `模组节点 ▸ <mod.name> ▸ <node.display_name>`（零间隙防抖三级级联菜单）。
2. **顶部 Ribbon「节点」页签** → 自动出现在 `扩展模组 → 模组节点 ▾ → <mod.name> ▸ <node.display_name>`。
3. **模组与模板管理页** → 自动展示版本、作者、标签、磁盘占用、包含节点数、依赖/冲突提示，并支持批量启用/禁用与一键打开模组文件夹。
4. **执行节点专属悬浮 Composer** → 选中你的 `ExecutionContainer` 节点时，正下方自动弹出 Updream 风格暗色 Composer（支持上游图片/视频真缩略图、3–10 行变长指令框、配置文件切换、复制为新配置文件、运行按钮）；多次运行产生的结果自动收纳进右侧小尾巴的「结果 X/Y ▾」弹窗切换器。

---

## 8. Mod 上线自检清单（Verification Checklist）

编写完新 Mod 后，按以下 4 步逐一验证：

1. **零加载错误校验**：打开 VibeDream → 「模组管理」→ 点击「刷新」，确认顶部**无**诊断错误横幅（`ModRegistryController.LoadIssues.Count == 0`），你的模组出现在列表中且节点数量正确。
2. **项目级隔离校验**：未启用该模组时，右键菜单与「节点」页签**不应**出现其节点；启用后立即出现且不会打乱当前列表排序。
3. **真实脚本 IO 校验**：拖入上游文本/媒体连线到你的执行节点，点击运行：
   - 确认退出码 `0`、节点右上角状态变为「已执行」、右侧拉出不透明产物小尾巴；
   - 连续运行 2 次，点击拖尾「结果 2/2 ▾」确认弹窗可自由切换历史结果。
4. **（若为内置 Mod）补齐自动化单测**：在 `tests/VibeDream.Core.Tests/CoreWorkbenchTests.cs` 断言 `registry.TryGetMod("<modId>", out _)` 与脚本实测执行通过，然后运行根目录 `FastVerify.bat` 确保全绿。
