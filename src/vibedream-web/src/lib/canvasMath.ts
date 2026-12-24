import type { CanvasNodeIR, GraphViewportIR } from '@/bridge/contractTypes';

export interface Point2D {
  x: number;
  y: number;
}

export const MIN_ZOOM = 0.2;
export const MAX_ZOOM = 2.8;

export function screenToWorld(
  clientX: number,
  clientY: number,
  rect: { left: number; top: number },
  vp: GraphViewportIR,
): Point2D {
  return {
    x: (clientX - rect.left - vp.x) / vp.zoom,
    y: (clientY - rect.top - vp.y) / vp.zoom,
  };
}

export function worldToScreen(worldX: number, worldY: number, vp: GraphViewportIR): Point2D {
  return {
    x: worldX * vp.zoom + vp.x,
    y: worldY * vp.zoom + vp.y,
  };
}

export function zoomAtPoint(
  vp: GraphViewportIR,
  localX: number,
  localY: number,
  nextZoom: number,
): GraphViewportIR {
  const clamped = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, nextZoom));
  const ratio = clamped / vp.zoom;
  return {
    zoom: clamped,
    x: localX - (localX - vp.x) * ratio,
    y: localY - (localY - vp.y) * ratio,
  };
}

export function buildBezierPath(sx: number, sy: number, tx: number, ty: number): string {
  const dx = Math.abs(tx - sx);
  const offset = Math.max(56, Math.min(220, dx * 0.45));
  return `M ${sx} ${sy} C ${sx + offset} ${sy}, ${tx - offset} ${ty}, ${tx} ${ty}`;
}

export function computeBounds(nodes: CanvasNodeIR[]) {
  if (nodes.length === 0) {
    return { minX: 0, minY: 0, maxX: 0, maxY: 0, width: 0, height: 0 };
  }
  let minX = Number.POSITIVE_INFINITY;
  let minY = Number.POSITIVE_INFINITY;
  let maxX = Number.NEGATIVE_INFINITY;
  let maxY = Number.NEGATIVE_INFINITY;

  for (const n of nodes) {
    const rightExtra = n.tailAttachment ? 240 : 0;
    if (n.x < minX) minX = n.x;
    if (n.y < minY) minY = n.y;
    if (n.x + n.width + rightExtra > maxX) maxX = n.x + n.width + rightExtra;
    if (n.y + n.height > maxY) maxY = n.y + n.height;
  }
  return {
    minX,
    minY,
    maxX,
    maxY,
    width: Math.max(0, maxX - minX),
    height: Math.max(0, maxY - minY),
  };
}

export function computeFitViewport(
  nodes: CanvasNodeIR[],
  vw: number,
  vh: number,
  pad = 90,
): GraphViewportIR {
  if (nodes.length === 0 || vw <= 0 || vh <= 0) {
    return { x: 100, y: 80, zoom: 1 };
  }
  const b = computeBounds(nodes);
  const scaleX = Math.max(200, vw - pad * 2) / Math.max(1, b.width);
  const scaleY = Math.max(200, vh - pad * 2) / Math.max(1, b.height);
  const zoom = Math.min(1.15, Math.max(MIN_ZOOM, Math.min(scaleX, scaleY)));
  const cx = b.minX + b.width / 2;
  const cy = b.minY + b.height / 2;
  return {
    zoom,
    x: vw / 2 - cx * zoom,
    y: vh / 2 - cy * zoom,
  };
}

export function rectsIntersect(
  a: { x: number; y: number; width: number; height: number },
  b: { x: number; y: number; width: number; height: number },
): boolean {
  return a.x < b.x + b.width && a.x + a.width > b.x && a.y < b.y + b.height && a.y + a.height > b.y;
}

/**
 * 依据图片/视频的权威自然尺寸，适度锁定长边（默认 360px）自动计算等比节点卡片尺寸。
 */
export function computeMediaLockedSize(
  naturalWidth: number,
  naturalHeight: number,
  maxLongEdge = 360,
): { width: number; height: number } {
  if (naturalWidth <= 0 || naturalHeight <= 0) {
    return { width: 280, height: 200 };
  }
  const longEdge = Math.max(naturalWidth, naturalHeight);
  const scale = maxLongEdge / longEdge;
  const width = Math.round(Math.max(136, Math.min(maxLongEdge, naturalWidth * scale)));
  const height = Math.round(Math.max(116, Math.min(maxLongEdge, naturalHeight * scale)));
  return { width, height };
}

export interface SnapGuideLine {
  axis: 'x' | 'y';
  pos: number;
  start: number;
  end: number;
}

/**
 * 节点拖动边角/中心磁力吸附对齐计算：
 * 对齐目标包含所有未拖动兄弟节点的 左/中/右 与 上/中/下 边线。
 */
export function computeSnapAlignment(
  moving: { x: number; y: number; width: number; height: number },
  siblings: Array<{ x: number; y: number; width: number; height: number }>,
  threshold = 8,
): { x: number; y: number; guides: SnapGuideLine[] } {
  let bestDx = threshold + 1;
  let snappedX = moving.x;
  let guideX: SnapGuideLine | null = null;

  let bestDy = threshold + 1;
  let snappedY = moving.y;
  let guideY: SnapGuideLine | null = null;

  const mLeft = moving.x;
  const mCx = moving.x + moving.width / 2;
  const mRight = moving.x + moving.width;
  const mTop = moving.y;
  const mCy = moving.y + moving.height / 2;
  const mBottom = moving.y + moving.height;

  for (const s of siblings) {
    const sLeft = s.x;
    const sCx = s.x + s.width / 2;
    const sRight = s.x + s.width;
    const sTop = s.y;
    const sCy = s.y + s.height / 2;
    const sBottom = s.y + s.height;

    const xPairs: Array<[number, number]> = [
      [mLeft, sLeft],
      [mRight, sRight],
      [mLeft, sRight],
      [mRight, sLeft],
      [mCx, sCx],
    ];
    for (const [mVal, targetVal] of xPairs) {
      const delta = targetVal - mVal;
      if (Math.abs(delta) < Math.abs(bestDx)) {
        bestDx = delta;
        snappedX = moving.x + delta;
        guideX = {
          axis: 'x',
          pos: targetVal,
          start: Math.min(mTop, sTop) - 24,
          end: Math.max(mBottom, sBottom) + 24,
        };
      }
    }

    const yPairs: Array<[number, number]> = [
      [mTop, sTop],
      [mBottom, sBottom],
      [mTop, sBottom],
      [mBottom, sTop],
      [mCy, sCy],
    ];
    for (const [mVal, targetVal] of yPairs) {
      const delta = targetVal - mVal;
      if (Math.abs(delta) < Math.abs(bestDy)) {
        bestDy = delta;
        snappedY = moving.y + delta;
        guideY = {
          axis: 'y',
          pos: targetVal,
          start: Math.min(mLeft, sLeft) - 24,
          end: Math.max(mRight, sRight) + 24,
        };
      }
    }
  }

  const guides: SnapGuideLine[] = [];
  if (guideX && Math.abs(bestDx) <= threshold) guides.push(guideX);
  else snappedX = moving.x;
  if (guideY && Math.abs(bestDy) <= threshold) guides.push(guideY);
  else snappedY = moving.y;

  return { x: snappedX, y: snappedY, guides };
}
