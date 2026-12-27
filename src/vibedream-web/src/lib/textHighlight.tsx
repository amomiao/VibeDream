import type React from 'react';

/**
 * 将文本中命中的查找词（大小写不敏感）包裹为高对比度 `<mark>` 标签。
 */
export function HighlightText({
  text,
  query,
  activeNode = false,
}: {
  text: string;
  query?: string;
  activeNode?: boolean;
}): React.ReactNode {
  const q = query?.trim();
  if (!q || !text) return text;

  const lowerText = text.toLowerCase();
  const lowerQ = q.toLowerCase();
  const parts: React.ReactNode[] = [];
  let cursor = 0;
  let matchIdx = lowerText.indexOf(lowerQ, cursor);

  if (matchIdx === -1) return text;

  while (matchIdx !== -1) {
    if (matchIdx > cursor) {
      parts.push(text.slice(cursor, matchIdx));
    }
    const end = matchIdx + q.length;
    parts.push(
      <mark
        key={`${matchIdx}_${end}`}
        className={activeNode ? 'vd-find-mark vd-find-mark-active' : 'vd-find-mark'}
      >
        {text.slice(matchIdx, end)}
      </mark>,
    );
    cursor = end;
    matchIdx = lowerText.indexOf(lowerQ, cursor);
  }

  if (cursor < text.length) {
    parts.push(text.slice(cursor));
  }
  return parts;
}

type CssHighlightRegistry = {
  set: (name: string, highlight: unknown) => void;
  delete: (name: string) => void;
};

type CssHighlightCtor = new (...ranges: Range[]) => unknown;

/**
 * 使用 Chromium / WebView2 原生 CSS Custom Highlight API 对画布世界层内所有 `[data-node-id]`
 * 节点的渲染文本（含 Markdown、表格、模块槽位、检查清单等）进行零 DOM 变异的实时高亮。
 */
export function applyCanvasDomFindHighlights(
  container: HTMLElement | null,
  query: string,
  activeNodeId: string | null,
): () => void {
  const globalObj = globalThis as unknown as {
    CSS?: { highlights?: CssHighlightRegistry };
    Highlight?: CssHighlightCtor;
  };
  const registry = globalObj.CSS?.highlights;
  const HighlightCtor = globalObj.Highlight;

  const clear = () => {
    registry?.delete('vd-find-match');
    registry?.delete('vd-find-active');
  };

  const q = query.trim().toLowerCase();
  if (!container || !q || !registry || !HighlightCtor) {
    clear();
    return clear;
  }

  const normalRanges: Range[] = [];
  const activeRanges: Range[] = [];
  const nodeEls = container.querySelectorAll<HTMLElement>('[data-node-id]');

  for (const nodeEl of nodeEls) {
    const isActive = Boolean(activeNodeId && nodeEl.dataset.nodeId === activeNodeId);
    const walker = document.createTreeWalker(nodeEl, NodeFilter.SHOW_TEXT, {
      acceptNode(n) {
        const parent = n.parentElement;
        if (!parent) return NodeFilter.FILTER_REJECT;
        const tag = parent.tagName;
        if (
          tag === 'INPUT' ||
          tag === 'TEXTAREA' ||
          tag === 'SELECT' ||
          tag === 'SCRIPT' ||
          tag === 'STYLE' ||
          tag === 'MARK'
        ) {
          return NodeFilter.FILTER_REJECT;
        }
        // 跳过 SVG 图标内部文本
        if (parent.closest('svg')) return NodeFilter.FILTER_REJECT;
        return n.nodeValue && n.nodeValue.trim().length > 0
          ? NodeFilter.FILTER_ACCEPT
          : NodeFilter.FILTER_SKIP;
      },
    });

    let current = walker.nextNode();
    while (current) {
      const value = current.nodeValue ?? '';
      const lower = value.toLowerCase();
      let idx = lower.indexOf(q, 0);
      while (idx !== -1) {
        const range = document.createRange();
        range.setStart(current, idx);
        range.setEnd(current, idx + q.length);
        if (isActive) {
          activeRanges.push(range);
        } else {
          normalRanges.push(range);
        }
        idx = lower.indexOf(q, idx + q.length);
      }
      current = walker.nextNode();
    }
  }

  clear();
  if (normalRanges.length > 0) {
    registry.set('vd-find-match', new HighlightCtor(...normalRanges));
  }
  if (activeRanges.length > 0) {
    registry.set('vd-find-active', new HighlightCtor(...activeRanges));
  }

  return clear;
}
