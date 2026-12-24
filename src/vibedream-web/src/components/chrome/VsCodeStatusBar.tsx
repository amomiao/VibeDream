import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Check,
  Cpu,
  Focus,
  Maximize2,
  Package,
  PanelLeft,
  SlidersHorizontal,
  Trash2,
} from 'lucide-react';
import { useEffect, useState } from 'react';

interface GpuStats {
  available: boolean;
  usedMb?: number;
  totalMb?: number;
  tempC?: number;
  powerW?: number;
  name?: string;
}

interface VsCodeStatusBarProps {
  onResetZoom: () => void;
}

export function VsCodeStatusBar({ onResetZoom }: VsCodeStatusBarProps) {
  const manifest = useGraphCanvasStore((s) => s.manifest);
  const graph = useGraphCanvasStore((s) => s.graph);
  const savingState = useGraphCanvasStore((s) => s.savingState);

  const focusMode = useWorkspaceUiStore((s) => s.focusMode);
  const toggleFocusMode = useWorkspaceUiStore((s) => s.toggleFocusMode);
  const sidebarOpen = useWorkspaceUiStore((s) => s.sidebarOpen);
  const toggleSidebar = useWorkspaceUiStore((s) => s.toggleSidebar);
  const openModManager = useWorkspaceUiStore((s) => s.openModManager);
  const setQuickParamOpen = useWorkspaceUiStore((s) => s.setQuickParamOpen);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const [gpu, setGpu] = useState<GpuStats | null>(null);
  const [cleaningVram, setCleaningVram] = useState(false);

  useEffect(() => {
    let active = true;
    const poll = () => {
      void invokeHost<GpuStats>('sys.gpuStats')
        .then((res) => {
          if (active && res && typeof res.available === 'boolean') setGpu(res);
        })
        .catch(() => {});
    };
    poll();
    const timer = window.setInterval(poll, 8000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, []);

  const handleCleanupVram = async () => {
    setCleaningVram(true);
    try {
      const res = await invokeHost<{ killedPids?: number[]; after?: GpuStats }>('sys.cleanupVram');
      if (res?.after) setGpu(res.after);
      const n = res?.killedPids?.length ?? 0;
      pushToast(
        n > 0 ? `已清理 ${n} 个托管推理进程并释放显存` : '未发现残留的托管推理进程',
        n > 0 ? 'success' : 'info',
      );
    } catch {
      pushToast('显存清理调用失败', 'error');
    } finally {
      setCleaningVram(false);
    }
  };

  const nodeCount = graph?.nodes.length ?? 0;
  const edgeCount = graph?.edges.length ?? 0;
  const zoomPct = Math.round((graph?.viewport.zoom ?? 1) * 100);
  const modCount = manifest?.enabledMods.length ?? 1;

  return (
    <footer
      id="vd-statusbar"
      className="shrink-0 border-t border-line-subtle bg-surface-ribbon px-3 flex items-center justify-between text-ink-secondary select-none z-[400]"
    >
      <div className="flex items-center gap-3 min-w-0">
        <span className="inline-flex items-center gap-1 text-emerald-500 font-medium">
          <Check className="w-3.5 h-3.5" />
          {savingState === 'saving' ? '保存中...' : '已保存'}
        </span>

        <button
          type="button"
          onClick={() => openModManager('mods')}
          className="inline-flex items-center gap-1 hover:text-brand"
          title="模组管理"
        >
          <Package className="w-3.5 h-3.5 text-brand" />
          <span>模组 {modCount}</span>
        </button>

        <span className="hidden sm:inline text-ink-muted">
          节点 {nodeCount} · 连线 {edgeCount}
        </span>

        {gpu?.available && typeof gpu.usedMb === 'number' && typeof gpu.totalMb === 'number' && (
          <div className="hidden md:flex items-center gap-1.5 pl-2 border-l border-line-subtle">
            <span
              title={`${gpu.name ?? 'GPU'} · ${gpu.powerW ? `${Math.round(gpu.powerW)}W` : ''}`}
              className={`inline-flex items-center gap-1 font-mono text-[11px] ${
                gpu.usedMb / Math.max(1, gpu.totalMb) > 0.85
                  ? 'text-rose-500 font-semibold'
                  : 'text-ink-secondary'
              }`}
            >
              <Cpu className="w-3.5 h-3.5 shrink-0" />
              GPU {(gpu.usedMb / 1024).toFixed(1)}/{(gpu.totalMb / 1024).toFixed(1)}G
              {typeof gpu.tempC === 'number' ? ` · ${Math.round(gpu.tempC)}°C` : ''}
            </span>
            <button
              type="button"
              disabled={cleaningVram}
              onClick={() => void handleCleanupVram()}
              title="一键清理残留的托管 ComfyUI/Python 推理进程释放显存"
              className="px-1.5 py-0.5 rounded bg-surface-elevated hover:bg-rose-600 hover:text-white border border-line-subtle text-[10.5px] inline-flex items-center gap-1 transition-colors disabled:opacity-50"
            >
              <Trash2 className="w-3 h-3" />
              <span>{cleaningVram ? '清理中' : '清显存'}</span>
            </button>
          </div>
        )}
      </div>

      <div className="flex items-center gap-2">
        <button
          type="button"
          onClick={toggleSidebar}
          title="切换左侧导航栏"
          className={`px-1.5 py-0.5 rounded flex items-center gap-1 ${
            sidebarOpen ? 'text-brand bg-brand/10' : 'hover:text-ink-primary'
          }`}
        >
          <PanelLeft className="w-3.5 h-3.5" />
          <span className="hidden sm:inline">侧栏</span>
        </button>

        <button
          type="button"
          onClick={() => setQuickParamOpen(true)}
          title="视图与参数"
          className="px-1.5 py-0.5 rounded hover:text-ink-primary flex items-center gap-1"
        >
          <SlidersHorizontal className="w-3.5 h-3.5" />
          <span>F1</span>
        </button>

        <button
          type="button"
          onClick={onResetZoom}
          title="重置画布缩放"
          className="px-1.5 py-0.5 rounded font-mono hover:bg-surface-elevated hover:text-ink-primary flex items-center gap-1"
        >
          <Maximize2 className="w-3 h-3" />
          {zoomPct}%
        </button>

        <button
          type="button"
          onClick={toggleFocusMode}
          title={focusMode ? '退出专注模式' : '进入专注模式'}
          className={`px-2 py-0.5 rounded flex items-center gap-1 font-medium transition-colors ${
            focusMode ? 'bg-brand text-white' : 'hover:bg-surface-elevated hover:text-ink-primary'
          }`}
        >
          <Focus className="w-3.5 h-3.5" />
          <span>{focusMode ? '退出专注' : '专注'}</span>
        </button>
      </div>
    </footer>
  );
}
