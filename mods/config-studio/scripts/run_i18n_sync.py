"""辅助 · 配置字段中文译名自动同步与术语表导出/回灌."""
from __future__ import annotations

import os
import sys
from pathlib import Path

_mod_dir = os.environ.get("VIBEDREAM_MOD_DIR", "")
sys.path.insert(0, str(Path(_mod_dir) / "scripts") if _mod_dir else str(Path(__file__).resolve().parent))
import _common as c  # noqa: E402


def main() -> int:
    payload, out_dir, ws_root = c.load_payload()
    params = payload.get("execution", {}).get("parameters", {})
    sync_mode = params.get("sync_mode", "auto_glossary")
    stem_fallback = str(params.get("stem_fallback", "true")).lower() != "false"

    if sync_mode == "export_catalog":
        c.emit_progress(30, "export", "正在导出全画布配置字段翻译术语表...")
        resp = c.run_configir_cli(payload, ["export-i18n", "--ws", str(ws_root), "--out-dir", str(out_dir)])
        md_path = Path(resp.get("mdPath", ""))
        md_text = md_path.read_text(encoding="utf-8-sig") if md_path.is_file() else "术语表已导出。"
        c.emit_progress(100, "done", f"导出完成：已译 {resp.get('translated', 0)}/{resp.get('total', 0)}")
        c.write_run_output(
            out_dir,
            ws_root,
            title=f"翻译表导出 ({resp.get('translated', 0)}/{resp.get('total', 0)})",
            markdown_report=md_text,
            file_path=resp.get("jsonPath"),
        )
        print(f"Exported i18n catalog: {resp.get('total', 0)} entries.")
        return 0

    if sync_mode == "apply_catalog":
        i18n_file = c.pick_input_file(payload, (".json",))
    else:
        mod_dir = Path(payload.get("modDirectory") or _mod_dir)
        i18n_file = str(mod_dir / "glossary" / "common_zh_cn.json")

    c.emit_progress(35, "apply", f"正在批量回灌中文译名: {Path(i18n_file).name}")
    args = ["apply-i18n", "--ws", str(ws_root), "--i18n", i18n_file]
    if not stem_fallback:
        args.append("--no-stem-fallback")
    resp = c.run_configir_cli(payload, args)
    updated = resp.get("updatedSlots", 0)
    md = (
        f"### 字段译名回灌完成\n\n"
        f"- **来源词典**: `{Path(i18n_file).name}`\n"
        f"- **更新槽位数**: **{updated}**\n"
        f"- **原键保护**: 所有翻译均保存在 `vibe.label` / `vibe.desc` Tag，底层配置原键零修改。\n"
    )
    c.emit_progress(100, "done", f"已为 {updated} 个槽位更新中文译名")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"已译 {updated} 个字段",
        markdown_report=md,
        blackboard_writes={"i18nUpdatedSlots": str(updated)},
    )
    print(f"Applied i18n labels to {updated} slots.")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
