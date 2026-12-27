"""Shared helpers for config-studio execution nodes."""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
from pathlib import Path


def emit_progress(percent: float, stage: str, message: str) -> None:
    payload = {
        "percent": max(0, min(100, round(percent, 1))),
        "stage": stage,
        "message": message,
    }
    print("VIBEDREAM_PROGRESS:" + json.dumps(payload, ensure_ascii=False), flush=True)


def load_payload() -> tuple[dict, Path, Path]:
    input_path = Path(os.environ["VIBEDREAM_INPUT_JSON"])
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    out_dir.mkdir(parents=True, exist_ok=True)
    ws_root = Path(os.environ.get("VIBEDREAM_WORKSPACE_ROOT") or input_path.parent)
    data = json.loads(input_path.read_text(encoding="utf-8-sig"))
    return data, out_dir, ws_root


def resolve_cli_command(payload: dict) -> list[str]:
    candidates: list[str] = []
    env_override = os.environ.get("VIBEDREAM_CLI_EXE", "").strip()
    if env_override:
        candidates.append(env_override)
    cfg_override = str(payload.get("modConfig", {}).get("cli_exe_path", "")).strip()
    if cfg_override:
        candidates.append(cfg_override)

    mod_dir_str = payload.get("modDirectory") or os.environ.get("VIBEDREAM_MOD_DIR", "")
    if mod_dir_str:
        mod_dir = Path(mod_dir_str).resolve()
        candidates.extend([
            str(mod_dir.parent.parent / "dist" / "VibeDreamCli" / "vibedream.exe"),
            str(mod_dir.parent.parent / "VibeDreamCli" / "vibedream.exe"),
            str(mod_dir.parent / "VibeDreamCli" / "vibedream.exe"),
            str(mod_dir.parent.parent / "src" / "VibeDream.Cli" / "bin" / "Release" / "net8.0" / "win-x64" / "vibedream.exe"),
            str(mod_dir.parent.parent / "src" / "VibeDream.Cli" / "bin" / "Debug" / "net8.0" / "vibedream.dll"),
        ])

    which_cli = shutil.which("vibedream")
    if which_cli:
        candidates.append(which_cli)

    for c in candidates:
        p = Path(c)
        if p.is_file():
            if p.suffix.lower() == ".dll":
                return ["dotnet", str(p)]
            return [str(p)]

    raise FileNotFoundError(
        "未能定位 vibedream.exe CLI。请在「模组管理 → ConfigIR 配置工坊」中配置 cli_exe_path 或先运行 BuildRelease.bat。"
    )


def run_configir_cli(payload: dict, sub_args: list[str]) -> dict:
    cmd = resolve_cli_command(payload) + ["configir"] + sub_args
    proc = subprocess.run(
        cmd,
        capture_output=True,
        text=True,
        encoding="utf-8-sig",
        errors="replace",
        check=False,
    )
    stdout = (proc.stdout or "").strip()
    stderr = (proc.stderr or "").strip()
    if proc.returncode != 0:
        detail = stderr or stdout or f"CLI exited with {proc.returncode}"
        raise RuntimeError(f"configir CLI 执行失败: {detail}")
    return json.loads(stdout) if stdout else {"ok": True}


def pick_input_dir(payload: dict) -> str:
    for inp in payload.get("inputs", []):
        kind = str(inp.get("kind", "")).lower()
        fp = (inp.get("fileAbsolutePath") or inp.get("textValue") or "").strip()
        if fp and os.path.isdir(fp):
            return fp
        if kind == "folder" and fp:
            return fp
    fallback = str(payload.get("modConfig", {}).get("default_config_root", "")).strip()
    if not fallback:
        fallback = os.environ.get("VIBEDREAM_CONFIG_ROOT", "").strip()
    if fallback and os.path.isdir(fallback):
        return fallback
    raise ValueError("未检测到输入配置目录：请将 core.file.folder 节点连入上游，或在模组设置中配置 default_config_root。")


def pick_input_file(payload: dict, exts: tuple[str, ...]) -> str:
    # 1. Exact file match by extension
    for inp in payload.get("inputs", []):
        fp = (inp.get("fileAbsolutePath") or "").strip()
        if fp and os.path.isfile(fp) and fp.lower().endswith(exts):
            return fp
    # 2. Fallback: any existing file from upstream
    for inp in payload.get("inputs", []):
        fp = (inp.get("fileAbsolutePath") or "").strip()
        if fp and os.path.isfile(fp):
            return fp
    # 3. Try parsing upstream text/JSON path hints (e.g., giantIrPath / templateIrtPath)
    for inp in payload.get("inputs", []):
        txt = (inp.get("textValue") or "").strip()
        if txt and os.path.isfile(txt):
            return txt
    raise ValueError(f"未检测到上游输入文件（期望后缀：{', '.join(exts)}）。")


def to_rel_path(ws_root: Path, abs_path: Path | str) -> str:
    try:
        return os.path.relpath(str(abs_path), str(ws_root)).replace("\\", "/")
    except ValueError:
        return str(abs_path).replace("\\", "/")


def write_run_output(
    out_dir: Path,
    ws_root: Path,
    title: str,
    markdown_report: str,
    file_path: Path | str | None = None,
    outputs: list[dict] | None = None,
    blackboard_writes: dict[str, str] | None = None,
    graph_patch_path: Path | str | None = None,
) -> None:
    manifest: dict = {
        "title": title,
        "outputKind": "markdown",
        "textPreview": markdown_report,
    }
    if file_path:
        manifest["fileRelativePath"] = to_rel_path(ws_root, file_path)
    if outputs:
        manifest["outputs"] = outputs
    if blackboard_writes:
        manifest["blackboardWrites"] = blackboard_writes
    if graph_patch_path:
        manifest["graphPatchPath"] = to_rel_path(ws_root, graph_patch_path)
    (out_dir / "run_output.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )


def fail_gracefully(message: str) -> int:
    print(message, file=sys.stderr, flush=True)
    return 1
