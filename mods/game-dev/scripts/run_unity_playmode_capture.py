# -*- coding: utf-8 -*-
import json, os, subprocess
from pathlib import Path

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)

def emit_progress(pct, stage, msg):
    print(f"VIBEDREAM_PROGRESS:{json.dumps({'percent': pct, 'stage': stage, 'message': msg}, ensure_ascii=False)}", flush=True)

def main():
    payload = json.loads(Path(os.environ["VIBEDREAM_INPUT_JSON"]).read_text(encoding="utf-8-sig"))
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    ws_root = Path(payload.get("workspaceRoot") or out_dir)
    params = (payload.get("execution") or {}).get("parameters") or {}
    mod_cfg = payload.get("modConfig") or {}

    unity_proj = os.environ.get("VIBEDREAM_UNITY_PROJECT") or mod_cfg.get("unity_project_root") or ""
    cli = os.environ.get("VIBEDREAM_VIBE_UNITY_CLI") or mod_cfg.get("vibe_unity_cli") or "vibe-unity"
    preset = params.get("keyframe_preset", "opening_default")
    mode = params.get("capture_mode", "world_and_hud")
    res_str = params.get("resolution", "1280x720")
    shot = out_dir / f"unity_{preset}_{res_str}.png"

    emit_progress(25, "capturing", f"正在调用 vibe-unity 抓拍 [{preset}] ({mode})...")
    cmd = [cli, "capture", "--source", "camera", "--out", str(shot)]
    if unity_proj:
        cmd.extend(["--project", unity_proj])
    proc = subprocess.run(cmd, capture_output=True, text=True, creationflags=CREATE_NO_WINDOW)
    if proc.returncode != 0 or not shot.is_file():
        raise RuntimeError(f"vibe-unity 抓拍失败 (exit={proc.returncode})，请确认 Unity PlayMode 已就绪且 HudCanvasRoot 已切为 ScreenSpaceCamera。\nstderr: {proc.stderr[:500]}")

    rel = os.path.relpath(shot, ws_root).replace("\\", "/")
    report = f"抓拍模式: {mode}\n关键帧预设: {preset}\n分辨率: {res_str}\nCLI stdout:\n{proc.stdout.strip()[:800]}"
    out = {
        "outputKind": "image",
        "title": f"Unity 实机 [{preset}]",
        "fileRelativePath": rel,
        "mimeType": "image/png",
        "textPreview": report,
        "outputs": [
            {"label": "实机整帧截图", "outputKind": "image", "title": f"Unity {preset}", "fileRelativePath": rel, "mimeType": "image/png", "textPreview": f"关键帧 {preset} ({res_str})"},
            {"label": "抓拍与性能回执", "outputKind": "text", "title": "抓拍回执", "textPreview": report}
        ]
    }
    (out_dir / "run_output.json").write_text(json.dumps(out, ensure_ascii=False, indent=2), encoding="utf-8")
    emit_progress(100, "done", "Unity 实机整帧截图完成")

if __name__ == "__main__":
    main()
