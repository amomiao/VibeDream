# -*- coding: utf-8 -*-
import json, os
from pathlib import Path

def emit_progress(pct, stage, msg):
    print(f"VIBEDREAM_PROGRESS:{json.dumps({'percent': pct, 'stage': stage, 'message': msg}, ensure_ascii=False)}", flush=True)

def main():
    from PIL import Image, ImageChops, ImageDraw, ImageStat
    payload = json.loads(Path(os.environ["VIBEDREAM_INPUT_JSON"]).read_text(encoding="utf-8-sig"))
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    ws_root = Path(payload.get("workspaceRoot") or out_dir)
    params = (payload.get("execution") or {}).get("parameters") or {}

    img_paths = []
    for inp in payload.get("inputs") or []:
        fp = inp.get("filePath")
        if fp and Path(fp).is_file() and Path(fp).suffix.lower() in (".png", ".jpg", ".jpeg", ".webp"):
            img_paths.append(Path(fp))
    if len(img_paths) < 2:
        raise RuntimeError("请为「双图视觉差异验收门禁」连接 2 张图片输入（基准参考图 + Unity 实机截图）")

    emit_progress(30, "diffing", "正在对齐尺寸并计算像素差异热力图...")
    im_ref = Image.open(img_paths[0]).convert("RGB")
    im_act = Image.open(img_paths[1]).convert("RGB").resize(im_ref.size, Image.LANCZOS)

    diff = ImageChops.difference(im_ref, im_act)
    stat = ImageStat.Stat(diff)
    mean_diff = sum(stat.mean) / 3.0
    thresh = int(float(params.get("diff_threshold", 18)))

    # Side-by-side comparison
    w, h = im_ref.size
    side = Image.new("RGB", (w * 2 + 6, h + 30), (15, 23, 20))
    side.paste(im_ref, (0, 30))
    side.paste(im_act, (w + 6, 30))
    draw = ImageDraw.Draw(side)
    draw.text((12, 8), f"LEFT: Golden Reference ({img_paths[0].name})", fill=(253, 224, 71))
    draw.text((w + 18, 8), f"RIGHT: Actual Capture ({img_paths[1].name}) | Mean ΔRGB={mean_diff:.1f}", fill=(74, 222, 128))
    side_path = out_dir / "side_by_side.png"
    side.save(side_path, format="PNG")

    # Diff heatmap
    heat = diff.point(lambda v: 255 if v >= thresh else int(v * 3))
    heat_path = out_dir / "diff_heatmap.png"
    heat.save(heat_path, format="PNG")

    rel_side = os.path.relpath(side_path, ws_root).replace("\\", "/")
    rel_heat = os.path.relpath(heat_path, ws_root).replace("\\", "/")
    summary = f"双图对比完成：平均色彩偏移 ΔRGB={mean_diff:.1f}（阈值={thresh}）。请重点核查四角 HUD 防重叠、草地对比度与精灵朝向。"
    outputs = [
        {"label": "左右对照图", "outputKind": "image", "title": "左右对照图", "fileRelativePath": rel_side, "mimeType": "image/png", "textPreview": summary}
    ]
    if str(params.get("emit_heatmap", "true")).lower() == "true":
        outputs.append({"label": "像素差异热力图", "outputKind": "image", "title": "差异热力图", "fileRelativePath": rel_heat, "mimeType": "image/png", "textPreview": f"高亮区域表示 ΔRGB >= {thresh} 的像素差异"})

    res = {
        "outputKind": "image",
        "title": f"视觉对照 (ΔRGB={mean_diff:.1f})",
        "fileRelativePath": rel_side,
        "mimeType": "image/png",
        "textPreview": summary,
        "outputs": outputs
    }
    (out_dir / "run_output.json").write_text(json.dumps(res, ensure_ascii=False, indent=2), encoding="utf-8")
    emit_progress(100, "done", summary)

if __name__ == "__main__":
    main()
