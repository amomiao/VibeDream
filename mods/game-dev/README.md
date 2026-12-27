# VibeDream 游戏开发工坊模组 (`game-dev` v4.0.0)

> **定位**：100% 领域通用的 2D / 3D / Web / Unity / Godot 游戏开发模组——结合「前端 Loop 0 视觉定调前置」与「后端 5 大工程架构底座」，并配套 **6 套可执行门禁脚本** 与 **5 套覆盖全场景的精品模板整合包**。

## v4.0 核心升级（对比 v2/v3）
1. **彻底去业务化与零断链**：剥离 v3 遗留的单项目私有剧情默认值，同时完整恢复被 v3 删掉的 `creative_anchor`、`art_tokens`、`media_toolchain`、`input_feel`、`playtest_scenarios` 与 `web_reference_capture`，全部老画布零断链打开。
2. **前端视觉前置**：新增 `hud_contract`（强制 `ScreenSpaceCamera` 消灭截屏盲区）与独立 Loop 0 早期抓拍门禁，未通过审美初审不进入重后端编码。
3. **后端架构大幅补厚**：新增 `arch_boundaries`（`.asmdef` 零引擎依赖分层）、`reuse_and_hub`（本地母仓/复用库零冲突策略）、`core_simulation`（世代句柄/空间索引/20Hz MSPT 弹性时钟）与 `perf_sample_gate`（实机帧率/0 报错门禁）。
4. **5 套全场景模板（均内置前向兼容 `subCanvases` 子画布声明 + 独立可挂载子画布包）**：
   - `game-dev-3d-strategy-qa`：中重度 3D 战略 / RTS 双轨前置工作台
   - `game-dev-web-to-engine-migration`：Web 原型视觉定调 → Unity/Godot 迁移复刻工坊
   - `game-dev-spiral-slice`：动作 / 探索 / 物理手感螺旋垂直切片工坊
   - `game-dev-rapid-web-prototype`：10 分钟极速 Web 可玩视觉初稿工坊
   - `game-dev-backend-qa-subcanvas`：【子画布挂载包】通用后端架构与实机验收闭环
