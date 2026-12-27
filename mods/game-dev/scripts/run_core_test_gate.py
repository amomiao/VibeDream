# -*- coding: utf-8 -*-
import json, os, subprocess, time
from pathlib import Path

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)

def emit_progress(pct, stage, msg):
    print(f"VIBEDREAM_PROGRESS:{json.dumps({'percent': pct, 'stage': stage, 'message': msg}, ensure_ascii=False)}", flush=True)

def main():
    payload = json.loads(Path(os.environ["VIBEDREAM_INPUT_JSON"]).read_text(encoding="utf-8-sig"))
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    params = (payload.get("execution") or {}).get("parameters") or {}
    mod_cfg = payload.get("modConfig") or {}

    proj_root = Path(os.environ.get("VIBEDREAM_UNITY_PROJECT") or mod_cfg.get("unity_project_root") or payload.get("workspaceRoot") or ".")
    scope = params.get("target_scope", "test_and_build")
    slns = list(proj_root.glob("*.sln")) + list(proj_root.glob("*Core*.csproj"))
    target = str(slns[0]) if slns else str(proj_root)

    t0 = time.perf_counter()
    emit_progress(25, "running", f"执行 dotnet 门禁 ({scope}) -> {Path(target).name}...")
    cmd = ["dotnet", "build" if scope == "build_only" else "test", target, "--nologo"]
    proc = subprocess.run(cmd, capture_output=True, text=True, cwd=str(proj_root), creationflags=CREATE_NO_WINDOW)
    ms = int((time.perf_counter() - t0) * 1000)
    passed = proc.returncode == 0
    report = f"[{'PASS' if passed else 'FAIL'}] {scope} | 耗时 {ms} ms\n目标: {target}\n\n{(proc.stdout or proc.stderr)[-2500:]}"

    out = {
        "outputKind": "text",
        "title": f"{'✅ 门禁通过' if passed else '❌ 门禁失败'} ({ms}ms)",
        "textPreview": report
    }
    (out_dir / "run_output.json").write_text(json.dumps(out, ensure_ascii=False, indent=2), encoding="utf-8")
    emit_progress(100, "done", "Core 离线门禁执行完毕")
    if not passed:
        sys.exit(1)

if __name__ == "__main__":
    import sys
    main()
