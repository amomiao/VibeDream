# -*- coding: utf-8 -*-
import io, json, os, struct, sys, zlib
from pathlib import Path

def emit_progress(pct, stage, msg):
    print(f"VIBEDREAM_PROGRESS:{json.dumps({'percent': pct, 'stage': stage, 'message': msg}, ensure_ascii=False)}", flush=True)

def extract_swf_bitmaps(swf_path):
    from PIL import Image
    raw = Path(swf_path).read_bytes()
    data = raw[:8] + zlib.decompress(raw[8:]) if raw[:3] == b"CWS" else raw
    nbits = data[8] >> 3
    rect_bytes = (5 + nbits * 4 + 7) // 8
    pos = 8 + rect_bytes + 4
    imgs = []
    while pos + 2 <= len(data):
        code_len = struct.unpack_from("<H", data, pos)[0]; pos += 2
        tag_type = code_len >> 6; tag_len = code_len & 0x3F
        if tag_len == 0x3F:
            tag_len = struct.unpack_from("<I", data, pos)[0]; pos += 4
        body = data[pos:pos + tag_len]; pos += tag_len
        if tag_type == 0:
            break
        try:
            if tag_type in (20, 36):
                _, fmt, w, h = struct.unpack_from("<HBHH", body, 0)
                if fmt == 3:
                    ct = body[7] + 1; z = zlib.decompress(body[8:]); stride = (w + 3) & ~3
                    im = Image.new("RGBA", (w, h)); px = im.load()
                    pal = [tuple(z[i*4:i*4+4]) for i in range(ct)] if tag_type == 36 else [tuple(z[i*3:i*3+3])+(255,) for i in range(ct)]
                    off = ct * (4 if tag_type == 36 else 3)
                    for y in range(h):
                        row = off + y * stride
                        for x in range(w):
                            r, g, b, a = pal[z[row + x]]
                            if tag_type == 36 and a > 0:
                                r, g, b = min(255, int(r*255/a)), min(255, int(g*255/a)), min(255, int(b*255/a))
                            px[x, y] = (r, g, b, a)
                    imgs.append(im)
                elif fmt == 5:
                    z = zlib.decompress(body[7:]); im = Image.new("RGBA", (w, h)); px = im.load(); idx = 0
                    for y in range(h):
                        for x in range(w):
                            a, r, g, b = z[idx], z[idx+1], z[idx+2], z[idx+3]; idx += 4
                            if tag_type == 36 and a > 0:
                                r, g, b = min(255, int(r*255/a)), min(255, int(g*255/a)), min(255, int(b*255/a))
                            px[x, y] = (r, g, b, a if tag_type == 36 else 255)
                    imgs.append(im)
            elif tag_type == 35:
                _, aoff = struct.unpack_from("<HI", body, 0)
                im = Image.open(io.BytesIO(body[6:6+aoff])).convert("RGBA")
                ad = zlib.decompress(body[6+aoff:])
                if len(ad) >= im.width * im.height:
                    im.putalpha(Image.frombytes("L", im.size, ad[:im.width*im.height]))
                imgs.append(im)
            elif tag_type == 21:
                imgs.append(Image.open(io.BytesIO(body[2:])).convert("RGBA"))
        except Exception:
            pass
    return imgs

def main():
    from PIL import Image, ImageDraw
    payload = json.loads(Path(os.environ["VIBEDREAM_INPUT_JSON"]).read_text(encoding="utf-8-sig"))
    out_dir = Path(os.environ["VIBEDREAM_OUTPUT_DIR"])
    ws_root = Path(payload.get("workspaceRoot") or out_dir)
    params = (payload.get("execution") or {}).get("parameters") or {}
    mod_cfg = payload.get("modConfig") or {}

    assets_dir = Path(os.environ.get("VIBEDREAM_LEGACY_ASSETS_DIR") or mod_cfg.get("legacy_assets_root") or "")
    sprites_dir = assets_dir / "buildingsprites" if (assets_dir / "buildingsprites").is_dir() else assets_dir
    if not sprites_dir.is_dir():
        raise RuntimeError(f"未找到原版素材目录，请在「模组管理 -> 游戏开发工坊」配置 legacy_assets_root（当前：{assets_dir}）")

    policy = params.get("frame_policy", "front_40")
    trim = str(params.get("trim_alpha", "true")).lower() == "true"
    fmt = params.get("export_format", "png_lossless")
    cols = max(2, int(float(params.get("sheet_cols", 6))))
    max_items = max(1, int(float(params.get("max_items", 36))))

    # Optional filter list from upstream text node
    wanted = []
    for inp in payload.get("inputs") or []:
        txt = (inp.get("textContent") or inp.get("value") or "").strip()
        if txt:
            wanted.extend([line.strip() for line in txt.replace(",", "\n").splitlines() if line.strip()])

    swfs = sorted(sprites_dir.glob("*.swf"))
    if wanted:
        want_set = {w.lower().replace(".swf", "") for w in wanted}
        swfs = [p for p in swfs if p.stem.lower() in want_set]
    swfs = swfs[:max_items]
    if not swfs:
        raise RuntimeError(f"目录 {sprites_dir} 下未匹配到任何 .swf 文件")

    export_dir = out_dir / "sprites_export"
    export_dir.mkdir(parents=True, exist_ok=True)
    manifest = []
    thumbs = []

    for i, swf in enumerate(swfs):
        emit_progress(10 + 75 * (i + 1) / len(swfs), "extracting", f"正在解包 ({i+1}/{len(swfs)}): {swf.name}")
        imgs = extract_swf_bitmaps(swf)
        if not imgs:
            continue
        if policy == "largest" or len(imgs) <= 5:
            im = max(imgs, key=lambda x: x.width * x.height)
            chosen_idx = imgs.index(im)
        else:
            chosen_idx = min(len(imgs) - 1, max(0, int(len(imgs) * 0.40)))
            im = imgs[chosen_idx]
        if trim:
            bb = im.getbbox()
            if bb:
                im = im.crop(bb)
        ext = "png" if fmt == "png_lossless" else "webp"
        out_file = export_dir / f"{swf.stem}.{ext}"
        if ext == "png":
            im.save(out_file, format="PNG")
        else:
            im.save(out_file, format="WEBP", quality=86, method=6)
        manifest.append({
            "name": swf.stem, "width": im.width, "height": im.height,
            "framesTotal": len(imgs), "chosenFrame": chosen_idx,
            "pivot": {"x": 0.5, "y": 0.08}, "file": out_file.name
        })
        thumbs.append((swf.stem, im))

    emit_progress(90, "composing", "正在拼接 Contact Sheet 审图预览...")
    cell = 116
    rows = (len(thumbs) + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * cell, max(1, rows) * cell), (78, 138, 48, 255))
    draw = ImageDraw.Draw(sheet)
    for idx, (name, im) in enumerate(thumbs):
        cp = im.copy()
        cp.thumbnail((cell - 14, cell - 24), Image.LANCZOS)
        x = (idx % cols) * cell + (cell - cp.width) // 2
        y = (idx // cols) * cell + (cell - 20 - cp.height) // 2
        sheet.alpha_composite(cp, (x, y))
        draw.rectangle([(idx % cols) * cell, (idx // cols) * cell + cell - 18, (idx % cols + 1) * cell - 1, (idx // cols + 1) * cell - 1], fill=(15, 23, 20, 210))
        draw.text(((idx % cols) * cell + 4, (idx // cols) * cell + cell - 15), name[:14], fill=(248, 250, 252, 255))

    sheet_path = out_dir / "contact_sheet.png"
    sheet.convert("RGB").save(sheet_path, format="PNG")
    manifest_path = out_dir / "sprite_manifest.json"
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")

    rel_sheet = os.path.relpath(sheet_path, ws_root).replace("\\", "/")
    rel_manifest = os.path.relpath(manifest_path, ws_root).replace("\\", "/")
    summary = f"已解包 {len(manifest)}/{len(swfs)} 个 SWF 资产（策略：{policy}，格式：{fmt}），已生成 Contact Sheet 审图与锚点清单。"
    result = {
        "outputKind": "image",
        "title": f"Contact Sheet ({len(manifest)} 资产)",
        "fileRelativePath": rel_sheet,
        "mimeType": "image/png",
        "textPreview": summary,
        "outputs": [
            {"label": "Contact Sheet 审图", "outputKind": "image", "title": "Contact Sheet", "fileRelativePath": rel_sheet, "mimeType": "image/png", "textPreview": summary},
            {"label": "资产锚点清单 JSON", "outputKind": "text", "title": "sprite_manifest.json", "fileRelativePath": rel_manifest, "mimeType": "application/json", "textPreview": json.dumps(manifest[:12], ensure_ascii=False, indent=2)}
        ]
    }
    (out_dir / "run_output.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    emit_progress(100, "done", summary)

if __name__ == "__main__":
    main()
