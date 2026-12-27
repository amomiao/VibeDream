"""正推 ② 配置类实例化 (严格省略未设默认值字段)."""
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
    materialize = str(params.get("materialize_instance", "true")).lower() != "false"
    expand_nested = str(params.get("expand_nested_objects", "false")).lower() == "true"

    tpl_path = ""
    try:
        tpl_path = c.pick_input_file(payload, (".irt", ".ir"))
    except ValueError:
        bb_path = str(payload.get("blackboard", {}).get("lastTemplateIrtPath", "")).strip()
        if bb_path and os.path.isfile(bb_path):
            tpl_path = bb_path
        else:
            raise

    c.emit_progress(30, "instantiate", f"正在从 {Path(tpl_path).name} 实例化配置类...")
    args = ["instantiate", "--template", tpl_path, "--out-dir", str(out_dir)]
    if materialize:
        args.append("--materialize")
    if expand_nested:
        args.append("--expand-nested")

    resp = c.run_configir_cli(payload, args)
    res = resp.get("result", {})
    md = res.get("markdownReport", "")
    inst_path = res.get("instanceIrPath", "")
    patch_path = res.get("patchPath", "")

    c.emit_progress(100, "done", f"实例化完成：保留 {res.get('includedTopFields', 0)} 项，省略 {res.get('omittedUnsetFields', 0)} 未设默认项")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"配置实例 ({res.get('includedTopFields', 0)} 项)",
        markdown_report=md,
        file_path=inst_path or None,
        blackboard_writes={
            "lastInstanceIrPath": str(inst_path),
            "omittedUnsetFields": str(res.get("omittedUnsetFields", 0)),
        },
        graph_patch_path=patch_path if (materialize and patch_path and Path(patch_path).is_file()) else None,
    )
    print(f"Instantiated {inst_path}.")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
