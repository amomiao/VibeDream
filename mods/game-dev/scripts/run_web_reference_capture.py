# -*- coding: utf-8 -*-
import json, os, shutil, subprocess
from pathlib import Path

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)

def emit_progress(pct, stage, msg):
    print(f"VIBEDREAM_PROGRESS:{json.dumps({'percent': pct, 'stage': stage, 'message': msg}, ensure_ascii=False)}", flush=True)

def find_browser(configured):
    if configured and Path(configured).is_file():
        return configured
    candidates = [
        r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Google\Chrome\Application\chrome.exe",
        shutil.which("msedge"), shutil.which("chrome"), shutil.which("chromium"), shutil.which("google-chrome")
    ]
    for c in candidates:
        if c and Path(c).is_file():
            return str(c)
    return None

def main():
    payload = json.loads(Path(os.environ["VIBEDREAM_INPUT_JSON"]).read_text(encoding="utf-8-sig"))
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    ws_root = Path(payload.get("workspaceRoot") or out_dir)
    params = (payload.get("execution") or {}).get("parameters") or {}
    mod_cfg = payload.get("modConfig") or {}

    html_path = None
    for inp in payload.get("inputs") or []:
        fp = inp.get("filePath") or inp.get("textContent") or inp.get("value") or ""
        fp = fp.strip().strip('"')
        if fp and Path(fp).is_file():
            html_path = Path(fp).resolve()
            break
    if not html_path:
        raise RuntimeError("请连接一个本地 HTML 文件节点（或输入 HTML 文件绝对路径）")

    w, h = params.get("viewport", "1280x720").split("x")
    wait_ms = int(float(params.get("wait_ms", 1500)))
    browser = find_browser(os.environ.get("VIBEDREAM_HEADLESS_BROWSER") or mod_cfg.get("browser_exe"))
    if not browser:
        raise RuntimeError("未检测到本机 Edge/Chrome 浏览器，请在「模组管理」配置 browser_exe")

    shot = out_dir / f"web_ref_{w}x{h}.png"
    emit_progress(30, "rendering", f"无头浏览器渲染 {html_path.name} ({w}x{h})...")
    cmd = [
        browser, "--headless=new", "--disable-gpu", "--hide-scrollbars",
        f"--window-size={w},{h}", f"--virtual-time-budget={wait_ms}",
        f"--screenshot={shot}", html_path.as_uri()
    ]
    proc = subprocess.run(cmd, capture_output=True, text=True, creationflags=CREATE_NO_WINDOW)
    if proc.returncode != 0 or not shot.is_file():
        raise RuntimeError(f"无头抓拍失败 (exit={proc.returncode}): {proc.stderr[:400]}")

    rel = os.path.relpath(shot, ws_root).replace("\\", "/")
    msg = f"Web 基准图抓拍成功：{w}×{h}（源文件：{html_path.name}）"
    res = {"outputKind": "image", "title": f"Web 基准图 {w}×{h}", "fileRelativePath": rel, "mimeType": "image/png", "textPreview": msg}
    (out_dir / "run_output.json").write_text(json.dumps(res, ensure_ascii=False, indent=2), encoding="utf-8")
    emit_progress(100, "done", msg)

if __name__ == "__main__":
    main()
