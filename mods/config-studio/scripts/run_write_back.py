"""正推 ③ 候选重解析安全回写 (IRWriteHelper.TrySerialize)."""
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
    target_format = params.get("target_format", "json").lstrip(".").lower()
    write_mode = params.get("write_mode", "workspace_out")
    preview_only = write_mode == "preview_only"

    ir_path = ""
    try:
        ir_path = c.pick_input_file(payload, (".ir", ".irt", ".json", ".toml", ".ini"))
    except ValueError:
        bb_path = str(payload.get("blackboard", {}).get("lastInstanceIrPath", "")).strip()
        if bb_path and os.path.isfile(bb_path):
            ir_path = bb_path
        else:
            raise

    out_file = out_dir / f"{Path(ir_path).stem}.exported.{target_format}"
    c.emit_progress(35, "write_back", f"正在安全序列化为 .{target_format} 并重新解析校验...")
    args = ["write-back", "--ir", ir_path, "--format", target_format, "--out", str(out_file)]
    if preview_only:
        args.append("--preview-only")

    resp = c.run_configir_cli(payload, args)
    res = resp.get("result", {})
    md = res.get("markdownReport", "")

    c.emit_progress(100, "done", f"安全回写校验通过 ({res.get('byteCount', 0)} bytes)")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"安全回写 (.{target_format})",
        markdown_report=md,
        file_path=None if preview_only else out_file,
        blackboard_writes={
            "lastWriteBackOk": "true",
            "lastWriteBackPath": "" if preview_only else str(out_file),
        },
    )
    print(f"Safe write-back succeeded -> {out_file} (previewOnly={preview_only}).")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
