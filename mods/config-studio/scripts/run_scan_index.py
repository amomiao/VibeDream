"""反推 ① 配置目录扫描索引."""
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
    file_filter = params.get("file_filter", "all")
    recursive = str(params.get("recursive", "true")).lower() != "false"

    c.emit_progress(15, "scan", f"正在只读扫描配置目录: {target_dir}")
    args = ["scan", "--dir", target_dir, "--filter", file_filter, "--out-dir", str(out_dir)]
    if not recursive:
        args.append("--no-recursive")

    resp = c.run_configir_cli(payload, args)
    res = resp.get("result", {})
    md = res.get("markdownReport", "")
    scan_json = out_dir / "scan_index.json"
    scan_md = out_dir / "scan_report.md"

    c.emit_progress(100, "done", f"扫描完成：有效 {res.get('validFiles', 0)} / 失败 {res.get('failedFiles', 0)}")
    c.write_run_output(
        out_dir,
        ws_root,
        title=f"扫描索引 ({res.get('validFiles', 0)}/{res.get('totalFiles', 0)})",
        markdown_report=md,
        file_path=scan_md,
        outputs=[
            {
                "outputId": "scan_report",
                "label": "诊断报告",
                "outputKind": "markdown",
                "textPreview": md,
                "fileRelativePath": c.to_rel_path(ws_root, scan_md),
            },
            {
                "outputId": "scan_index",
                "label": "索引 JSON",
                "outputKind": "file",
                "fileRelativePath": c.to_rel_path(ws_root, scan_json),
            },
        ],
        blackboard_writes={
            "configScanTotal": str(res.get("totalFiles", 0)),
            "configScanValid": str(res.get("validFiles", 0)),
            "configScanFailed": str(res.get("failedFiles", 0)),
            "configRootDir": str(res.get("rootDir", target_dir)),
        },
    )
    print(f"Scanned {res.get('totalFiles', 0)} files ({res.get('validFiles', 0)} valid).")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        raise SystemExit(c.fail_gracefully(str(exc)))
