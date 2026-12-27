import type { CanvasNodeIR, TailAttachmentIR } from '@/bridge/contractTypes';
import { invokeHost, resolveLocalAssetUrl } from '@/bridge/ipcBridge';
import { MarkdownRenderer } from '@/components/common/MarkdownRenderer';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Check,
  ChevronDown,
  Crosshair,
  Expand,
  FileOutput,
  Flame,
  Layers,
  Plus,
  X,
} from 'lucide-react';
import type React from 'react';
import { useEffect, useState } from 'react';

interface ContactSheetCellMeta {
  name: string;
  width?: number;
  height?: number;
  chosenFrame?: number;
  pivot?: { x: number; y: number };
  col?: number;
  row?: number;
}

interface TailAttachmentCardProps {
  parentNode: CanvasNodeIR;
  showPort: boolean;
  onStartConnectFromTail: (
    e: React.PointerEvent,
    node: CanvasNodeIR,
    sourceSlotId?: string,
  ) => void;
}

/** 双图卷帘对比小尾巴视图（领域无关协议：compare-slider） */
function CompareSliderPreview({
  leftUrl,
  rightUrl,
  heatmapUrl,
  title,
}: {
  leftUrl: string;
  rightUrl: string;
  heatmapUrl?: string;
  title: string;
}) {
  const [split, setSplit] = useState(50);
  const [showHeatmap, setShowHeatmap] = useState(false);

  return (
    <div className="space-y-1.5">
      <div className="relative w-full h-36 rounded-md overflow-hidden bg-black border border-line-subtle select-none">
        <img
          src={rightUrl}
          alt={`${title} 右图`}
          draggable={false}
          className="absolute inset-0 w-full h-full object-contain pointer-events-none"
        />
        <img
          src={leftUrl}
          alt={`${title} 左图`}
          draggable={false}
          style={{ clipPath: `inset(0 ${100 - split}% 0 0)` }}
          className="absolute inset-0 w-full h-full object-contain pointer-events-none"
        />
        {showHeatmap && heatmapUrl && (
          <img
            src={heatmapUrl}
            alt="差异热力图"
            draggable={false}
            className="absolute inset-0 w-full h-full object-contain pointer-events-none opacity-65 mix-blend-screen"
          />
        )}
        {/* Vertical split hairline */}
        <div
          style={{ left: `${split}%` }}
          className="absolute top-0 bottom-0 w-0.5 bg-white/90 shadow pointer-events-none"
        >
          <span className="absolute top-1/2 -translate-y-1/2 -translate-x-1/2 w-4 h-4 rounded-full bg-white text-black text-[9px] font-bold flex items-center justify-center shadow">
            ⇔
          </span>
        </div>
        <span className="absolute left-1 top-1 px-1 rounded bg-black/70 text-[9px] text-white pointer-events-none">
          基准
        </span>
        <span className="absolute right-1 top-1 px-1 rounded bg-black/70 text-[9px] text-white pointer-events-none">
          实机
        </span>
      </div>

      <div className="flex items-center gap-1.5">
        <input
          type="range"
          min={0}
          max={100}
          value={split}
          onChange={(e) => setSplit(Number(e.target.value))}
          className="flex-1 h-1.5 accent-brand cursor-ew-resize"
          title="拖动卷帘对比基准图与实机图"
        />
        {heatmapUrl && (
          <button
            type="button"
            onClick={() => setShowHeatmap((v) => !v)}
            className={`h-5 px-1.5 rounded text-[9.5px] inline-flex items-center gap-0.5 border shrink-0 transition-colors ${
              showHeatmap
                ? 'border-rose-500 bg-rose-600 text-white font-semibold'
                : 'border-line-subtle bg-surface-elevated text-ink-secondary hover:text-ink-primary'
            }`}
            title="叠加差异热力层"
          >
            <Flame className="w-2.5 h-2.5" />
            热力层
          </button>
        )}
      </div>
    </div>
  );
}

/** 网格审图小尾巴视图（领域无关协议：contact-sheet） */
function ContactSheetPreview({
  imageUrl,
  sheetMetaPath,
  title,
}: {
  imageUrl: string;
  sheetMetaPath?: string;
  title: string;
}) {
  const [cells, setCells] = useState<ContactSheetCellMeta[]>([]);
  const [showPivots, setShowPivots] = useState(true);
  const [selectedCellIdx, setSelectedCellIdx] = useState<number | null>(null);

  useEffect(() => {
    if (!sheetMetaPath) {
      setCells([]);
      return;
    }
    let cancelled = false;
    void invokeHost<unknown>('file.readJson', { relativePath: sheetMetaPath })
      .then((raw) => {
        if (cancelled || !raw) return;
        const arr = Array.isArray(raw)
          ? raw
          : typeof raw === 'object' && raw !== null
            ? ((raw as { items?: unknown[]; cells?: unknown[]; sprites?: unknown[] }).items ??
              (raw as { cells?: unknown[] }).cells ??
              (raw as { sprites?: unknown[] }).sprites ??
              [])
            : [];
        const parsed: ContactSheetCellMeta[] = arr
          .filter((x): x is Record<string, unknown> => Boolean(x && typeof x === 'object'))
          .map((x, idx) => ({
            name: String(x.name ?? `cell_${idx + 1}`),
            width: typeof x.width === 'number' ? x.width : undefined,
            height: typeof x.height === 'number' ? x.height : undefined,
            chosenFrame: typeof x.chosenFrame === 'number' ? x.chosenFrame : undefined,
            pivot:
              x.pivot && typeof x.pivot === 'object'
                ? {
                    x: Number((x.pivot as { x?: unknown }).x ?? 0.5),
                    y: Number((x.pivot as { y?: unknown }).y ?? 0.5),
                  }
                : undefined,
            col: typeof x.col === 'number' ? x.col : undefined,
            row: typeof x.row === 'number' ? x.row : undefined,
          }));
        setCells(parsed);
      })
      .catch(() => {
        if (!cancelled) setCells([]);
      });
    return () => {
      cancelled = true;
    };
  }, [sheetMetaPath]);

  const cols = cells.length > 0 ? Math.max(1, Math.ceil(Math.sqrt(cells.length))) : 1;
  const rows = cells.length > 0 ? Math.max(1, Math.ceil(cells.length / cols)) : 1;
  const activeCell = selectedCellIdx !== null ? cells[selectedCellIdx] : null;

  return (
    <div className="space-y-1.5">
      <div className="relative w-full h-36 rounded-md overflow-hidden bg-black border border-line-subtle">
        <img
          src={imageUrl}
          alt={title}
          draggable={false}
          className="w-full h-full object-contain pointer-events-none"
        />
        {cells.length > 0 && (
          <div
            style={{
              gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))`,
              gridTemplateRows: `repeat(${rows}, minmax(0, 1fr))`,
            }}
            className="absolute inset-0 grid"
          >
            {cells.map((cell, idx) => {
              const px = cell.pivot
                ? cell.pivot.x <= 1
                  ? cell.pivot.x * 100
                  : cell.width
                    ? (cell.pivot.x / cell.width) * 100
                    : 50
                : 50;
              const py = cell.pivot
                ? cell.pivot.y <= 1
                  ? cell.pivot.y * 100
                  : cell.height
                    ? (cell.pivot.y / cell.height) * 100
                    : 50
                : 50;
              const isSel = selectedCellIdx === idx;
              return (
                <button
                  key={`${cell.name}_${idx}`}
                  type="button"
                  onClick={() => setSelectedCellIdx(isSel ? null : idx)}
                  title={`${cell.name}${cell.width && cell.height ? ` (${cell.width}×${cell.height})` : ''}`}
                  className={`relative border transition-colors ${
                    isSel
                      ? 'border-brand bg-brand/20'
                      : 'border-white/10 hover:border-white/45 bg-transparent'
                  }`}
                >
                  {showPivots && cell.pivot && (
                    <span
                      style={{
                        left: `${Math.max(5, Math.min(95, px))}%`,
                        top: `${Math.max(5, Math.min(95, py))}%`,
                      }}
                      className="absolute -translate-x-1/2 -translate-y-1/2 pointer-events-none"
                    >
                      <span className="block w-2.5 h-[1.5px] bg-rose-500 shadow" />
                      <span className="block w-[1.5px] h-2.5 bg-rose-500 -mt-[6px] mx-auto shadow" />
                    </span>
                  )}
                </button>
              );
            })}
          </div>
        )}
      </div>

      <div className="flex items-center justify-between gap-1 text-[10px]">
        <span className="text-ink-muted truncate">
          {cells.length > 0 ? `网格 ${cells.length} 项（点选查帧）` : '网格审图'}
        </span>
        {cells.length > 0 && (
          <button
            type="button"
            onClick={() => setShowPivots((v) => !v)}
            className={`h-5 px-1.5 rounded text-[9.5px] inline-flex items-center gap-0.5 border shrink-0 transition-colors ${
              showPivots
                ? 'border-rose-500 bg-rose-600 text-white font-semibold'
                : 'border-line-subtle bg-surface-elevated text-ink-secondary'
            }`}
          >
            <Crosshair className="w-2.5 h-2.5" />
            Pivot
          </button>
        )}
      </div>

      {activeCell && (
        <div className="rounded-md bg-surface-elevated border border-brand/50 px-2 py-1 text-[10px] font-mono text-ink-primary space-y-0.5">
          <div className="flex items-center justify-between gap-1 font-semibold">
            <span className="truncate">{activeCell.name}</span>
            <button
              type="button"
              onClick={() => setSelectedCellIdx(null)}
              className="text-ink-muted hover:text-ink-primary"
            >
              <X className="w-2.5 h-2.5" />
            </button>
          </div>
          <div className="text-ink-secondary">
            {activeCell.width && activeCell.height
              ? `${activeCell.width}×${activeCell.height}`
              : '尺寸未知'}
            {typeof activeCell.chosenFrame === 'number' ? ` · 帧 #${activeCell.chosenFrame}` : ''}
            {activeCell.pivot
              ? ` · (${activeCell.pivot.x.toFixed(2)}, ${activeCell.pivot.y.toFixed(2)})`
              : ''}
          </div>
        </div>
      )}
    </div>
  );
}

/**
 * 执行节点右侧“拉出小尾巴”附属产物卡（实色不透明 + 多结果弹窗切换器 + compare-slider / contact-sheet 通用交互视图）：
 * - 执行完成后挂载于执行节点右侧，随主节点联动移动；
 * - 图片/视频默认采用 object-contain 按长边完整展示全图；
 * - 多次生成或多个结果统一收纳在拖尾里，点击「结果切换」弹出列表弹窗切换激活产物并同步传给下游。
 */
export function TailAttachmentCard({
  parentNode,
  showPort,
  onStartConnectFromTail,
}: TailAttachmentCardProps) {
  const selectTailResult = useGraphCanvasStore((s) => s.selectTailResult);
  const selectTailOutputTab = useGraphCanvasStore((s) => s.selectTailOutputTab);
  const setTailDetailNodeId = useWorkspaceUiStore((s) => s.setTailDetailNodeId);
  const [pickerOpen, setPickerOpen] = useState(false);

  const tail = parentNode.tailAttachment;
  if (!tail) return null;

  const outputs = tail.outputs && tail.outputs.length > 0 ? tail.outputs : null;
  const activeOutputIdx = outputs
    ? Math.max(0, Math.min(outputs.length - 1, tail.activeOutputIndex ?? 0))
    : 0;
  const activeOutput = outputs ? outputs[activeOutputIdx] : null;
  const effKind = activeOutput?.outputKind ?? tail.outputKind;
  const effRelPath = activeOutput?.fileRelativePath ?? tail.fileRelativePath;
  const effPreview = activeOutput?.textPreview ?? tail.textPreview;
  const effCompareLeft = activeOutput?.compareLeftPath ?? tail.compareLeftPath;
  const effCompareRight = activeOutput?.compareRightPath ?? tail.compareRightPath;
  const effHeatmap = activeOutput?.heatmapPath ?? tail.heatmapPath;
  const effSheetMeta = activeOutput?.sheetMetaPath ?? tail.sheetMetaPath;

  const history: TailAttachmentIR[] =
    parentNode.tailHistory && parentNode.tailHistory.length > 0 ? parentNode.tailHistory : [tail];
  const activeIdx =
    typeof parentNode.activeTailIndex === 'number' &&
    parentNode.activeTailIndex >= 0 &&
    parentNode.activeTailIndex < history.length
      ? parentNode.activeTailIndex
      : history.length - 1;

  const isCompareSlider =
    effKind === 'compare-slider' && Boolean(effCompareLeft) && Boolean(effCompareRight);
  const isContactSheet = effKind === 'contact-sheet' && Boolean(effRelPath);
  const isImageOut =
    effKind === 'image' ||
    effKind === 'compare-slider' ||
    effKind === 'contact-sheet' ||
    /\.(png|jpg|jpeg|webp|gif|bmp)$/i.test(effRelPath ?? '');
  const isVideoOut = effKind === 'video' || /\.(mp4|webm|mov|mkv)$/i.test(effRelPath ?? '');
  const isAudioOut = effKind === 'audio' || /\.(wav|mp3|flac|ogg|m4a)$/i.test(effRelPath ?? '');
  const mediaUrl =
    isImageOut && effRelPath
      ? resolveLocalAssetUrl(effRelPath, 640)
      : (isVideoOut || isAudioOut) && effRelPath
        ? resolveLocalAssetUrl(effRelPath)
        : '';

  return (
    <div
      style={{
        left: parentNode.width + 52,
        top: 0,
        width: 220,
      }}
      onPointerDown={(e) => e.stopPropagation()}
      onWheel={(e) => e.stopPropagation()}
      className="absolute z-20"
    >
      {/* Clean hairline connector from Execution Node upper-right to Tail top-left */}
      <svg
        width={54}
        height={24}
        style={{ top: 18 }}
        className="absolute -left-[52px] pointer-events-none overflow-visible"
      >
        <line
          x1={0}
          y1={12}
          x2={52}
          y2={12}
          stroke="var(--vd-edge-selected)"
          strokeWidth={2}
          strokeLinecap="round"
        />
      </svg>

      {/* Solid Opaque Updream-Styled Tail Card */}
      <div className="rounded-[8px] border border-line-strong bg-surface-panel shadow-node p-2.5 space-y-2 relative">
        <div className="flex items-center justify-between gap-1.5 text-[11px] font-semibold text-ink-primary">
          <span className="flex items-center gap-1.5 truncate">
            <FileOutput className="w-3.5 h-3.5 shrink-0 text-ink-secondary" />
            <span className="truncate">{tail.title}</span>
          </span>
          <span
            className={`text-[10px] px-1.5 py-0.5 rounded font-mono font-semibold shrink-0 ${
              tail.exitCode === 0 ? 'bg-emerald-700 text-white' : 'bg-rose-600 text-white'
            }`}
          >
            {tail.exitCode === 0 ? '成功' : `码 ${tail.exitCode}`}
          </span>
        </div>

        {isCompareSlider ? (
          <CompareSliderPreview
            leftUrl={resolveLocalAssetUrl(effCompareLeft, 640)}
            rightUrl={resolveLocalAssetUrl(effCompareRight, 640)}
            heatmapUrl={effHeatmap ? resolveLocalAssetUrl(effHeatmap, 640) : undefined}
            title={tail.title}
          />
        ) : isContactSheet && mediaUrl ? (
          <ContactSheetPreview
            imageUrl={mediaUrl}
            sheetMetaPath={effSheetMeta}
            title={tail.title}
          />
        ) : isImageOut && mediaUrl ? (
          <div className="w-full h-32 rounded-md overflow-hidden bg-surface-base border border-line-subtle flex items-center justify-center">
            <img
              src={mediaUrl}
              alt={tail.title}
              decoding="async"
              loading="lazy"
              className="w-full h-full object-contain"
            />
          </div>
        ) : isVideoOut && mediaUrl ? (
          <div className="w-full h-32 rounded-md overflow-hidden bg-black border border-line-subtle">
            <video
              key={mediaUrl}
              src={mediaUrl}
              controls
              muted
              playsInline
              preload="metadata"
              className="w-full h-full object-contain"
            />
          </div>
        ) : isAudioOut && mediaUrl ? (
          <div className="w-full rounded-md bg-surface-elevated border border-line-subtle p-2 space-y-1">
            <audio key={mediaUrl} src={mediaUrl} controls className="w-full h-8" />
            {effPreview && (
              <div className="text-[10px] font-mono text-ink-muted truncate">{effPreview}</div>
            )}
          </div>
        ) : effKind === 'markdown' ? (
          <div
            onClick={() => setTailDetailNodeId(parentNode.nodeId)}
            title="点击打开产物详情中窗口查看完整 Markdown"
            className="max-h-40 overflow-y-auto bg-surface-elevated hover:border-brand border border-line-subtle rounded-md p-2 text-[10.5px] cursor-pointer transition-colors"
          >
            <MarkdownRenderer content={effPreview || '产物已就绪'} />
          </div>
        ) : (
          <div
            onClick={() => setTailDetailNodeId(parentNode.nodeId)}
            title="点击打开产物详情中窗口查看完整文本"
            className="text-[11px] text-ink-primary line-clamp-3 whitespace-pre-wrap leading-snug bg-surface-elevated hover:border-brand border border-line-subtle rounded-md p-2 font-mono cursor-pointer transition-colors"
          >
            {effPreview || effRelPath || '产物已就绪'}
          </div>
        )}

        {/* 结构化微回执胶囊（本地耗时/分辨率/峰值显存 或 云端剩余额度） */}
        {tail.receipt && (
          <div className="flex flex-wrap gap-1 pt-0.5 text-[9.5px] font-mono">
            {typeof tail.receipt.elapsedSec === 'number' && (
              <span className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-ink-primary">
                {tail.receipt.elapsedSec >= 60
                  ? `${Math.floor(tail.receipt.elapsedSec / 60)}m${Math.round(tail.receipt.elapsedSec % 60)}s`
                  : `${tail.receipt.elapsedSec.toFixed(1)}s`}
              </span>
            )}
            {tail.receipt.resolution && (
              <span className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-ink-secondary">
                {tail.receipt.resolution}
                {tail.receipt.frames ? `·${tail.receipt.frames}f` : ''}
              </span>
            )}
            {typeof tail.receipt.peakVramMb === 'number' && (
              <span
                className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-ink-secondary"
                title={
                  tail.receipt.wddmSharedMb
                    ? `WDDM Shared ${tail.receipt.wddmSharedMb.toFixed(0)}MB`
                    : '峰值显存'
                }
              >
                VRAM {(tail.receipt.peakVramMb / 1024).toFixed(1)}G
              </span>
            )}
            {tail.receipt.vramCleaned && (
              <span className="px-1.5 py-0.5 rounded bg-emerald-700 text-white font-semibold">
                已清显存
              </span>
            )}
            {typeof tail.receipt.remainingQuota === 'number' && (
              <span className="px-1.5 py-0.5 rounded bg-sky-700 text-white font-semibold">
                余量 {tail.receipt.quotaCurrency ?? ''}
                {tail.receipt.remainingQuota}
              </span>
            )}
          </div>
        )}

        {/* 多结果弹窗切换 + 详情中窗口按钮 */}
        <div className="flex items-center justify-between gap-1 pt-0.5">
          <button
            type="button"
            onClick={() => setPickerOpen((v) => !v)}
            className="flex-1 min-w-0 h-6 px-2 rounded-md bg-surface-elevated hover:bg-brand/15 border border-line-subtle hover:border-brand/50 text-[10.5px] text-ink-secondary hover:text-ink-primary flex items-center justify-between gap-1 transition-colors"
          >
            <span className="inline-flex items-center gap-1 truncate">
              <Layers className="w-3 h-3 shrink-0" />
              <span>
                结果 {activeIdx + 1}/{history.length}
              </span>
            </span>
            <ChevronDown className="w-3 h-3 shrink-0" />
          </button>
          <button
            type="button"
            title="打开产物详情中窗口（查看完整文本与微回执）"
            onClick={() => setTailDetailNodeId(parentNode.nodeId)}
            className="h-6 px-2 rounded-md bg-surface-elevated hover:bg-brand hover:text-white border border-line-subtle text-[10.5px] text-ink-primary inline-flex items-center gap-1 shrink-0 transition-colors"
          >
            <Expand className="w-3 h-3" />
            <span>详情</span>
          </button>
        </div>

        {/* 多生成结果切换弹窗 */}
        {pickerOpen && (
          <div
            onPointerDown={(e) => e.stopPropagation()}
            onWheel={(e) => e.stopPropagation()}
            className="vd-glass-strong absolute left-0 top-full mt-2 z-[520] w-64 rounded-xl p-2 space-y-1.5 shadow-2xl"
          >
            <div className="flex items-center justify-between px-1 pb-1 border-b border-line-subtle">
              <span className="text-[11px] font-semibold text-ink-primary">
                切换生成结果 ({history.length})
              </span>
              <button
                type="button"
                onClick={() => setPickerOpen(false)}
                className="p-0.5 rounded text-ink-muted hover:text-ink-primary"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            </div>
            <div className="max-h-52 overflow-y-auto space-y-1 pr-0.5">
              {[...history]
                .map((item, idx) => ({ item, idx }))
                .reverse()
                .map(({ item, idx }) => {
                  const isActive = idx === activeIdx;
                  const timeStr = item.updatedAtMs
                    ? new Date(item.updatedAtMs).toLocaleTimeString([], {
                        hour: '2-digit',
                        minute: '2-digit',
                        second: '2-digit',
                      })
                    : '';
                  return (
                    <button
                      key={`${item.tailId}_${idx}`}
                      type="button"
                      onClick={() => {
                        selectTailResult(parentNode.nodeId, idx);
                        setPickerOpen(false);
                      }}
                      className={`w-full text-left rounded-lg px-2 py-1.5 border transition-colors ${
                        isActive
                          ? 'border-brand bg-brand/15 text-ink-primary'
                          : 'border-transparent hover:bg-surface-elevated text-ink-secondary'
                      }`}
                    >
                      <div className="flex items-center justify-between gap-1 text-[11px] font-medium">
                        <span className="truncate">
                          #{idx + 1} {item.title}
                        </span>
                        <span className="inline-flex items-center gap-1 shrink-0 text-[10px] font-mono text-ink-muted">
                          {timeStr}
                          {isActive && <Check className="w-3 h-3 text-brand" />}
                        </span>
                      </div>
                      <div className="text-[10px] text-ink-muted line-clamp-2 mt-0.5 font-mono">
                        {item.textPreview || item.fileRelativePath || '无文本预览'}
                      </div>
                    </button>
                  );
                })}
            </div>
          </div>
        )}

        {/* 多产物右侧垂直页签 + 每个页签独立 '+' 牵线口（如 UVR 人声/伴奏双轨） */}
        {outputs && outputs.length > 0 ? (
          <div className="absolute left-full top-1.5 pl-1 flex flex-col gap-1 z-[75]">
            {outputs.map((item, idx) => {
              const isTabActive = idx === activeOutputIdx;
              return (
                <div key={item.outputId} className="flex items-center gap-0.5">
                  <button
                    type="button"
                    title={`切换查看输出：${item.label} (${item.outputKind})`}
                    onClick={(e) => {
                      e.stopPropagation();
                      selectTailOutputTab(parentNode.nodeId, idx);
                    }}
                    className={`h-6 px-2 rounded-r-md border text-[10.5px] font-medium whitespace-nowrap shadow-sm transition-colors ${
                      isTabActive
                        ? 'border-brand bg-brand text-white font-semibold'
                        : 'border-line-strong bg-surface-panel text-ink-secondary hover:text-ink-primary hover:border-brand'
                    }`}
                  >
                    {item.label}
                  </button>
                  <button
                    type="button"
                    title={`从此输出「${item.label}」拖出连线`}
                    onPointerDown={(e) => onStartConnectFromTail(e, parentNode, item.outputId)}
                    className="w-7 h-7 rounded-full vd-updream-port shadow flex items-center justify-center cursor-crosshair shrink-0"
                  >
                    <Plus className="w-3.5 h-3.5" />
                  </button>
                </div>
              );
            })}
          </div>
        ) : (
          <button
            type="button"
            title="从小尾巴拖出连线"
            onPointerDown={(e) => onStartConnectFromTail(e, parentNode, '__tail__')}
            className={`group absolute -right-[58px] top-1/2 -translate-y-1/2 z-[75] w-[60px] h-[84px] flex items-center justify-end pr-[10px] cursor-crosshair bg-transparent transition-opacity ${
              showPort ? 'opacity-100' : 'opacity-85 hover:opacity-100'
            }`}
          >
            <span className="vd-updream-port shadow">
              <Plus className="w-3.5 h-3.5" />
            </span>
          </button>
        )}
      </div>
    </div>
  );
}
