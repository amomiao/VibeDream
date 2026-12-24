import type { CanvasNodeIR, CanvasPageEntry } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Blocks,
  Bot,
  ChevronDown,
  ChevronRight,
  Copy,
  FileCode2,
  FilePlus,
  FolderOpen,
  LayoutGrid,
  Pencil,
  Play,
  Plus,
  Terminal,
  Trash2,
  Type,
} from 'lucide-react';
import type React from 'react';
import { useEffect, useState } from 'react';

const EMPTY_NODES: CanvasNodeIR[] = [];
const EMPTY_CANVASES: CanvasPageEntry[] = [];

interface ExplorerSidebarProps {
  onFocusNode: (nodeId: string) => void;
}

/** 对齐 MDSet Studio LeftSidebar 的 Unity Inspector 风格左侧导航栏（支持同目录多画布树 + 节点大纲） */
export function ExplorerSidebar({ onFocusNode }: ExplorerSidebarProps) {
  const open = useWorkspaceUiStore((s) => s.sidebarOpen);
  const focusMode = useWorkspaceUiStore((s) => s.focusMode);
  const sidebarWidth = useWorkspaceUiStore((s) => s.sidebarWidth);
  const setSidebarWidth = useWorkspaceUiStore((s) => s.setSidebarWidth);
  const setModuleIrNodeId = useWorkspaceUiStore((s) => s.setModuleIrNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const canvases = useGraphCanvasStore((s) => s.manifest?.canvases ?? EMPTY_CANVASES);
  const workspaceRoot = useGraphCanvasStore((s) => s.workspaceRoot);
  const activeCanvasId = useGraphCanvasStore((s) => s.activeCanvasId);
  const nodes = useGraphCanvasStore((s) => s.graph?.nodes ?? EMPTY_NODES);
  const selectedNodeIds = useGraphCanvasStore((s) => s.selectedNodeIds);
  const execLogs = useGraphCanvasStore((s) => s.execLogs);
  const selectCanvas = useGraphCanvasStore((s) => s.selectCanvas);
  const createCanvas = useGraphCanvasStore((s) => s.createCanvas);
  const renameCanvas = useGraphCanvasStore((s) => s.renameCanvas);
  const deleteCanvas = useGraphCanvasStore((s) => s.deleteCanvas);
  const addCanvasAsModuleNode = useGraphCanvasStore((s) => s.addCanvasAsModuleNode);
  const deleteNodeById = useGraphCanvasStore((s) => s.deleteNodeById);

  const [activeTab, setActiveTab] = useState<'canvases' | 'outline'>('canvases');
  const [canvasesOpen, setCanvasesOpen] = useState(true);
  const [nodesOpen, setNodesOpen] = useState(true);
  const [modulesOpen, setModulesOpen] = useState(true);
  const [logsOpen, setLogsOpen] = useState(false);
  const [collapsedIds, setCollapsedIds] = useState<Record<string, boolean>>({});
  const [canvasCtx, setCanvasCtx] = useState<{
    x: number;
    y: number;
    entry: CanvasPageEntry;
  } | null>(null);
  const [nodeCtx, setNodeCtx] = useState<{ x: number; y: number; node: CanvasNodeIR } | null>(null);

  useEffect(() => {
    if (!canvasCtx && !nodeCtx) return;
    const close = () => {
      setCanvasCtx(null);
      setNodeCtx(null);
    };
    window.addEventListener('click', close);
    return () => window.removeEventListener('click', close);
  }, [canvasCtx, nodeCtx]);

  if (!open || focusMode) return null;

  const moduleNodes = nodes.filter((n) => n.primitiveKind === 'moduleContainer');

  const handleStartResize = (e: React.PointerEvent<HTMLDivElement>) => {
    const startX = e.clientX;
    const startW = sidebarWidth;
    const el = e.currentTarget;
    el.setPointerCapture(e.pointerId);
    const onMove = (ev: PointerEvent) => setSidebarWidth(startW + (ev.clientX - startX));
    const onUp = () => {
      el.releasePointerCapture(e.pointerId);
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onUp);
    };
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onUp);
  };

  const handleCreateCanvasPrompt = async (parentId?: string) => {
    const title = window.prompt('请输入新画布名称:', '新画布');
    if (!title?.trim()) return;
    try {
      await createCanvas(title.trim(), parentId);
      pushToast(`已创建画布「${title.trim()}」`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '创建画布失败', 'error');
    }
  };

  const handleRenameCanvasPrompt = async (entry: CanvasPageEntry) => {
    const title = window.prompt('重命名画布:', entry.title);
    if (!title?.trim() || title.trim() === entry.title) return;
    await renameCanvas(entry.canvasId, title.trim());
    pushToast('画布已重命名', 'success');
  };

  const handleCopyCanvasPath = async (entry: CanvasPageEntry, mode: 'abs' | 'rel') => {
    const relNormalized = (entry.relativePath || `canvases/${entry.canvasId}.json`).replace(
      /\\/g,
      '/',
    );
    const value =
      mode === 'rel'
        ? relNormalized
        : workspaceRoot
          ? `${workspaceRoot.replace(/[\\/]+$/, '')}\\${relNormalized.replace(/\//g, '\\')}`
          : relNormalized;
    try {
      await navigator.clipboard.writeText(value);
      pushToast(
        mode === 'abs' ? `已复制画布绝对路径：${value}` : `已复制画布相对路径：${value}`,
        'success',
      );
    } catch {
      pushToast(value, 'info');
    }
  };

  const handleDeleteCanvasConfirm = async (entry: CanvasPageEntry) => {
    try {
      await deleteCanvas(entry.canvasId);
      pushToast(`已删除画布「${entry.title}」`, 'info');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '删除失败', 'error');
    }
  };

  const renderCanvasTree = (items: CanvasPageEntry[], depth = 0) =>
    items.map((entry) => {
      const isActive = entry.canvasId === activeCanvasId;
      const children = entry.children ?? [];
      const hasChildren = children.length > 0;
      const collapsed = Boolean(collapsedIds[entry.canvasId]);

      return (
        <div key={entry.canvasId}>
          <div
            onClick={() => void selectCanvas(entry.canvasId)}
            onContextMenu={(e) => {
              e.preventDefault();
              setNodeCtx(null);
              setCanvasCtx({ x: e.clientX, y: e.clientY, entry });
            }}
            style={{ paddingLeft: `${8 + depth * 14}px` }}
            className={`vd-tree-row group flex items-center gap-1.5 pr-1.5 rounded-lg cursor-pointer transition-colors ${
              isActive
                ? 'bg-brand/15 text-brand font-semibold'
                : 'text-ink-secondary hover:bg-surface-elevated hover:text-ink-primary'
            }`}
          >
            <span
              className="w-4 h-4 flex items-center justify-center shrink-0"
              onClick={(e) => {
                if (!hasChildren) return;
                e.stopPropagation();
                setCollapsedIds((prev) => ({ ...prev, [entry.canvasId]: !prev[entry.canvasId] }));
              }}
            >
              {hasChildren ? (
                collapsed ? (
                  <ChevronRight className="w-3.5 h-3.5" />
                ) : (
                  <ChevronDown className="w-3.5 h-3.5" />
                )
              ) : null}
            </span>
            <LayoutGrid className="w-3.5 h-3.5 shrink-0" />
            <span className="truncate flex-1">{entry.title}</span>
            <button
              type="button"
              title="新建子画布"
              onClick={(e) => {
                e.stopPropagation();
                void handleCreateCanvasPrompt(entry.canvasId);
              }}
              className="opacity-0 group-hover:opacity-100 p-0.5 rounded hover:bg-surface-panel text-ink-muted hover:text-ink-primary"
            >
              <Plus className="w-3.5 h-3.5" />
            </button>
          </div>
          {hasChildren && !collapsed && (
            <div className="border-l border-line-subtle ml-3.5">
              {renderCanvasTree(children, depth + 1)}
            </div>
          )}
        </div>
      );
    });

  return (
    <>
      <aside
        id="vd-left-sidebar"
        style={{ width: `${sidebarWidth}px` }}
        className="shrink-0 border-r border-line-subtle bg-surface-panel flex flex-col min-h-0 select-none z-[200]"
      >
        {/* Unity Inspector / MDSet Dual Tabs */}
        <div className="shrink-0 border-b border-line-subtle flex items-center justify-between px-2 pt-1.5">
          <div className="flex items-center gap-1">
            <button
              type="button"
              onClick={() => setActiveTab('canvases')}
              className={`px-2.5 py-1.5 rounded-t-md font-medium border-b-2 transition-colors ${
                activeTab === 'canvases'
                  ? 'border-brand text-brand'
                  : 'border-transparent text-ink-secondary hover:text-ink-primary'
              }`}
            >
              画布树
            </button>
            <button
              type="button"
              onClick={() => setActiveTab('outline')}
              className={`px-2.5 py-1.5 rounded-t-md font-medium border-b-2 transition-colors ${
                activeTab === 'outline'
                  ? 'border-brand text-brand'
                  : 'border-transparent text-ink-secondary hover:text-ink-primary'
              }`}
            >
              节点大纲
            </button>
          </div>

          <div className="vd-icon-scale flex items-center gap-0.5 pb-1">
            <button
              type="button"
              title="新建画布"
              onClick={() => void handleCreateCanvasPrompt()}
              className="p-1 rounded hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary"
            >
              <FilePlus className="w-3.5 h-3.5" />
            </button>
            <button
              type="button"
              title="打开工作目录"
              onClick={() => void invokeHost('file.reveal', { relativePath: '' })}
              className="p-1 rounded hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary"
            >
              <FolderOpen className="w-3.5 h-3.5" />
            </button>
          </div>
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto p-2 space-y-3">
          {activeTab === 'canvases' ? (
            <div className="space-y-1">
              <div
                onClick={() => setCanvasesOpen((v) => !v)}
                className="flex items-center justify-between px-1.5 py-1 rounded-md hover:bg-surface-elevated cursor-pointer text-ink-secondary font-semibold"
              >
                <div className="flex items-center gap-1.5">
                  {canvasesOpen ? (
                    <ChevronDown className="w-3.5 h-3.5" />
                  ) : (
                    <ChevronRight className="w-3.5 h-3.5" />
                  )}
                  <span>工作区画布</span>
                  <span className="px-1.5 rounded-full bg-surface-elevated text-ink-muted">
                    {canvases.length}
                  </span>
                </div>
                <button
                  type="button"
                  title="新建画布"
                  onClick={(e) => {
                    e.stopPropagation();
                    void handleCreateCanvasPrompt();
                  }}
                  className="p-0.5 rounded hover:bg-surface-panel text-ink-muted hover:text-ink-primary"
                >
                  <Plus className="w-3.5 h-3.5" />
                </button>
              </div>
              {canvasesOpen && <div className="space-y-0.5">{renderCanvasTree(canvases)}</div>}
            </div>
          ) : (
            <>
              {/* Current Canvas Nodes */}
              <div className="space-y-1">
                <button
                  type="button"
                  onClick={() => setNodesOpen((v) => !v)}
                  className="w-full flex items-center gap-1.5 px-1.5 py-1 font-semibold text-ink-secondary hover:text-ink-primary"
                >
                  {nodesOpen ? (
                    <ChevronDown className="w-3.5 h-3.5" />
                  ) : (
                    <ChevronRight className="w-3.5 h-3.5" />
                  )}
                  <span>当前画布节点 ({nodes.length})</span>
                </button>
                {nodesOpen && (
                  <div className="space-y-0.5 border-l border-line-subtle ml-2 pl-2">
                    {nodes.map((node) => {
                      const active = selectedNodeIds.includes(node.nodeId);
                      return (
                        <button
                          key={node.nodeId}
                          type="button"
                          onClick={() => onFocusNode(node.nodeId)}
                          onContextMenu={(e) => {
                            e.preventDefault();
                            setCanvasCtx(null);
                            setNodeCtx({ x: e.clientX, y: e.clientY, node });
                          }}
                          className={`vd-tree-row w-full rounded-lg px-2 flex items-center gap-2 text-left transition-colors ${
                            active
                              ? 'bg-brand/15 text-brand font-semibold'
                              : 'text-ink-secondary hover:bg-surface-elevated hover:text-ink-primary'
                          }`}
                        >
                          {node.primitiveKind === 'moduleContainer' ? (
                            <Blocks className="w-3.5 h-3.5 text-cyan-400 shrink-0" />
                          ) : node.primitiveKind === 'executionContainer' ? (
                            <Play className="w-3.5 h-3.5 text-brand shrink-0" />
                          ) : node.primitiveKind === 'behaviorContainer' ? (
                            <Bot className="w-3.5 h-3.5 text-pink-400 shrink-0" />
                          ) : node.primitiveKind === 'fileContainer' ? (
                            <FileCode2 className="w-3.5 h-3.5 text-emerald-400 shrink-0" />
                          ) : (
                            <Type className="w-3.5 h-3.5 text-sky-400 shrink-0" />
                          )}
                          <span className="truncate flex-1">{node.title}</span>
                        </button>
                      );
                    })}
                  </div>
                )}
              </div>

              {/* Module .ir Files */}
              <div className="space-y-1">
                <button
                  type="button"
                  onClick={() => setModulesOpen((v) => !v)}
                  className="w-full flex items-center gap-1.5 px-1.5 py-1 font-semibold text-ink-secondary hover:text-ink-primary"
                >
                  {modulesOpen ? (
                    <ChevronDown className="w-3.5 h-3.5" />
                  ) : (
                    <ChevronRight className="w-3.5 h-3.5" />
                  )}
                  <span>模块存档 ({moduleNodes.length})</span>
                </button>
                {modulesOpen && (
                  <div className="space-y-0.5 border-l border-line-subtle ml-2 pl-2">
                    {moduleNodes.length === 0 ? (
                      <div className="px-2 py-1 text-ink-muted">暂无模块节点</div>
                    ) : (
                      moduleNodes.map((m) => (
                        <button
                          key={m.nodeId}
                          type="button"
                          onClick={() => setModuleIrNodeId(m.nodeId)}
                          className="vd-tree-row w-full rounded-lg px-2 flex items-center gap-2 text-left text-ink-secondary hover:bg-surface-elevated hover:text-ink-primary"
                        >
                          <Blocks className="w-3.5 h-3.5 text-cyan-400 shrink-0" />
                          <span className="truncate flex-1">{m.title}.ir</span>
                        </button>
                      ))
                    )}
                  </div>
                )}
              </div>

              {/* Execution Logs */}
              <div className="space-y-1">
                <button
                  type="button"
                  onClick={() => setLogsOpen((v) => !v)}
                  className="w-full flex items-center gap-1.5 px-1.5 py-1 font-semibold text-ink-secondary hover:text-ink-primary"
                >
                  {logsOpen ? (
                    <ChevronDown className="w-3.5 h-3.5" />
                  ) : (
                    <ChevronRight className="w-3.5 h-3.5" />
                  )}
                  <Terminal className="w-3.5 h-3.5" />
                  <span>运行日志 ({execLogs.length})</span>
                </button>
                {logsOpen && (
                  <div className="rounded-lg bg-surface-base border border-line-subtle p-2 max-h-40 overflow-y-auto font-mono text-ink-secondary space-y-1">
                    {execLogs.length === 0 ? (
                      <div className="text-ink-muted">暂无输出</div>
                    ) : (
                      execLogs.slice(-30).map((log) => (
                        <div key={log.id} className="break-all">
                          {log.line}
                        </div>
                      ))
                    )}
                  </div>
                )}
              </div>
            </>
          )}
        </div>
      </aside>

      {/* Drag Resizer */}
      <div
        onPointerDown={handleStartResize}
        className="w-1 shrink-0 cursor-col-resize hover:bg-brand/40 transition-colors"
      />

      {/* Canvas Context Menu */}
      {canvasCtx && (
        <div
          style={{ left: canvasCtx.x, top: canvasCtx.y }}
          onPointerDown={(e) => e.stopPropagation()}
          onWheel={(e) => e.stopPropagation()}
          className="vd-glass-strong vd-ui-scaled fixed z-[950] w-52 rounded-xl p-1.5 text-ink-primary space-y-0.5"
        >
          <button
            type="button"
            onClick={async () => {
              const target = canvasCtx.entry;
              setCanvasCtx(null);
              try {
                await addCanvasAsModuleNode(target.canvasId, 220, 160);
                pushToast(`已将画布「${target.title}」作为模块节点放入当前画布`, 'success');
              } catch (err) {
                pushToast(err instanceof Error ? err.message : '放置失败', 'error');
              }
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 text-brand hover:bg-brand/10 font-medium"
          >
            <Blocks className="w-3.5 h-3.5 shrink-0" />
            作为模块节点放入画布
          </button>
          <button
            type="button"
            onClick={() => {
              void handleCreateCanvasPrompt(canvasCtx.entry.canvasId);
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            <Plus className="w-3.5 h-3.5" />
            新建子画布
          </button>
          <button
            type="button"
            onClick={() => {
              void handleRenameCanvasPrompt(canvasCtx.entry);
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            <Pencil className="w-3.5 h-3.5" />
            重命名
          </button>
          <div className="my-1 h-px bg-line-subtle" />
          <button
            type="button"
            onClick={() => {
              void handleCopyCanvasPath(canvasCtx.entry, 'abs');
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            <Copy className="w-3.5 h-3.5 shrink-0" />
            复制绝对路径
          </button>
          <button
            type="button"
            onClick={() => {
              void handleCopyCanvasPath(canvasCtx.entry, 'rel');
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            <Copy className="w-3.5 h-3.5 shrink-0 opacity-75" />
            复制相对路径
          </button>
          <button
            type="button"
            onClick={() => {
              const rel =
                canvasCtx.entry.relativePath || `canvases/${canvasCtx.entry.canvasId}.json`;
              void invokeHost('file.reveal', { relativePath: rel });
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            <FolderOpen className="w-3.5 h-3.5 shrink-0" />
            在资源管理器中打开
          </button>
          <div className="my-1 h-px bg-line-subtle" />
          <button
            type="button"
            onClick={() => {
              void handleDeleteCanvasConfirm(canvasCtx.entry);
              setCanvasCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 text-rose-400 hover:bg-rose-500/10"
          >
            <Trash2 className="w-3.5 h-3.5" />
            删除画布
          </button>
        </div>
      )}

      {/* Node Context Menu */}
      {nodeCtx && (
        <div
          style={{ left: nodeCtx.x, top: nodeCtx.y }}
          onWheel={(e) => e.stopPropagation()}
          className="vd-glass-strong vd-ui-scaled fixed z-[950] w-44 rounded-xl p-1.5 text-ink-primary space-y-0.5"
        >
          <button
            type="button"
            onClick={() => {
              onFocusNode(nodeCtx.node.nodeId);
              setNodeCtx(null);
            }}
            className="w-full text-left rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
          >
            定位到画布中心
          </button>
          <button
            type="button"
            onClick={() => {
              deleteNodeById(nodeCtx.node.nodeId);
              setNodeCtx(null);
            }}
            className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 text-rose-400 hover:bg-rose-500/10"
          >
            <Trash2 className="w-3.5 h-3.5" />
            删除节点
          </button>
        </div>
      )}
    </>
  );
}
