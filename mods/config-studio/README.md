# ConfigIR 配置工坊模组 (`config-studio`)

将 `ConfigTool` 与原生 `ConfigIR.dll` 的核心能力带入 VibeDream Studio 画布，落地经过 `Millenaire`（3,968 文件 / 1,683 JSON）压力测试验证的 **「三段式混合更优工作流 + 便利翻译可视化」**：

## 一、三段式混合工作流（推荐）

1. **第 1 段 · 智能反推探全集**
   - `config-studio.scan_index`：只读扫描目录，按路径模式自动聚类（如 `cultures/*/buildings`）。
   - `config-studio.aggregate`：
     - 默认开启 `exclude_noise_mode = "i18n_and_meta"`，跳过 `languages/` / `_docs/` / `_reference/` / `_templates/` 等噪音目录；
     - 默认开启 `ignore_comment_keys = true`，剔除 `_comment` / `_*_note` / `_*_default` 文档键并自动挂载为对应字段的 `vibe.desc` 译注；
     - 默认开启 `map_collapse_threshold = 24`，将高度同质的动态字典（如 `traded_goods.json`、`foreign_merchant_stock`）折叠为紫靛色 `字典` (`Map<K,V>`) 摘要槽位，杜绝 24,000px 超高单卡；
     - 默认开启 `auto_translate = true`，加载内置 [common_zh_cn.json](glossary/common_zh_cn.json) 与词根拼译自动注入 `vibe.label` 中文译名，**底层原键零篡改**。
2. **第 2 段 · 官方模板/源码锚点对照**
   - CLI：`vibedream configir anchor-diff --template <template.json> --giant <giant.ir> [--out-dir <dir>]`
   - 显式对比「官方骨架模板 vs 真实全量实例」，防止纯正推漏掉历史兼容字段。
3. **第 3 段 · 门禁分流与安全回写**
   - 聚合自动写入黑板 `hasTypeConflict`，由 `core.bt.condition` 拦截冲突组（如 `visit_goal`）交由人工裁决；
   - 无冲突组依次执行 `extract_template` → `rule_guard` → `instantiate` → `write_back`（经 `IRWriteHelper.TrySerialize` 重新解析等价校验后导出）。

## 二、便利翻译可视化用法

- **双语槽位渲染**：当 `.ir` 带有 `vibe.label` / `vibe.desc` Tag 时，模块卡片主标题显示中文译名，紧邻附小号等宽原键名，悬停显示完整译注与冲突告警。
- **一键自动中文化 / 导出 / 回灌**：
  - 使用画布节点 `config-studio.i18n_sync`；
  - 或通过 CLI：
    ```powershell
    vibedream configir export-i18n --ws <workspace> --out-dir <dir>
    # 人工或 AI 补充 config_i18n_catalog.json 中的 displayLabel / description 后：
    vibedream configir apply-i18n --ws <workspace> --i18n <dir>\config_i18n_catalog.json
    ```
