"""反推 ② 多实例聚合 (Giant IR)."""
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
    target_dir = c.pick_input_dir(payload)
    scope_mode = params.get("scope_mode", "group_by_path_pattern")
    array_policy = params.get("array_policy", "auto_expand_items")
    exclude_noise = params.get("exclude_noise_mode", "i18n_and_meta")
    map_threshold = str(params.get("map_collapse_threshold", "24")).strip() or "24"
    auto_translate = str(params.get("auto_translate", "true")).lower() != "false"
    max_instances = str(params.get("max_instances_per_group", "0")).strip() or "0"
    max_materialize = str(params.get("max_materialize_groups", "10")).strip() or "10"
    materialize = str(params.get("materialize_modules", "true")).lower() != "false"
    expand_nested = str(params.get("expand_nested_objects", "true")).lower() != "false"

    c.emit_progress(20, "aggregate", f"正在执行 Giant IR 聚合 ({scope_mode}/{exclude_noise}/map={map_threshold})...")
    args = [
        "aggregate",
        "--dir", target_dir,
        "--out-dir", str(out_dir),
        "--scope-mode", scope_mode,
        "--array-policy", array_policy,
        "--exclude-noise", exclude_noise,
        "--map-threshold", map_threshold,
        "--max-instances", max_instances,
        "--max-materialize", max_materialize,
    ]
    if auto_translate:
        mod_dir = payload.get("modDirectory") or ""
        if mod_dir:
            glossary_path = Path(mod_dir) / "glossary" / "common_zh_cn.json"
            if glossary_path.is_file():
                args.extend(["--glossary", str(glossary_path)])
    if materialize:
        args.append("--materialize")
    if not expand_nested:
        args.append("--no-expand-nested")

    resp = c.run_configir_cli(payload, args)
    res = resp.get("result", {})
    md = res.get("markdownReport", "")
    groups = res.get("groups", [])
    has_conflict = bool(res.get("hasAnyTypeConflict", False))
    combined_patch = res.get("combinedPatchPath") or ""

    outputs = [
        {
            "outputId": "agg_report",
            "label": "聚合报告",
            "outputKind": "markdown",
            "textPreview": md,
            "fileRelativePath": c.to_rel_path(ws_root, out_dir / "aggregate_report.md"),
        }
    ]
    first_giant = None
    for g in groups[:6]:
        gp = g.get("giantIrPath")
        if gp and Path(gp).is_file():
            if first_giant is None:
                first_giant = gp
            outputs.append({
                "outputId": f"giant_{g.get('groupName', 'grp')}",
                "label": f"{g.get('groupName', 'grp')}.giant.ir",
                "outputKind": "file",
                "fileRelativePath": c.to_rel_path(ws_root, gp),
            })

    c.emit_progress(100, "done", f"聚合完成：{len(groups)} 组，类型冲突 {res.get('totalConflictCount', 0)}")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"Giant IR 聚合 ({len(groups)} 组)",
        markdown_report=md,
        file_path=first_giant or (out_dir / "aggregate_report.md"),
        outputs=outputs,
        blackboard_writes={
            "hasTypeConflict": "true" if has_conflict else "false",
            "typeConflictCount": str(res.get("totalConflictCount", 0)),
            "aggregatedGroupCount": str(len(groups)),
            "lastGiantIrPath": str(first_giant or ""),
        },
        graph_patch_path=combined_patch if (materialize and combined_patch and Path(combined_patch).is_file()) else None,
    )
    print(f"Aggregated {len(groups)} schema groups, conflicts={res.get('totalConflictCount', 0)}.")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
