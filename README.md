# VibeDream Studio

VibeDream Studio 是一个本地优先的通用节点画布工作台，基于 **.NET 8（WPF + WebView2）** 与 **React 18 + TypeScript + Vite** 构建，支持多画布工作区（`*.vibedream`）、DAG 执行流、行为树（BehaviorTree）、ConfigIR 模块节点以及可扩展模组（`mods/`）与整合包模板（`templates/`）。

## 目录结构

```text
VibeDream/
├── lib/
│   └── ConfigIR/                  # 内置 ConfigIR 及其依赖 DLL，clone 后可直接编译
│       ├── ConfigIR.dll
│       ├── AngleSharp.dll
│       └── AngleSharp.Css.dll
├── mods/                          # 模组目录（各模组离散维护自己的 templates/）
│   ├── config-studio/             # ConfigIR 配置工程工作台模组
│   ├── game-dev/                  # 游戏开发全链路模组
│   └── video-gen/                 # AI 多媒体模组
├── templates/                     # 内置基础模板与全局技术栈模板（归属 core）
├── src/
│   ├── VibeDream.Core/            # 核心 IR、模组注册表、执行驱动、工作区与布局引擎
│   ├── VibeDream.Desktop/         # WPF + WebView2 桌面宿主
│   ├── VibeDream.Cli/             # 面向 AI Agent 与自动化的 CLI（vibedream.exe）
│   ├── VibeDream.Launcher/        # 零黑框单文件启动器
│   └── vibedream-web/             # React + TypeScript + Tailwind 前端
├── tests/
│   ├── VibeDream.Core.Tests/      # Core xUnit 测试
│   └── VibeDream.Cli.Tests/       # CLI 端到端 xUnit 测试
├── FastVerify.bat                 # 一键全栈自检（Biome + tsc + Vitest + Core/CLI 测试）
└── BuildRelease.bat               # 一键发布 Desktop + CLI + Launcher 到 dist/
```

## 关于 `ConfigIR.dll`

仓库已自带以下预编译依赖，位于 `lib/ConfigIR/`：

- `ConfigIR.dll`
- `AngleSharp.dll`
- `AngleSharp.Css.dll`

`src/VibeDream.Core/VibeDream.Core.csproj` 会自动判断：

- 若本地存在 `F:\1_Project\0Module\ConfigIR\ConfigIR.csproj`，使用源码 `ProjectReference`；
- 否则自动回退到仓库内 `..\..\lib\ConfigIR\ConfigIR.dll`（及 `AngleSharp.dll`、`AngleSharp.Css.dll`）。

因此，**直接 `git clone` 本仓库后即可编译与运行测试，无需额外配置外部 `ConfigIR` 源码路径。**

## 环境要求

- **.NET 8 SDK**
- **Node.js**（用于前端 `src/vibedream-web` 构建与校验）
- **Windows + WebView2 Runtime**（仅运行 `VibeDream.Desktop` 桌面宿主时需要；`VibeDream.Core` 与 `VibeDream.Cli` 可跨平台编译与运行）

## 快速开始

### 1. 全栈验证（推荐）

Windows 下可直接运行：

```bat
FastVerify.bat
```

该脚本依次执行：
1. 前端 `biome check src` 与 `tsc --noEmit`
2. 前端 `vitest run` 与 `vite build`
3. C# 解决方案编译（`VibeDream.sln`）
4. `VibeDream.Core.Tests` 与 `VibeDream.Cli.Tests` xUnit 测试

### 2. 发布构建

```bat
BuildRelease.bat
```

构建产物输出至：
- 启动器：`VibeDreamLauncher.exe`
- 桌面端：`dist\VibeDreamDesktop\VibeDreamDesktop.exe`
- CLI 桥接：`dist\VibeDreamCli\vibedream.exe`

发布时会自动将根目录 `templates/` 与 `mods/` 一并同步到 `dist\VibeDreamDesktop\` 和 `dist\VibeDreamCli\`。

### 3. CLI 常用命令

```bash
# 查看可用模板（含根 templates/ 与 mods/<modId>/templates/）
dist/VibeDreamCli/vibedream.exe template list

# 面向 AI Agent 查看 CLI 帮助
dist/VibeDreamCli/vibedream.exe help --for-agent
```
