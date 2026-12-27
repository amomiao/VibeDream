"""反推 ③ 提炼模板 (.irt + Example) 并幂等物化配置类模块节点."""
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
    tpl_mode = params.get("template_mode", "create_new")
    materialize = str(params.get("materialize_modules", "true")).lower() != "false"
    expand_nested = str(params.get("expand_nested_objects", "true")).lower() != "false"

    giant_path = ""
    try:
        giant_path = c.pick_input_file(payload, (".giant.ir", ".ir", ".toml", ".json"))
    except ValueError:
        bb_giant = str(payload.get("blackboard", {}).get("lastGiantIrPath", "")).strip()
        if bb_giant and os.path.isfile(bb_giant):
            giant_path = bb_giant
        else:
            raise

    c.emit_progress(25, "template", f"正在从 {Path(giant_path).name} 提炼 .irt 模板...")
    args = ["extract-template", "--giant", giant_path, "--out-dir", str(out_dir)]
    if tpl_mode == "refresh_preserve_defaults":
        for inp in payload.get("inputs", []):
            fp = (inp.get("fileAbsolutePath") or "").strip()
            if fp and fp.lower().endswith(".irt") and os.path.isfile(fp):
                args.extend(["--existing", fp])
                break
    if materialize:
        args.append("--materialize")
    if not expand_nested:
        args.append("--no-expand-nested")

    resp = c.run_configir_cli(payload, args)
    res = resp.get("result", {})
    md = res.get("markdownReport", "")
    irt_path = res.get("templateIrtPath", "")
    ex_path = res.get("exampleIrPath", "")
    patch_path = res.get("patchPath", "")

    outputs = [
        {
            "outputId": "tpl_report",
            "label": "提炼摘要",
            "outputKind": "markdown",
            "textPreview": md,
        }
    ]
    if irt_path and Path(irt_path).is_file():
        outputs.append({
            "outputId": "tpl_irt",
            "label": Path(irt_path).name,
            "outputKind": "file",
            "fileRelativePath": c.to_rel_path(ws_root, irt_path),
        })
    if ex_path and Path(ex_path).is_file():
        outputs.append({
            "outputId": "tpl_example",
            "label": Path(ex_path).name,
            "outputKind": "file",
            "fileRelativePath": c.to_rel_path(ws_root, ex_path),
        })

    c.emit_progress(100, "done", f"模板提炼完成：{res.get('fieldCount', 0)} 个顶层字段")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"模板提炼 · {res.get('className', 'Config')}",
        markdown_report=md,
        file_path=irt_path or None,
        outputs=outputs,
        blackboard_writes={
            "lastTemplateIrtPath": str(irt_path),
            "templateLineWarning": "true" if res.get("hasLineWarning") else "false",
        },
        graph_patch_path=patch_path if (materialize and patch_path and Path(patch_path).is_file()) else None,
    )
    print(f"Extracted template {irt_path} ({res.get('fieldCount', 0)} fields).")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
