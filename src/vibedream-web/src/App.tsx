import type {
  CanvasNodeIR,
  ExecutionProgressEvent,
  WorkspacePayload,
} from '@/bridge/contractTypes';
import { invokeHost, subscribeHostEvent } from '@/bridge/ipcBridge';
import { DumbCanvasViewport } from '@/components/canvas/DumbCanvasViewport';
import { ExecutionConfigModal } from '@/components/canvas/modals/ExecutionConfigModal';
import { ExecutionLogModal } from '@/components/canvas/modals/ExecutionLogModal';
import { ModuleConfigIrModal } from '@/components/canvas/modals/ModuleConfigIrModal';
import { TailDetailModal } from '@/components/canvas/modals/TailDetailModal';
import { TextDetailEditorModal } from '@/components/canvas/modals/TextDetailEditorModal';
import { FileBackstageView } from '@/components/chrome/FileBackstageView';
import { FluentRibbon } from '@/components/chrome/FluentRibbon';
import { QuickParamPanel } from '@/components/chrome/QuickParamPanel';
import { VsCodeStatusBar } from '@/components/chrome/VsCodeStatusBar';
import { ExplorerSidebar } from '@/components/sidebars/ExplorerSidebar';
import { ModManagerModal } from '@/components/sidebars/ModManagerModal';
import { zoomAtPoint } from '@/lib/canvasMath';
import { evaluateCanvasEdgeUsage } from '@/lib/edgeUsage';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { CheckCircle2, Info, RefreshCw, X, XCircle } from 'lucide-react';
import { useCallback, useEffect, useRef, useState } from 'react';

export function App() {
  const canvasRef = useRef<HTMLDivElement>(null);

  const bootstrap = useGraphCanvasStore((s) => s.bootstrap);
  const addNodeFromPrototype = useGraphCanvasStore((s) => s.addNodeFromPrototype);
  const fitViewport = useGraphCanvasStore((s) => s.fitViewport);
  const focusNode = useGraphCanvasStore((s) => s.focusNode);
  const setViewport = useGraphCanvasStore((s) => s.setViewport);
  const undo = useGraphCanvasStore((s) => s.undo);
  const redo = useGraphCanvasStore((s) => s.redo);
  const deleteSelected = useGraphCanvasStore((s) => s.deleteSelected);
  const runSingleNode = useGraphCanvasStore((s) => s.runSingleNode);
  const runDagPipeline = useGraphCanvasStore((s) => s.runDagPipeline);
  const runBehaviorFromNode = useGraphCanvasStore((s) => s.runBehaviorFromNode);
  const appendExecLog = useGraphCanvasStore((s) => s.appendExecLog);
  const setExecProgress = useGraphCanvasStore((s) => s.setExecProgress);
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const applyWorkspacePayload = useGraphCanvasStore((s) => s.applyWorkspacePayload);

  const toasts = useWorkspaceUiStore((s) => s.toasts);
  const dismissToast = useWorkspaceUiStore((s) => s.dismissToast);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);
  const toggleAltKeytips = useWorkspaceUiStore((s) => s.toggleAltKeytips);
  const setAltKeytipsVisible = useWorkspaceUiStore((s) => s.setAltKeytipsVisible);
  const setFindBarOpen = useWorkspaceUiStore((s) => s.setFindBarOpen);
  const setQuickParamOpen = useWorkspaceUiStore((s) => s.setQuickParamOpen);
  const [externalDirty, setExternalDirty] = useState(false);

  useEffect(() => {
    void bootstrap().then(() => {
      const currentTheme = useWorkspaceUiStore.getState().theme;
      void invokeHost('settings.update', { theme: currentTheme }).catch(() => {});
    });
  }, [bootstrap]);

  // Subscribe to C# Host push events (live script logs, structured progress & shell open)
  useEffect(() => {
    const u1 = subscribeHostEvent('execLog', (payload) => {
      const p = payload as { nodeId?: string; line?: string } | null;
      if (p?.line) appendExecLog(p.nodeId ?? 'system', p.line);
    });
    const u2 = subscribeHostEvent('execProgress', (payload) => {
      const ev = payload as ExecutionProgressEvent | null;
      if (ev?.nodeId) setExecProgress(ev);
    });
    const u3 = subscribeHostEvent('workspaceOpened', (payload) => {
      if (payload) {
        setExternalDirty(false);
        applyWorkspacePayload(payload as WorkspacePayload);
      }
    });
    const u4 = subscribeHostEvent('externalCanvasChanged', () => {
      setExternalDirty(true);
    });
    return () => {
      u1();
      u2();
      u3();
      u4();
    };
  }, [appendExecLog, setExecProgress, applyWorkspacePayload]);

  // Global keyboard shortcuts (Alt short-press keytips, F1 quick params, Ctrl+F find, Ctrl+Z/Y)
  useEffect(() => {
    let altAlone = false;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Alt') {
        altAlone = true;
        return;
      }
      altAlone = false;

      if (e.key === 'F1') {
        e.preventDefault();
        setQuickParamOpen(true);
        return;
      }
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
        e.preventDefault();
        setFindBarOpen(true);
        return;
      }

      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;

      setAltKeytipsVisible(false);
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') {
        e.preventDefault();
        if (e.shiftKey) redo();
        else undo();
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') {
        e.preventDefault();
        redo();
      } else if (e.key === 'Delete' || e.key === 'Backspace') {
        deleteSelected();
      }
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.key === 'Alt' && altAlone) {
        e.preventDefault();
        toggleAltKeytips();
      }
      altAlone = false;
    };
    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('keyup', onKeyUp);
    };
  }, [
    deleteSelected,
    redo,
    setAltKeytipsVisible,
    setFindBarOpen,
    setQuickParamOpen,
    toggleAltKeytips,
    undo,
  ]);

  const getSize = useCallback(() => {
    const el = canvasRef.current;
    return { width: el?.clientWidth || 1200, height: el?.clientHeight || 760 };
  }, []);

  const handleSpawnPrototype = async (prototypeId: string) => {
    const vp = useGraphCanvasStore.getState().graph?.viewport ?? { x: 100, y: 80, zoom: 1 };
    const { width, height } = getSize();
    const wx = (width / 2 - vp.x) / vp.zoom - 140;
    const wy = (height / 2 - vp.y) / vp.zoom - 90;
    try {
      await addNodeFromPrototype(prototypeId, wx, wy);
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '创建节点失败', 'error');
    }
  };

  const handleBindLocalFile = async (nodeId?: string, worldPos?: { x: number; y: number }) => {
    try {
      const vp = useGraphCanvasStore.getState().graph?.viewport ?? { x: 100, y: 80, zoom: 1 };
      const { width, height } = getSize();
      const x = worldPos?.x ?? (width / 2 - vp.x) / vp.zoom - 140;
      const y = worldPos?.y ?? (height / 2 - vp.y) / vp.zoom - 90;
      const updated = await invokeHost<CanvasNodeIR | null>('file.pickAndBindNode', {
        nodeId,
        x,
        y,
      });
      if (!updated) return;
      upsertNode(updated);
      pushToast(`已绑定本地文件「${updated.title}」`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '文件绑定失败', 'error');
    }
  };

  const handleRunExecution = async (nodeId: string) => {
    const state = useGraphCanvasStore.getState();
    const g = state.graph;
    if (g) {
      const usageMap = evaluateCanvasEdgeUsage(
        g.nodes,
        g.edges,
        state.enabledProfiles,
        state.allMods,
      );
      const unusedEdges = g.edges.filter(
        (e) => e.targetNodeId === nodeId && usageMap.get(e.edgeId)?.used === false,
      );
      if (unusedEdges.length > 0) {
        pushToast(
          `预检提示：当前有 ${unusedEdges.length} 条输入连线超限或该配置不使用（点虚线），已自动跳过`,
          'info',
        );
      }
    }
    pushToast('正在运行节点脚本 (.bat/.ps1)...', 'info');
    try {
      const res = await runSingleNode(nodeId);
      pushToast(
        res.succeeded ? '执行成功，已在节点右侧拉出小尾巴！' : `执行失败: ${res.message}`,
        res.succeeded ? 'success' : 'error',
      );
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '执行异常', 'error');
    }
  };

  const handleRunDag = async () => {
    pushToast('正在按拓扑序推进 DAG 工作流...', 'info');
    try {
      const res = await runDagPipeline();
      pushToast(
        res.allSucceeded
          ? `DAG 推进完成：共成功执行 ${res.executedCount} 个节点`
          : `DAG 执行中断（已完成 ${res.executedCount} 个节点，请查看日志）`,
        res.allSucceeded ? 'success' : 'error',
      );
    } catch (err) {
      pushToast(err instanceof Error ? err.message : 'DAG 运行异常', 'error');
    }
  };

  const handleRunBehavior = async (nodeId: string) => {
    try {
      const trace = await runBehaviorFromNode(nodeId);
      const summary = trace.map((s) => `${s.title}[${s.resultState}]`).join(' → ');
      pushToast(`行为流执行完成: ${summary || '无后续分支'}`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '行为运行失败', 'error');
    }
  };

  return (
    <div className="h-screen w-screen flex flex-col bg-surface-base text-ink-primary overflow-hidden">
      {/* Top Microsoft Office Fluent 2 Dual-Mode Ribbon (84px Classic / 46px Compact) */}
      <FluentRibbon
        onSpawnPrototype={(pid) => void handleSpawnPrototype(pid)}
        onBindLocalFile={() => void handleBindLocalFile()}
        onFitScreen={() => {
          const { width, height } = getSize();
          fitViewport(width, height);
        }}
        onRunDag={() => void handleRunDag()}
      />

      {/* Middle Stage: Unity Inspector Sidebar + Updream-Grade Dumb Canvas Shell */}
      <div className="flex-1 min-h-0 flex overflow-hidden relative">
        {externalDirty && (
          <div className="vd-glass-strong absolute top-3 left-1/2 -translate-x-1/2 z-[650] rounded-full px-3.5 py-1.5 flex items-center gap-2.5 shadow-xl border border-amber-600/60 text-xs">
            <span className="font-medium text-ink-primary">检测到外部 CLI 更新了当前画布</span>
            <button
              type="button"
              onClick={async () => {
                try {
                  const payload = await invokeHost<WorkspacePayload>('ws.reloadActive');
                  if (payload) applyWorkspacePayload(payload);
                  setExternalDirty(false);
                  pushToast('已从磁盘重载最新画布状态', 'success');
                } catch (err) {
                  pushToast(err instanceof Error ? err.message : '重载失败', 'error');
                }
              }}
              className="inline-flex items-center gap-1 rounded-full bg-brand hover:bg-brand-hover text-white px-2.5 py-0.5 font-semibold"
            >
              <RefreshCw className="w-3 h-3" />
              一键重载
            </button>
            <button
              type="button"
              onClick={() => setExternalDirty(false)}
              className="rounded-full bg-surface-elevated hover:bg-surface-panel border border-line-subtle text-ink-secondary hover:text-ink-primary px-2.5 py-0.5"
            >
              保留当前
            </button>
          </div>
        )}
        <ExplorerSidebar
          onFocusNode={(nid) => {
            const { width, height } = getSize();
            focusNode(nid, width, height);
          }}
        />
        <DumbCanvasViewport
          containerRef={canvasRef}
          onBindLocalFile={(nid, pos) => void handleBindLocalFile(nid, pos)}
          onRunExecution={(nid) => void handleRunExecution(nid)}
          onRunBehavior={(nid) => void handleRunBehavior(nid)}
          onFocusNode={(nid) => {
            const { width, height } = getSize();
            focusNode(nid, width, height);
          }}
        />
      </div>

      {/* Bottom VS Code Utility Status Bar (Bidirectional Focus Mode) */}
      <VsCodeStatusBar
        onResetZoom={() => {
          const vp = useGraphCanvasStore.getState().graph?.viewport;
          if (!vp) return;
          const { width, height } = getSize();
          setViewport(zoomAtPoint(vp, width / 2, height / 2, 1));
        }}
      />

      {/* Overlays & Modals */}
      <FileBackstageView />
      <QuickParamPanel
        onFitScreen={() => {
          const { width, height } = getSize();
          fitViewport(width, height);
        }}
        onResetZoom={() => {
          const vp = useGraphCanvasStore.getState().graph?.viewport;
          if (!vp) return;
          const { width, height } = getSize();
          setViewport(zoomAtPoint(vp, width / 2, height / 2, 1));
        }}
      />
      <ModManagerModal />
      <TextDetailEditorModal />
      <ExecutionConfigModal onRunNode={(nid) => void handleRunExecution(nid)} />
      <ExecutionLogModal />
      <TailDetailModal />
      <ModuleConfigIrModal />

      {/* Toast Notifications */}
      {toasts.length > 0 && (
        <section
          aria-label="Notifications"
          className="fixed top-12 left-1/2 -translate-x-1/2 z-[1200] flex flex-col gap-2 pointer-events-none"
        >
          {toasts.map((item) => (
            <div
              key={item.id}
              className="vd-glass-strong pointer-events-auto flex items-center gap-2 rounded-xl px-4 py-2 text-xs text-ink-primary"
            >
              {item.tone === 'success' && <CheckCircle2 className="w-4 h-4 text-emerald-400" />}
              {item.tone === 'error' && <XCircle className="w-4 h-4 text-rose-400" />}
              {item.tone === 'info' && <Info className="w-4 h-4 text-brand" />}
              <span>{item.message}</span>
              <button
                type="button"
                onClick={() => dismissToast(item.id)}
                className="text-ink-muted hover:text-ink-primary"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            </div>
          ))}
        </section>
      )}
    </div>
  );
}

export default App;
