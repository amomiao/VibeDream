# VibeDream 2.0 通用 VIBE 节点工作台 — 验收清单 (AcceptanceChecklist)

> **架构版本**：WPF (.NET 8) + WebView2 + React 18 / Tailwind CSS / Zustand + ConfigIR 直连 + Agent CLI
> **交付日期**：2026-12-22
> **执行员工**：`1` 号员工 · 织梦 (DreamWeaver)

---

## 一、历史原型归档与工程基座

- [ ]通过 [ ]待改 **A1. V1 视频特化原型安全归档**：原纯前端视频特化方案完整保留至 `.vibe/Archive/VideoPrototype_V1/`（附 `ARCHIVE_README.md`），根目录已重建为 `VibeDream.sln`（含 `Core / Desktop / Cli / Launcher / Core.Tests / Cli.Tests`）。
- [ ]通过 [ ]待改 **A2. ConfigIR 项目级直连**：`VibeDream.Core.csproj` 已直接通过 `<ProjectReference>` 联动 `F:\1_Project\0Module\ConfigIR\ConfigIR.csproj`，同步支撑 `mod.toml` 解析与模块节点 `.ir` 冷数据读写。
- [ ]通过 [ ]待改 **A3. 一键验证与发布构建**：根目录双击 `FastVerify.bat` 可全栈校验前端+后端+CLI；双击 `BuildRelease.bat` 可产出 `VibeDreamLauncher.exe`、`dist/VibeDreamDesktop/VibeDreamDesktop.exe` 与 `dist/VibeDreamCli/vibedream.exe`。

---

## 二、WPF-WebView2 桌面壳与交互铁律

- [ ]通过 [ ]待改 **B1. 保留 Windows 原生标题栏**：双击 `VibeDreamLauncher.exe` 零黑框唤起桌面窗口，完整保留系统最小化/最大化/关闭按钮及 Windows 贴靠分屏。
- [ ]通过 [ ]待改 **B2. Microsoft Office Fluent 2 双模式 Ribbon**：顶部功能区支持 `文件(Backstage) / 开始 / 节点 / 运行 / 模组 / 视图`，并可在经典模式 (`84px`) 与紧凑模式 (`46px`) 之间切换（无隐藏模式）。
- [ ]通过 [ ]待改 **B3. 快捷键与专注模式**：
  - `Ctrl+Shift+F` / 底部状态栏按钮可**双向进出专注模式**；
  - `F1` 打开快速参数面板（不劫持 `Tab`）；
  - `Ctrl+F` 在右上角唤起 Chrome 风格浮动查找定位条；
  - `Alt` 展示 2~3 字母全局快捷键徽章（Keytips）；
  - 状态栏支持 5 域独立 DPI 缩放（Ribbon / 侧栏 / 图标 / 画布UI / 编辑器）与深浅主题即时切换。
- [ ]通过 [ ]待改 **B4. 数据根物理隔离与单文件归档**：在 Backstage 文件视图可配置 `DataRootDir`（默认 `C:\VibeDreamData`），支持运行时工作目录保存与 `.vibedream.zip` 单文件导出/导入。

---

## 三、Updream 画布美学与四大基础节点原语 (`节点设计.md`)

- [ ]通过 [ ]待改 **C1. Updream 风格沉浸式暗色点阵画布**：
  - 保留 Updream 圆角暗色玻璃胶囊、柔和微光描边、顶部居中 C 态悬浮工具条、左下角可折叠 SVG 缩略图、底部居中缩放/适应/工具切换胶囊与右下角 AI Agent 胶囊。
  - 中键/Space 拖拽平移、滚轮鼠标中心缩放、框选多选、`Ctrl+Z/Y` 撤销重做、右键菜单就地创建节点。
- [ ]通过 [ ]待改 **C2. 三态渐进披露 (A/B/C 态)**：
  - **A 态（无操作）**：仅显示顶部标题栏 + 主体内容框，零句柄零铅笔零悬浮栏；
  - **B 态（鼠标悬浮）**：浮现标题改名铅笔、左右 `+` 连接句柄（文件节点仅右侧 `+`）、文件替换图标；
  - **C 态（点击选中）**：高亮边框并唤起顶部居中圆角胶囊操作栏（边框色彩 / `A-` / `A+` / 编辑 / 执行或下载）。
- [ ]通过 [ ]待改 **C3. 文字节点 (`TextContainer`)**：收|发，支持 C 态字号缩放、节点内直接编辑以及双击唤起详细 Markdown 文本编辑窗口。
- [ ]通过 [ ]待改 **C4. 文件节点 (`FileContainer` — 严格“仅发”)**：
  - 仅右侧具备 `+` 发送句柄，尝试向文件节点拖入输入连线会被严格拦截并提示；
  - 支持文本、图片、视频（A 态小窗内嵌播放条）、音频（Canvas 声波波形取代视频帧预览）四种子形态；
  - 支持拖拽本地文件进入画布自动匹配后缀创建节点，外部修改文件自动计算 SHA-256 提示刷新。
- [ ]通过 [ ]待改 **C5. 执行节点 (`ExecutionContainer` + 右侧“小尾巴”)**：
  - 可配置收|发端口、`.ps1` / `.bat` 脚本内容与超时；
  - 点击运行后真实执行本地脚本，自动在节点右侧拉出带指向箭头的独立“小尾巴”卡片 (`TailAttachment`)，并可继续向后连线传递给下游执行节点。
- [ ]通过 [ ]待改 **C6. 模块节点 (`ModuleContainer` + ConfigIR 独立 `.ir` 存档)**：
  - 严格呈现“宽文本大头 + 下缀矮窄 ConfigIR 小条目”视觉结构，每行自带独立收|发连接句柄；
  - 支持 ConfigIR 六大基础类型 (`Null / Boolean / Number / String / Object / Array`)，`Object/Array` 默认走蓝色 `TypeAssociation` 关联线；
  - 每个模块节点的 `.ir` 文件直接保存在项目存档 `modules/<nodeId>.ir` 中，弹窗可可视化编辑字段或直接编辑原生 `.ir` 冷数据文本。
- [ ]通过 [ ]待改 **C7. 行为树/状态机节点 (`BehaviorContainer`)**：
  - 显式区分绿色 `True` 与红色 `False` 双出口分支边；
  - 支持读写图级 Blackboard 黑板，点击“执行行为树”可单步高亮追踪命中的分支路径。

---

## 四、模组/模板管理器与自定义测试模组 (`text-alchemy`)

- [ ]通过 [ ]待改 **D1. 模板/模组管理器弹窗**：点击顶部 Ribbon「模组」页签或左侧资源管理器入口可打开双标签管理器：
  - **已安装模组列表**：展示 `core` 及 4 个 TOML 扩展模组 (`text-alchemy` / `video-gen` / `code-arch` / `ai-fsm-bt`)，支持项目级启停开关（关闭后其节点原型立即从创建菜单与侧栏隐藏）及热重载扫描；
  - **模板整合包列表**：展示 5 套开箱即用模板（空白 / 文本炼金术演示 / C# 代码架构 / 行为树状态机 / 视频创作工作流），一键按模板新建项目并自动启用所需模组。
- [ ]通过 [ ]待改 **D2. 自定义测试模组 `text-alchemy` 端到端实测**：
  - 使用「文本炼金术演示整合包」创建项目，点击「运行 DAG」，`word_stats.ps1` → `case_transform.ps1` 真实串联执行，两节点右侧均自动拉出中文分析结果小尾巴。
- [ ]通过 [ ]待改 **D3. AI Agent 命令行桥 (`vibedream.exe`)**：
  - 运行 `dist\VibeDreamCli\vibedream.exe help --for-agent` 输出完整速查；
  - 支持 `ws / mod / template / node / edge / module-ir / run dag|bt / explain` 全链路 UTF-8 JSON 操控。

---

## 五、用户批注栏

> （请在此记录您的验收意见、需微调的视觉细节或下一阶段扩展需求）
>
> - 批注 1：
> - 批注 2：
