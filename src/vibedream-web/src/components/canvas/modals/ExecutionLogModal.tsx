import { invokeHost } from '@/bridge/ipcBridge';
import {
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
} from '@/lib/executionPresets';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { AlertTriangle, Clock, Copy, Cpu, Flame, Square, Terminal, Trash2, X } from 'lucide-react';
import { useEffect, useMemo, useRef, useState } from 'react';

interface GpuStats {
  available: boolean;
  usedMb?: number;
  totalMb?: number;
  tempC?: number;
  powerW?: number;
  name?: string;
}

function formatDuration(sec: number): string {
  if (!Number.isFinite(sec) || sec < 0) return '--';
  if (sec < 60) return `${Math.round(sec)}s`;
  const m = Math.floor(sec / 60);
  const s = Math.round(sec % 60);
  return `${m}m${s < 10 ? '0' : ''}${s}s`;
}

/**
 * 执行节点实时日志与监控中窗口：
 * - 实时显存占用、GPU 温度/功耗、进度百分比与预计剩余时间 (ETA) 预测；
 * - WDDM 爆显存回落内存告警高亮与一键停止/清理显存；
 * - 完整可滚动、可筛选、可复制的实时日志流。
 */
export function ExecutionLogModal() {
  const nodeId = useWorkspaceUiStore((s) => s.execLogNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setExecLogNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const liveProgress = useGraphCanvasStore((s) => (nodeId ? s.execProgressMap[nodeId] : undefined));
  const taskStartedAtMs = useGraphCanvasStore((s) =>
    nodeId ? s.execStartedAtMap[nodeId] : undefined,
  );
  const execLogs = useGraphCanvasStore((s) => s.execLogs);
  const enabledProfiles = useGraphCanvasStore((s) => s.enabledProfiles);
  const allMods = useGraphCanvasStore((s) => s.allMods);
  const cancelSingleNode = useGraphCanvasStore((s) => s.cancelSingleNode);

  const [filter, setFilter] = useState('');
  const [autoScroll, setAutoScroll] = useState(true);
  const [gpu, setGpu] = useState<GpuStats | null>(null);
  const [nowMs, setNowMs] = useState<number>(() => Date.now());
  const logBoxRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!nodeId) return;
    setNowMs(Date.now());
    let active = true;
    const pollGpu = () => {
      void invokeHost<GpuStats>('sys.gpuStats')
        .then((res) => {
          if (active && res && typeof res.available === 'boolean') setGpu(res);
        })
        .catch(() => {});
    };
    pollGpu();
    const gpuTimer = window.setInterval(pollGpu, 3000);
    const clockTimer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => {
      active = false;
      window.clearInterval(gpuTimer);
      window.clearInterval(clockTimer);
    };
  }, [nodeId]);

  const activePreset = useMemo(() => {
    if (!node) return undefined;
    const presets = resolveExecutionProfilesForNode(node.modId, enabledProfiles);
    const id = resolveDefaultProfileIdForNode(node, presets, allMods);
    return presets.find((p) => p.id === id) ?? presets[0];
  }, [node, enabledProfiles, allMods]);

  const lines = useMemo(() => {
    if (!node) return [];
    const live = execLogs
      .filter((l) => l.nodeId === node.nodeId)
      .map((l) => `[${new Date(l.ts).toLocaleTimeString()}] ${l.line}`);
    if (live.length > 0) return live;
    const fallback: string[] = [];
    if (node.execution?.lastStdout) {
      for (const ln of node.execution.lastStdout.split(/\r?\n/)) {
        if (ln.trim()) fallback.push(ln);
      }
    }
    if (node.execution?.lastStderr) {
      for (const ln of node.execution.lastStderr.split(/\r?\n/)) {
        if (ln.trim()) fallback.push(`[ERR] ${ln}`);
      }
    }
    return fallback;
  }, [node, execLogs]);

  const filteredLines = useMemo(() => {
    const q = filter.trim().toLowerCase();
    if (!q) return lines;
    return lines.filter((l) => l.toLowerCase().includes(q));
  }, [lines, filter]);

  const lineCount = filteredLines.length;
  useEffect(() => {
    void lineCount;
    if (!autoScroll || !logBoxRef.current) return;
    logBoxRef.current.scrollTop = logBoxRef.current.scrollHeight;
  }, [lineCount, autoScroll]);

  if (!nodeId || !node) return null;

  const isRunning = node.executionState === 'running';
  const pct = liveProgress ? Math.max(0, Math.min(100, liveProgress.percent)) : isRunning ? 0 : 100;

  // 智能预测剩余时间 (ETA)：始终基于真实任务启动时间戳计算，而非打开监控弹窗的时间
  const effectiveStartMs = taskStartedAtMs ?? node.updatedAtMs ?? nowMs;
  const elapsedSec =
    !isRunning && typeof node.tailAttachment?.receipt?.elapsedSec === 'number'
      ? node.tailAttachment.receipt.elapsedSec
      : isRunning
        ? Math.max(0, (nowMs - effectiveStartMs) / 1000)
        : 0;
  const estTotalSec = activePreset?.estimatedRuntimeSec;
  let etaLabel = '--';
  if (!isRunning) {
    etaLabel = node.executionState === 'success' ? '已完成' : '未运行';
  } else if (pct >= 15 && pct < 100 && elapsedSec > 5) {
    const projTotal = (elapsedSec / pct) * 100;
    const remain = Math.max(0, projTotal - elapsedSec);
    etaLabel = `约 ${formatDuration(remain)}`;
  } else if (estTotalSec && estTotalSec > 0) {
    const remain = Math.max(0, estTotalSec * (1 - pct / 100));
    etaLabel = `预估 ${formatDuration(remain)}`;
  } else {
    etaLabel = '计算中...';
  }

  const vramUsed = liveProgress?.vramUsedMb ?? gpu?.usedMb;
  const vramTotal = liveProgress?.vramTotalMb ?? gpu?.totalMb;
  const tempC = liveProgress?.tempC ?? gpu?.tempC;
  const powerW = liveProgress?.powerW ?? gpu?.powerW;

  const handleCopyLogs = async () => {
    try {
      await navigator.clipboard.writeText(filteredLines.join('\n'));
      pushToast('已复制全部日志到剪贴板', 'success');
    } catch {
      pushToast('复制日志失败', 'error');
    }
  };

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1060] bg-black/60 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="vd-glass-strong vd-ui-scaled w-[820px] max-w-[94vw] h-[620px] max-h-[88vh] rounded-2xl flex flex-col overflow-hidden shadow-2xl">
        {/* Header */}
        <div className="h-12 shrink-0 border-b border-line-subtle px-4 flex items-center justify-between gap-2">
          <div className="flex items-center gap-2 min-w-0">
            <Terminal className="w-4 h-4 text-brand shrink-0" />
            <span className="font-bold text-ink-primary truncate">
              运行日志与实时监控 · {node.title}
            </span>
            <span
              className={`px-2 py-0.5 rounded-full text-[10.5px] font-semibold shrink-0 ${
                isRunning
                  ? 'bg-sky-700 text-white'
                  : node.executionState === 'success'
                    ? 'bg-emerald-700 text-white'
                    : node.executionState === 'failure'
                      ? 'bg-rose-600 text-white'
                      : 'bg-surface-elevated text-ink-secondary border border-line-subtle'
              }`}
            >
              {isRunning
                ? '运行中'
                : node.executionState === 'success'
                  ? '执行成功'
                  : node.executionState === 'failure'
                    ? '执行失败'
                    : '待执行'}
            </span>
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            {isRunning && (
              <button
                type="button"
                onClick={() => {
                  void cancelSingleNode(node.nodeId);
                  pushToast('已发送停止执行信号', 'info');
                }}
                className="inline-flex items-center gap-1 rounded-lg bg-rose-600 hover:bg-rose-500 text-white px-2.5 py-1 text-xs font-semibold"
              >
                <Square className="w-3 h-3 fill-current" />
                停止任务
              </button>
            )}
            <button
              type="button"
              onClick={async () => {
                const res = await invokeHost<{ killedPids?: number[] }>('sys.cleanupVram');
                const n = res?.killedPids?.length ?? 0;
                pushToast(
                  n > 0 ? `已清理 ${n} 个托管推理进程` : '未发现残留托管进程',
                  n > 0 ? 'success' : 'info',
                );
              }}
              className="inline-flex items-center gap-1 rounded-lg bg-surface-elevated hover:bg-rose-600 hover:text-white border border-line-subtle px-2.5 py-1 text-xs text-ink-primary transition-colors"
            >
              <Trash2 className="w-3 h-3" />
              清显存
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

        {/* Telemetry Dashboard */}
        <div className="shrink-0 p-3.5 border-b border-line-subtle bg-surface-panel/60 space-y-2.5">
          {liveProgress?.spillWarning && (
            <div className="rounded-xl bg-rose-700 text-white px-3 py-2 text-xs flex items-center gap-2 font-medium">
              <AlertTriangle className="w-4 h-4 shrink-0" />
              <span>{liveProgress.spillReason || '疑似爆显存回落系统内存，建议立即中止任务'}</span>
            </div>
          )}

          <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5">
            <div className="rounded-xl bg-surface-elevated border border-line-subtle p-2.5 space-y-1">
              <div className="text-[10.5px] text-ink-muted">当前进度 / 阶段</div>
              <div className="font-mono text-sm font-bold text-ink-primary">
                {Math.round(pct)}%
                {liveProgress?.step !== undefined && liveProgress?.totalSteps
                  ? ` (${liveProgress.step}/${liveProgress.totalSteps})`
                  : ''}
              </div>
              <div className="text-[10.5px] text-ink-secondary truncate">
                {liveProgress?.stage || (isRunning ? '执行中' : '空闲')}
              </div>
            </div>

            <div className="rounded-xl bg-surface-elevated border border-line-subtle p-2.5 space-y-1">
              <div className="text-[10.5px] text-ink-muted inline-flex items-center gap-1">
                <Clock className="w-3 h-3" />
                预计剩余时间 (ETA)
              </div>
              <div className="font-mono text-sm font-bold text-ink-primary">{etaLabel}</div>
              <div className="text-[10.5px] text-ink-secondary font-mono">
                已耗 {formatDuration(elapsedSec)}
                {estTotalSec ? ` / 参考 ${formatDuration(estTotalSec)}` : ''}
              </div>
            </div>

            <div className="rounded-xl bg-surface-elevated border border-line-subtle p-2.5 space-y-1">
              <div className="text-[10.5px] text-ink-muted inline-flex items-center gap-1">
                <Cpu className="w-3 h-3" />
                GPU 显存占用
              </div>
              <div className="font-mono text-sm font-bold text-ink-primary">
                {typeof vramUsed === 'number'
                  ? `${(vramUsed / 1024).toFixed(2)}${typeof vramTotal === 'number' ? ` / ${(vramTotal / 1024).toFixed(1)}` : ''} GB`
                  : '未检测到 GPU'}
              </div>
              <div className="text-[10.5px] text-ink-secondary truncate">
                {liveProgress?.wddmSharedMb
                  ? `WDDM Shared ${Math.round(liveProgress.wddmSharedMb)} MB`
                  : gpu?.name || 'NVIDIA Telemetry'}
              </div>
            </div>

            <div className="rounded-xl bg-surface-elevated border border-line-subtle p-2.5 space-y-1">
              <div className="text-[10.5px] text-ink-muted inline-flex items-center gap-1">
                <Flame className="w-3 h-3" />
                温度与功耗
              </div>
              <div className="font-mono text-sm font-bold text-ink-primary">
                {typeof tempC === 'number' ? `${Math.round(tempC)}°C` : '--'}
                {typeof powerW === 'number' ? ` · ${Math.round(powerW)}W` : ''}
              </div>
              <div className="text-[10.5px] text-ink-secondary truncate">
                {activePreset?.name || node.execution?.configProfileName || '默认配置'}
              </div>
            </div>
          </div>

          {/* Progress Bar */}
          <div className="space-y-1">
            <div className="w-full h-2 rounded-full bg-surface-elevated overflow-hidden border border-line-subtle">
              <div
                className={`h-full rounded-full transition-all duration-300 ${
                  liveProgress?.spillWarning ? 'bg-rose-600' : 'bg-brand'
                }`}
                style={{ width: `${Math.max(isRunning ? 3 : 0, pct)}%` }}
              />
            </div>
            {liveProgress?.message && (
              <div className="text-[11px] text-ink-secondary truncate">{liveProgress.message}</div>
            )}
          </div>
        </div>

        {/* Log Filter Bar */}
        <div className="shrink-0 px-4 py-2 border-b border-line-subtle flex items-center justify-between gap-2 text-xs">
          <input
            value={filter}
            onChange={(e) => setFilter(e.target.value)}
            placeholder="过滤日志关键词（如 PROGRESS / ERR / VRAM）..."
            className="flex-1 rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1 text-ink-primary outline-none focus:border-brand"
          />
          <label className="inline-flex items-center gap-1.5 text-ink-secondary cursor-pointer shrink-0">
            <input
              type="checkbox"
              checked={autoScroll}
              onChange={(e) => setAutoScroll(e.target.checked)}
              className="accent-brand"
            />
            自动滚底
          </label>
          <button
            type="button"
            onClick={() => void handleCopyLogs()}
            className="inline-flex items-center gap-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand px-2.5 py-1 text-ink-primary shrink-0"
          >
            <Copy className="w-3 h-3" />
            复制日志 ({filteredLines.length})
          </button>
        </div>

        {/* Log Content */}
        <div
          ref={logBoxRef}
          className="flex-1 min-h-0 overflow-y-auto p-3.5 bg-surface-base font-mono text-[11.5px] leading-relaxed text-ink-primary select-text space-y-0.5"
        >
          {filteredLines.length === 0 ? (
            <div className="text-ink-muted text-center py-10">暂无日志输出</div>
          ) : (
            filteredLines.map((ln, idx) => (
              <div
                key={`lg_${idx}`}
                className={`break-all whitespace-pre-wrap ${
                  ln.includes('[ERR]') || ln.includes('失败')
                    ? 'text-rose-500 font-medium'
                    : ln.includes('VIBEDREAM_PROGRESS') || ln.includes('[PROGRESS]')
                      ? 'text-sky-500'
                      : 'text-ink-primary'
                }`}
              >
                {ln}
              </div>
            ))
          )}
        </div>
      </div>
    </div>
  );
}
