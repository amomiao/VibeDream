import type { TailAttachmentIR } from '@/bridge/contractTypes';
import { invokeHost, resolveLocalAssetUrl } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Copy, FileOutput, FolderOpen, Layers, X } from 'lucide-react';

/**
 * 产物小尾巴详情中窗口：
 * - 完整展示长文本产物（支持全选与一键复制）、大图/视频播放预览；
 * - 完整展示结构化微回执（耗时/分辨率/峰值显存/温度/云端剩余额度）；
 * - 支持在多份历史产物间快速切换及在资源管理器中定位文件。
 */
export function TailDetailModal() {
  const nodeId = useWorkspaceUiStore((s) => s.tailDetailNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setTailDetailNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const selectTailResult = useGraphCanvasStore((s) => s.selectTailResult);

  if (!nodeId || !node || !node.tailAttachment) return null;

  const tail = node.tailAttachment;
  const history: TailAttachmentIR[] =
    node.tailHistory && node.tailHistory.length > 0 ? node.tailHistory : [tail];
  const activeIdx =
    typeof node.activeTailIndex === 'number' &&
    node.activeTailIndex >= 0 &&
    node.activeTailIndex < history.length
      ? node.activeTailIndex
      : history.length - 1;

  const isImageOut =
    tail.outputKind === 'image' ||
    /\.(png|jpg|jpeg|webp|gif|bmp)$/i.test(tail.fileRelativePath ?? '');
  const isVideoOut =
    tail.outputKind === 'video' || /\.(mp4|webm|mov|mkv)$/i.test(tail.fileRelativePath ?? '');
  const mediaUrl =
    (isImageOut || isVideoOut) && tail.fileRelativePath
      ? resolveLocalAssetUrl(tail.fileRelativePath)
      : '';

  const receipt = tail.receipt;

  const handleCopyText = async () => {
    const content = tail.textPreview || tail.fileRelativePath || '';
    if (!content) return;
    try {
      await navigator.clipboard.writeText(content);
      pushToast('已复制产物文本内容', 'success');
    } catch {
      pushToast('复制失败', 'error');
    }
  };

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1060] bg-black/60 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="vd-glass-strong vd-ui-scaled w-[780px] max-w-[94vw] h-[600px] max-h-[88vh] rounded-2xl flex flex-col overflow-hidden shadow-2xl">
        {/* Header */}
        <div className="h-12 shrink-0 border-b border-line-subtle px-4 flex items-center justify-between gap-2">
          <div className="flex items-center gap-2 min-w-0">
            <FileOutput className="w-4 h-4 text-brand shrink-0" />
            <span className="font-bold text-ink-primary truncate">产物详情 · {tail.title}</span>
            <span
              className={`px-2 py-0.5 rounded-full text-[10.5px] font-semibold shrink-0 ${
                tail.exitCode === 0 ? 'bg-emerald-700 text-white' : 'bg-rose-600 text-white'
              }`}
            >
              {tail.exitCode === 0 ? '成功' : `退出码 ${tail.exitCode}`}
            </span>
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            {tail.fileRelativePath && (
              <button
                type="button"
                onClick={() =>
                  void invokeHost('file.reveal', { relativePath: tail.fileRelativePath })
                }
                className="inline-flex items-center gap-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-2.5 py-1 text-xs text-ink-primary"
              >
                <FolderOpen className="w-3.5 h-3.5" />
                打开文件位置
              </button>
            )}
            <button
              type="button"
              onClick={() => void handleCopyText()}
              className="inline-flex items-center gap-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-2.5 py-1 text-xs text-ink-primary"
            >
              <Copy className="w-3.5 h-3.5" />
              复制文本
            </button>
            <button
              type="button"
              onClick={() => setNodeId(null)}
              className="p-1.5 rounded-lg text-ink-muted hover:text-ink-primary"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex-1 min-h-0 overflow-y-auto p-4 space-y-4">
          {/* Media Preview if Image or Video */}
          {isVideoOut && mediaUrl && (
            <div className="w-full max-h-[300px] rounded-xl overflow-hidden bg-black border border-line-subtle flex items-center justify-center">
              <video
                key={mediaUrl}
                src={mediaUrl}
                controls
                playsInline
                className="w-full max-h-[300px] object-contain"
              />
            </div>
          )}
          {isImageOut && mediaUrl && (
            <div className="w-full max-h-[300px] rounded-xl overflow-hidden bg-surface-base border border-line-subtle flex items-center justify-center">
              <img
                src={mediaUrl}
                alt={tail.title}
                className="max-w-full max-h-[300px] object-contain"
              />
            </div>
          )}

          {/* Structured Receipt Details */}
          {receipt && (
            <div className="rounded-xl bg-surface-elevated/80 border border-line-subtle p-3 space-y-2">
              <div className="text-xs font-bold text-ink-secondary">结构化微回执</div>
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-xs font-mono">
                {typeof receipt.elapsedSec === 'number' && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2">
                    <div className="text-[10px] text-ink-muted">实际耗时</div>
                    <div className="font-semibold text-ink-primary">
                      {receipt.elapsedSec >= 60
                        ? `${Math.floor(receipt.elapsedSec / 60)}m${Math.round(receipt.elapsedSec % 60)}s`
                        : `${receipt.elapsedSec.toFixed(1)}s`}
                    </div>
                  </div>
                )}
                {receipt.resolution && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2">
                    <div className="text-[10px] text-ink-muted">分辨率 / 帧数</div>
                    <div className="font-semibold text-ink-primary">
                      {receipt.resolution}
                      {receipt.frames ? ` (${receipt.frames}f)` : ''}
                    </div>
                  </div>
                )}
                {typeof receipt.peakVramMb === 'number' && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2">
                    <div className="text-[10px] text-ink-muted">峰值显存 / WDDM</div>
                    <div className="font-semibold text-ink-primary">
                      {(receipt.peakVramMb / 1024).toFixed(2)} GB
                      {typeof receipt.wddmSharedMb === 'number'
                        ? ` / ${Math.round(receipt.wddmSharedMb)}M`
                        : ''}
                    </div>
                  </div>
                )}
                {(typeof receipt.peakTempC === 'number' || receipt.vramCleaned !== undefined) && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2">
                    <div className="text-[10px] text-ink-muted">峰值温度 / 显存清理</div>
                    <div className="font-semibold text-ink-primary">
                      {typeof receipt.peakTempC === 'number'
                        ? `${Math.round(receipt.peakTempC)}°C`
                        : '--'}
                      {receipt.vramCleaned ? ' · 已清理' : ''}
                    </div>
                  </div>
                )}
                {typeof receipt.remainingQuota === 'number' && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2">
                    <div className="text-[10px] text-ink-muted">云端剩余额度</div>
                    <div className="font-semibold text-ink-primary">
                      {receipt.quotaCurrency ?? ''}
                      {receipt.remainingQuota}
                      {typeof receipt.cloudCost === 'number' ? ` (本次 -${receipt.cloudCost})` : ''}
                    </div>
                  </div>
                )}
                {receipt.jobId && (
                  <div className="rounded-lg bg-surface-panel border border-line-subtle p-2 col-span-2">
                    <div className="text-[10px] text-ink-muted">任务 ID / 引擎</div>
                    <div className="font-semibold text-ink-primary truncate">
                      {receipt.jobId}
                      {receipt.providerId ? ` · ${receipt.providerId}` : ''}
                    </div>
                  </div>
                )}
              </div>
            </div>
          )}

          {/* Full Text Output */}
          <div className="space-y-1.5">
            <div className="flex items-center justify-between text-xs font-bold text-ink-secondary">
              <span>产物文本与摘要</span>
              {tail.fileRelativePath && (
                <span className="font-mono text-[10.5px] text-ink-muted truncate max-w-[420px]">
                  {tail.fileRelativePath}
                </span>
              )}
            </div>
            <div className="rounded-xl bg-surface-base border border-line-subtle p-3.5 font-mono text-xs leading-relaxed text-ink-primary whitespace-pre-wrap select-text min-h-[120px]">
              {tail.textPreview || '(无文本摘要)'}
            </div>
          </div>
        </div>

        {/* Footer: Multi-result switcher */}
        {history.length > 1 && (
          <div className="shrink-0 border-t border-line-subtle px-4 py-2.5 bg-surface-panel/70 flex items-center justify-between gap-2 text-xs">
            <span className="inline-flex items-center gap-1.5 text-ink-secondary font-medium">
              <Layers className="w-3.5 h-3.5" />
              历史结果 ({activeIdx + 1}/{history.length})
            </span>
            <div className="flex items-center gap-1 overflow-x-auto">
              {history.map((item, idx) => (
                <button
                  key={`${item.tailId}_${idx}`}
                  type="button"
                  onClick={() => selectTailResult(node.nodeId, idx)}
                  className={`px-2.5 py-1 rounded-lg font-mono text-[11px] border transition-colors shrink-0 ${
                    idx === activeIdx
                      ? 'border-brand bg-brand text-white font-semibold'
                      : 'border-line-subtle bg-surface-elevated text-ink-secondary hover:text-ink-primary'
                  }`}
                >
                  #{idx + 1}
                </button>
              ))}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
