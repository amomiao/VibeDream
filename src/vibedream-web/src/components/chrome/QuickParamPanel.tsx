import type { ThemeAppearance } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { type DpiScales, useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  BookOpen,
  Download,
  FileText,
  Focus,
  GitBranch,
  LayoutGrid,
  Magnet,
  Map as MapIcon,
  Maximize2,
  PanelLeft,
  RotateCcw,
  SlidersHorizontal,
  X,
} from 'lucide-react';

interface QuickParamPanelProps {
  onFitScreen: () => void;
  onResetZoom: () => void;
}

const THEME_OPTIONS: Array<{ id: ThemeAppearance; label: string; swatch: string }> = [
  { id: 'dark', label: '深色', swatch: '#1A1A1A' },
  { id: 'light', label: '浅色', swatch: '#F5F5F5' },
  { id: 'sepia', label: '纸色', swatch: '#EFECE6' },
  { id: 'eyecare', label: '护眼绿', swatch: '#DCEAD9' },
];

/** F1 快捷视图与参数面板：去除黑板，集中承载全部视图控制、4 套主题与 5 域 DPI 缩放 */
export function QuickParamPanel({ onFitScreen, onResetZoom }: QuickParamPanelProps) {
  const open = useWorkspaceUiStore((s) => s.quickParamOpen);
  const setOpen = useWorkspaceUiStore((s) => s.setQuickParamOpen);
  const ribbonMode = useWorkspaceUiStore((s) => s.ribbonMode);
  const toggleRibbonMode = useWorkspaceUiStore((s) => s.toggleRibbonMode);
  const theme = useWorkspaceUiStore((s) => s.theme);
  const setTheme = useWorkspaceUiStore((s) => s.setTheme);
  const sidebarOpen = useWorkspaceUiStore((s) => s.sidebarOpen);
  const toggleSidebar = useWorkspaceUiStore((s) => s.toggleSidebar);
  const minimapOpen = useWorkspaceUiStore((s) => s.minimapOpen);
  const setMinimapOpen = useWorkspaceUiStore((s) => s.setMinimapOpen);
  const snapAlignEnabled = useWorkspaceUiStore((s) => s.snapAlignEnabled);
  const toggleSnapAlign = useWorkspaceUiStore((s) => s.toggleSnapAlign);
  const focusMode = useWorkspaceUiStore((s) => s.focusMode);
  const toggleFocusMode = useWorkspaceUiStore((s) => s.toggleFocusMode);
  const readOnlyMode = useWorkspaceUiStore((s) => s.readOnlyMode);
  const toggleReadOnlyMode = useWorkspaceUiStore((s) => s.toggleReadOnlyMode);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);
  const dpi = useWorkspaceUiStore((s) => s.dpi);
  const setDpiScale = useWorkspaceUiStore((s) => s.setDpiScale);
  const applyDpiPreset = useWorkspaceUiStore((s) => s.applyDpiPreset);
  const resetDpi = useWorkspaceUiStore((s) => s.resetDpi);

  const showEdges = useGraphCanvasStore((s) => s.showEdges);
  const toggleShowEdges = useGraphCanvasStore((s) => s.toggleShowEdges);
  const graph = useGraphCanvasStore((s) => s.graph);
  const manifest = useGraphCanvasStore((s) => s.manifest);
  const autoLayoutCanvas = useGraphCanvasStore((s) => s.autoLayoutCanvas);

  const handleExportDocMarkdown = async () => {
    try {
      const res = await invokeHost<{ markdown: string }>('canvas.exportDocMarkdown', {});
      if (res?.markdown && navigator.clipboard) {
        await navigator.clipboard.writeText(res.markdown);
        pushToast('已复制带 Mermaid 拓扑的 Markdown 文档到剪贴板', 'success');
      }
    } catch {
      pushToast('导出 Markdown 文档失败', 'error');
    }
  };

  const handleExportCanvasSvg = () => {
    const nodes = graph?.nodes ?? [];
    const edges = graph?.edges ?? [];
    if (nodes.length === 0) {
      pushToast('当前画布为空，无法导出 SVG', 'info');
      return;
    }
    const minX = Math.min(...nodes.map((n) => n.x)) - 40;
    const minY = Math.min(...nodes.map((n) => n.y)) - 40;
    const maxX = Math.max(...nodes.map((n) => n.x + n.width)) + 40;
    const maxY = Math.max(...nodes.map((n) => n.y + n.height)) + 40;
    const w = Math.max(400, maxX - minX);
    const h = Math.max(300, maxY - minY);
    const nodeMap = new Map(nodes.map((n) => [n.nodeId, n]));
    const esc = (s: string) =>
      s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

    const edgeSvg = edges
      .map((e) => {
        const s = nodeMap.get(e.sourceNodeId);
        const t = nodeMap.get(e.targetNodeId);
        if (!s || !t) return '';
        const x1 = s.x + s.width;
        const y1 = s.y + s.height / 2;
        const x2 = t.x;
        const y2 = t.y + t.height / 2;
        const dash = e.semanticKind === 'reference' ? ' stroke-dasharray="6 5"' : '';
        return `<path d="M ${x1} ${y1} C ${x1 + 60} ${y1}, ${x2 - 60} ${y2}, ${x2} ${y2}" fill="none" stroke="#64748b" stroke-width="2"${dash} />`;
      })
      .join('\n');

    const nodeSvg = nodes
      .map((n) => {
        const isGroup = n.primitiveKind === 'groupContainer';
        const fill = isGroup ? 'rgba(56,189,248,0.08)' : '#1e293b';
        const stroke = isGroup ? '#38bdf8' : '#475569';
        const dash = isGroup ? ' stroke-dasharray="6 4"' : '';
        return `<g><rect x="${n.x}" y="${n.y}" width="${n.width}" height="${n.height}" rx="8" fill="${fill}" stroke="${stroke}" stroke-width="1.5"${dash}/><text x="${n.x + 12}" y="${n.y + 22}" fill="#f8fafc" font-family="sans-serif" font-size="13" font-weight="600">${esc(n.title)}</text></g>`;
      })
      .join('\n');

    const svgDoc = `<?xml version="1.0" encoding="UTF-8"?>\n<svg xmlns="http://www.w3.org/2000/svg" viewBox="${minX} ${minY} ${w} ${h}" width="${w}" height="${h}" style="background:#0f172a">\n${edgeSvg}\n${nodeSvg}\n</svg>`;
    const blob = new Blob([svgDoc], { type: 'image/svg+xml;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${manifest?.title || 'vibedream_canvas'}.svg`;
    a.click();
    URL.revokeObjectURL(url);
    pushToast('已导出画布 SVG 快照', 'success');
  };

  if (!open) return null;

  return (
    <div
      className="fixed inset-0 z-[920] bg-black/50 backdrop-blur-xs flex items-center justify-center p-4"
      onClick={() => setOpen(false)}
      onWheel={(e) => e.stopPropagation()}
    >
      <div
        className="vd-glass-strong vd-ui-scaled w-full max-w-lg max-h-[86vh] rounded-2xl flex flex-col overflow-hidden text-ink-primary"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="h-11 shrink-0 border-b border-line-subtle px-4 flex items-center justify-between">
          <span className="font-bold flex items-center gap-2">
            <SlidersHorizontal className="w-4 h-4 text-brand" />
            视图与参数
          </span>
          <button
            type="button"
            onClick={() => setOpen(false)}
            className="p-1 rounded-lg text-ink-muted hover:text-ink-primary"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto p-4 space-y-4">
          {/* 4 Appearance Themes */}
          <div className="space-y-2">
            <div className="font-semibold text-ink-secondary">外观主题</div>
            <div className="grid grid-cols-4 gap-2">
              {THEME_OPTIONS.map((t) => (
                <button
                  key={t.id}
                  type="button"
                  onClick={() => setTheme(t.id)}
                  className={`rounded-lg border px-2.5 py-1.5 flex items-center justify-center gap-1.5 transition-colors ${
                    theme === t.id
                      ? 'border-brand bg-brand/15 text-brand font-semibold'
                      : 'border-line-subtle bg-surface-elevated text-ink-primary hover:border-brand/60'
                  }`}
                >
                  <span
                    className="w-3 h-3 rounded-full border border-line-strong shrink-0"
                    style={{ backgroundColor: t.swatch }}
                  />
                  <span>{t.label}</span>
                </button>
              ))}
            </div>
          </div>

          {/* View Controls Pulled In */}
          <div className="space-y-2 border-t border-line-subtle pt-3">
            <div className="font-semibold text-ink-secondary">视图控制</div>
            <div className="grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={toggleRibbonMode}
                className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 flex items-center justify-between"
              >
                <span>功能区形态</span>
                <span className="text-brand font-medium">
                  {ribbonMode === 'classic' ? '经典' : '精简'}
                </span>
              </button>
              <button
                type="button"
                onClick={toggleSidebar}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  sidebarOpen
                    ? 'bg-brand/10 border-brand/40 text-brand'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <PanelLeft className="w-3.5 h-3.5" />
                  左侧导航栏
                </span>
                <span>{sidebarOpen ? '显示' : '隐藏'}</span>
              </button>
              <button
                type="button"
                onClick={toggleShowEdges}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  showEdges
                    ? 'bg-brand/10 border-brand/40 text-brand'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <GitBranch className="w-3.5 h-3.5" />
                  节点连线
                </span>
                <span>{showEdges ? '显示' : '隐藏'}</span>
              </button>
              <button
                type="button"
                onClick={() => setMinimapOpen(!minimapOpen)}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  minimapOpen
                    ? 'bg-brand/10 border-brand/40 text-brand'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <MapIcon className="w-3.5 h-3.5" />
                  画布小地图
                </span>
                <span>{minimapOpen ? '显示' : '隐藏'}</span>
              </button>
              <button
                type="button"
                onClick={toggleSnapAlign}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  snapAlignEnabled
                    ? 'bg-brand/10 border-brand/40 text-brand'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <Magnet className="w-3.5 h-3.5" />
                  拖动吸附对齐
                </span>
                <span>{snapAlignEnabled ? '开启' : '关闭'}</span>
              </button>
              <button
                type="button"
                onClick={toggleFocusMode}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  focusMode
                    ? 'bg-brand text-white border-brand'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <Focus className="w-3.5 h-3.5" />
                  专注模式
                </span>
                <span>{focusMode ? '开启' : '关闭'}</span>
              </button>
              <button
                type="button"
                onClick={toggleReadOnlyMode}
                className={`rounded-lg border px-3 py-1.5 flex items-center justify-between ${
                  readOnlyMode
                    ? 'bg-emerald-700 text-white border-emerald-600'
                    : 'bg-surface-elevated border-line-subtle text-ink-primary'
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <BookOpen className="w-3.5 h-3.5" />
                  纯阅读模式
                </span>
                <span>{readOnlyMode ? '开启' : '关闭'}</span>
              </button>
              <button
                type="button"
                onClick={() => void handleExportDocMarkdown()}
                className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 inline-flex items-center justify-center gap-1.5"
              >
                <FileText className="w-3.5 h-3.5 text-sky-400" />
                导出文档 MD
              </button>
              <button
                type="button"
                onClick={handleExportCanvasSvg}
                className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 inline-flex items-center justify-center gap-1.5"
              >
                <Download className="w-3.5 h-3.5 text-emerald-400" />
                导出画布 SVG
              </button>
              <button
                type="button"
                onClick={() => {
                  void autoLayoutCanvas('LR', true).then(() => {
                    onFitScreen();
                    pushToast('已完成横向自动重排布局', 'success');
                    setOpen(false);
                  });
                }}
                className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 inline-flex items-center justify-center gap-1.5"
              >
                <LayoutGrid className="w-3.5 h-3.5 text-sky-400" />
                横向重排 (LR)
              </button>
              <button
                type="button"
                onClick={() => {
                  void autoLayoutCanvas('TB', true).then(() => {
                    onFitScreen();
                    pushToast('已完成纵向自动重排布局', 'success');
                    setOpen(false);
                  });
                }}
                className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 inline-flex items-center justify-center gap-1.5"
              >
                <LayoutGrid className="w-3.5 h-3.5 text-emerald-400" />
                纵向重排 (TB)
              </button>
              <div className="flex gap-1.5">
                <button
                  type="button"
                  onClick={() => {
                    onFitScreen();
                    setOpen(false);
                  }}
                  className="flex-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-2 py-1.5 inline-flex items-center justify-center gap-1"
                >
                  <Maximize2 className="w-3.5 h-3.5" />
                  适应屏幕
                </button>
                <button
                  type="button"
                  onClick={() => {
                    onResetZoom();
                    setOpen(false);
                  }}
                  className="rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-2.5 py-1.5 font-mono"
                >
                  100%
                </button>
              </div>
            </div>
          </div>

          {/* 5-Domain DPI Scaling */}
          <div className="space-y-3 border-t border-line-subtle pt-3">
            <div className="flex items-center justify-between">
              <span className="font-semibold text-ink-secondary">多域缩放</span>
              <div className="flex items-center gap-1">
                <button
                  type="button"
                  onClick={() =>
                    applyDpiPreset({
                      uiScale: 0.95,
                      iconSize: 15,
                      ribbon: 0.95,
                      sidebarFont: 12,
                      editorFont: 13,
                    })
                  }
                  className="px-2 py-0.5 rounded bg-surface-elevated border border-line-subtle hover:border-brand"
                >
                  紧凑
                </button>
                <button
                  type="button"
                  onClick={() =>
                    applyDpiPreset({
                      uiScale: 1.15,
                      iconSize: 19,
                      ribbon: 1.12,
                      sidebarFont: 15,
                      editorFont: 17,
                    })
                  }
                  className="px-2 py-0.5 rounded bg-surface-elevated border border-line-subtle hover:border-brand"
                >
                  放大
                </button>
                <button
                  type="button"
                  onClick={resetDpi}
                  title="恢复默认缩放"
                  className="p-1 rounded bg-surface-elevated border border-line-subtle hover:border-brand"
                >
                  <RotateCcw className="w-3.5 h-3.5" />
                </button>
              </div>
            </div>

            {(
              [
                {
                  key: 'iconSize',
                  label: '图标尺寸',
                  min: 14,
                  max: 22,
                  step: 1,
                  fmt: (v: number) => `${v} px`,
                },
                {
                  key: 'ribbon',
                  label: '顶部功能区',
                  min: 0.85,
                  max: 1.3,
                  step: 0.05,
                  fmt: (v: number) => `${Math.round(v * 100)}%`,
                },
                {
                  key: 'uiScale',
                  label: '全局界面',
                  min: 0.85,
                  max: 1.35,
                  step: 0.05,
                  fmt: (v: number) => `${Math.round(v * 100)}%`,
                },
                {
                  key: 'sidebarFont',
                  label: '侧边栏字号',
                  min: 11,
                  max: 18,
                  step: 0.5,
                  fmt: (v: number) => `${v} px`,
                },
                {
                  key: 'editorFont',
                  label: '编辑器字号',
                  min: 12,
                  max: 22,
                  step: 0.5,
                  fmt: (v: number) => `${v} px`,
                },
              ] as Array<{
                key: keyof DpiScales;
                label: string;
                min: number;
                max: number;
                step: number;
                fmt: (v: number) => string;
              }>
            ).map((item) => (
              <div key={item.key} className="space-y-1">
                <div className="flex justify-between">
                  <span className="text-ink-secondary">{item.label}</span>
                  <span className="font-mono text-brand">{item.fmt(dpi[item.key])}</span>
                </div>
                <input
                  type="range"
                  min={item.min}
                  max={item.max}
                  step={item.step}
                  value={dpi[item.key]}
                  onChange={(e) => setDpiScale(item.key, Number(e.target.value))}
                  className="w-full accent-brand"
                />
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
