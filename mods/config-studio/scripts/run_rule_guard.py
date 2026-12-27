"""正推 ① 取值规则校验守卫 (IRValueSetHelper)."""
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
    strict_mode = params.get("strict_mode", "strict_fail")

    ir_path = ""
    try:
        ir_path = c.pick_input_file(payload, (".irt", ".ir", ".toml", ".json", ".ini"))
    except ValueError:
        bb_path = str(payload.get("blackboard", {}).get("lastTemplateIrtPath", "")).strip()
        if bb_path and os.path.isfile(bb_path):
            ir_path = bb_path
        else:
            raise

    c.emit_progress(30, "validate", f"正在校验取值规则: {Path(ir_path).name}")
    # validate 返回非 0 表示存在违规，允许 warn_only 模式下仍生成完整报告
    cmd = c.resolve_cli_command(payload) + [
        "configir", "validate", "--ir", ir_path, "--out-dir", str(out_dir)
    ]
    import json
    import subprocess
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8-sig", errors="replace", check=False)
    stdout = (proc.stdout or "").strip()
    if not stdout:
        raise RuntimeError(proc.stderr or f"校验命令失败 (exit={proc.returncode})")
    resp = json.loads(stdout)
    res = resp.get("result", {})
    is_valid = bool(res.get("isValid", False))
    md = res.get("markdownReport", "")
    updated_ir = res.get("updatedIrPath", ir_path)

    c.emit_progress(100, "done", "规则校验通过" if is_valid else f"发现 {res.get('violationCount', 0)} 处违规")
    c.write_run_output(
        out_dir,
        ws_root,
        title="规则校验通过" if is_valid else f"规则违规 ({res.get('violationCount', 0)})",
        markdown_report=md,
        file_path=updated_ir if (updated_ir and Path(updated_ir).is_file()) else ir_path,
        blackboard_writes={
            "rulesValid": "true" if is_valid else "false",
            "ruleViolationCount": str(res.get("violationCount", 0)),
        },
    )
    print(f"Validated {res.get('checkedCount', 0)} nodes, violations={res.get('violationCount', 0)}.")
    if not is_valid and strict_mode == "strict_fail":
        return 1
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
