import type { CanvasNodeIR, CanvasPageEntry, ChecklistItemIR } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Check,
  Copy,
  ExternalLink,
  FolderOpen,
  Plus,
  ShieldAlert,
  ShieldCheck,
  Trash2,
  X,
} from 'lucide-react';
import { useState } from 'react';

function flattenCanvases(entries: CanvasPageEntry[]): CanvasPageEntry[] {
  const out: CanvasPageEntry[] = [];
  const walk = (list: CanvasPageEntry[]) => {
    for (const c of list) {
      out.push(c);
      if (c.children?.length) walk(c.children);
    }
  };
  walk(entries);
  return out;
}

const CHECKLIST_STATUS_CYCLE = [
  'todo',
  'verified_live',
  'simulated_only',
  'unverified',
  'failed',
] as const;

const CHECKLIST_STATUS_META: Record<string, { label: string; cls: string }> = {
  todo: { label: '待办', cls: 'bg-slate-600 text-white' },
  verified_live: { label: '已实测', cls: 'bg-emerald-700 text-white' },
  simulated_only: { label: '仅模拟', cls: 'bg-sky-700 text-white' },
  unverified: { label: '未验', cls: 'bg-amber-700 text-white' },
  failed: { label: '失败', cls: 'bg-rose-700 text-white' },
};

/** 1. core.human_gate — 人机审批 / 挂起门禁节点 */
export function HumanGateNodeBody({ node }: { node: CanvasNodeIR }) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const gate = node.humanGate ?? {
    gateMode: 'pause_for_human',
    approvalStatus: 'pending',
    humanFeedback: '',
    writeBlackboardKey: 'human_gate_passed',
    promptSummary: '',
  };

  const resolveGate = async (nextStatus: string, nextMode = gate.gateMode) => {
    try {
      const res = await invokeHost<{
        node?: CanvasNodeIR;
        blackboard?: Record<string, string>;
      }>('node.gateResolve', {
        nodeId: node.nodeId,
        gateMode: nextMode,
        approvalStatus: nextStatus,
        humanFeedback: gate.humanFeedback,
        writeBlackboardKey: gate.writeBlackboardKey,
      });
      if (res?.node) {
        upsertNode(res.node);
      } else {
        updateNode(node.nodeId, {
          humanGate: { ...gate, gateMode: nextMode, approvalStatus: nextStatus },
        });
      }
      const g = useGraphCanvasStore.getState().graph;
      if (g && res?.blackboard) {
        useGraphCanvasStore.setState({ graph: { ...g, blackboard: res.blackboard } });
      }
      pushToast(
        nextStatus === 'approved'
          ? `门禁「${node.title}」已放行并写入黑板`
          : nextStatus === 'rejected'
            ? `门禁「${node.title}」已打回`
            : `门禁「${node.title}」模式已更新`,
        nextStatus === 'rejected' ? 'info' : 'success',
      );
    } catch {
      updateNode(node.nodeId, {
        humanGate: { ...gate, gateMode: nextMode, approvalStatus: nextStatus },
      });
    }
  };

  const statusBadge =
    gate.gateMode === 'auto_pass'
      ? { label: '自动放行', cls: 'bg-sky-700 text-white' }
      : gate.approvalStatus === 'approved'
        ? { label: '已通过', cls: 'bg-emerald-700 text-white' }
        : gate.approvalStatus === 'rejected'
          ? { label: '已打回', cls: 'bg-rose-700 text-white' }
          : { label: '待人工审批', cls: 'bg-amber-700 text-white' };

  return (
    <div className="flex-1 min-h-0 flex flex-col justify-between p-3 gap-2 text-xs">
      <div className="flex items-center justify-between gap-2">
        <select
          value={gate.gateMode}
          onPointerDown={(e) => e.stopPropagation()}
          onChange={(e) => void resolveGate(gate.approvalStatus, e.target.value)}
          className="h-6 rounded-md bg-surface-elevated border border-line-subtle px-1.5 text-[11px] text-ink-primary outline-none focus:border-brand"
        >
          <option value="pause_for_human">人工审批挂起</option>
          <option value="auto_pass">无人值守自动放行</option>
          <option value="checklist_only">仅记录不挂起</option>
        </select>
        <span
          className={`px-2 py-0.5 rounded-full text-[10px] font-semibold shrink-0 ${statusBadge.cls}`}
        >
          {statusBadge.label}
        </span>
      </div>

      <textarea
        value={gate.humanFeedback}
        rows={2}
        placeholder={gate.promptSummary || '输入审阅批注或打回理由...'}
        onPointerDown={(e) => e.stopPropagation()}
        onWheel={(e) => e.stopPropagation()}
        onChange={(e) =>
          updateNode(node.nodeId, {
            humanGate: { ...gate, humanFeedback: e.target.value },
          })
        }
        className="w-full flex-1 min-h-[44px] resize-none rounded-lg bg-surface-elevated border border-line-subtle px-2 py-1.5 text-[11.5px] text-ink-primary placeholder:text-ink-muted outline-none focus:border-brand select-text"
      />

      <div className="flex items-center justify-between gap-1.5">
        <span
          className="text-[10px] font-mono text-ink-muted truncate"
          title={`黑板回写键: ${gate.writeBlackboardKey}`}
        >
          BB: {gate.writeBlackboardKey || 'human_gate_passed'}
        </span>
        <div className="flex items-center gap-1.5 shrink-0">
          <button
            type="button"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={() => void resolveGate('rejected')}
            className="h-6 px-2.5 rounded-md bg-rose-700 hover:bg-rose-600 text-white text-[11px] font-semibold inline-flex items-center gap-1"
          >
            <ShieldAlert className="w-3 h-3" />
            打回
          </button>
          <button
            type="button"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={() => void resolveGate('approved')}
            className="h-6 px-2.5 rounded-md bg-emerald-700 hover:bg-emerald-600 text-white text-[11px] font-semibold inline-flex items-center gap-1"
          >
            <ShieldCheck className="w-3 h-3" />
            通过
          </button>
        </div>
      </div>
    </div>
  );
}

/** 2. core.file.folder — 本地目录 / 工程根绑定节点 */
export function FolderNodeBody({ node }: { node: CanvasNodeIR }) {
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const pickFolder = async () => {
    try {
      const updated = await invokeHost<CanvasNodeIR | null>('file.pickAndBindFolder', {
        nodeId: node.nodeId,
        initialPath: node.filePath || undefined,
      });
      if (updated?.nodeId) {
        upsertNode(updated);
        pushToast(`已绑定目录「${updated.filePath}」`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '绑定目录失败', 'error');
    }
  };

  if (!node.filePath) {
    return (
      <div className="flex-1 w-full flex flex-col items-center justify-center gap-2.5 p-4 text-ink-muted select-none">
        <FolderOpen className="w-6 h-6 text-amber-400 opacity-80" />
        <span className="text-[11px]">绑定本地工程根目录或素材文件夹</span>
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => void pickFolder()}
          style={{ backgroundColor: 'var(--vd-cta-bg)', color: 'var(--vd-cta-fg)' }}
          className="h-7 px-3.5 rounded-full text-[11.5px] font-semibold hover:opacity-90 transition-opacity"
        >
          选择本地目录
        </button>
      </div>
    );
  }

  return (
    <div className="flex-1 min-h-0 flex flex-col justify-between p-3 gap-2 text-xs">
      <div className="space-y-1 min-w-0">
        <div className="flex items-center justify-between gap-1.5">
          <span className="inline-flex items-center gap-1 text-[11px] font-semibold text-amber-400">
            <FolderOpen className="w-3.5 h-3.5 shrink-0" />
            工程/资源目录
          </span>
          {typeof node.folderFileCount === 'number' && (
            <span className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-[10px] font-mono text-ink-secondary">
              {node.folderFileCount} 项
            </span>
          )}
        </div>
        <div
          title={node.filePath}
          className="rounded-md bg-surface-elevated border border-line-subtle px-2 py-1 font-mono text-[10.5px] text-ink-primary truncate select-text"
        >
          {node.filePath}
        </div>
      </div>

      {node.folderEntriesPreview && node.folderEntriesPreview.length > 0 && (
        <div className="flex flex-wrap gap-1 overflow-hidden max-h-14">
          {node.folderEntriesPreview.slice(0, 6).map((entry) => (
            <span
              key={entry}
              className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-[9.5px] font-mono text-ink-secondary truncate max-w-[110px]"
            >
              {entry}
            </span>
          ))}
        </div>
      )}

      <div className="flex items-center justify-end gap-1.5">
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => void pickFolder()}
          className="h-6 px-2 rounded-md bg-surface-elevated hover:border-brand border border-line-subtle text-[10.5px] text-ink-primary"
        >
          更换目录
        </button>
      </div>
    </div>
  );
}

/** 3. core.checklist — 可勾选核查清单 / 交付验收单节点 */
export function ChecklistNodeBody({ node }: { node: CanvasNodeIR }) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);
  const [newText, setNewText] = useState('');

  const items: ChecklistItemIR[] = node.checklist ?? [];
  const liveCount = items.filter((i) => i.status === 'verified_live').length;
  const failCount = items.filter((i) => i.status === 'failed').length;

  const patchItems = (next: ChecklistItemIR[]) => {
    updateNode(node.nodeId, { checklist: next }, true);
  };

  const cycleStatus = (id: string) => {
    patchItems(
      items.map((item) => {
        if (item.id !== id) return item;
        const idx = CHECKLIST_STATUS_CYCLE.indexOf(
          item.status as (typeof CHECKLIST_STATUS_CYCLE)[number],
        );
        const nextStatus = CHECKLIST_STATUS_CYCLE[(idx + 1) % CHECKLIST_STATUS_CYCLE.length];
        return { ...item, status: nextStatus };
      }),
    );
  };

  const addItem = () => {
    const trimmed = newText.trim();
    if (!trimmed) return;
    patchItems([
      ...items,
      {
        id: `chk_${Date.now().toString(36).slice(-4)}`,
        text: trimmed,
        status: 'todo',
        note: '',
      },
    ]);
    setNewText('');
  };

  const exportMarkdown = async () => {
    try {
      const res = await invokeHost<{ markdown: string }>('node.checklistExportMarkdown', {
        nodeId: node.nodeId,
      });
      if (res?.markdown && navigator.clipboard) {
        await navigator.clipboard.writeText(res.markdown);
        pushToast('已复制 Markdown 验收清单到剪贴板', 'success');
      }
    } catch {
      pushToast('导出 Markdown 失败', 'error');
    }
  };

  return (
    <div className="flex-1 min-h-0 flex flex-col p-2.5 gap-2 text-xs">
      <div className="flex items-center justify-between gap-2 shrink-0">
        <span className="text-[10.5px] font-mono text-ink-secondary">
          实测 {liveCount}/{items.length}
          {failCount > 0 ? ` · 失败 ${failCount}` : ''}
        </span>
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => void exportMarkdown()}
          className="h-5 px-1.5 rounded bg-surface-elevated hover:bg-brand hover:text-white border border-line-subtle text-[10px] text-ink-secondary inline-flex items-center gap-1 transition-colors"
        >
          <Copy className="w-2.5 h-2.5" />
          导出 MD
        </button>
      </div>

      <div
        onWheel={(e) => {
          if (e.currentTarget.scrollHeight > e.currentTarget.clientHeight) e.stopPropagation();
        }}
        className="flex-1 min-h-0 overflow-y-auto space-y-1.5 pr-0.5"
      >
        {items.map((item) => {
          const meta = CHECKLIST_STATUS_META[item.status] ?? CHECKLIST_STATUS_META.todo;
          return (
            <div
              key={item.id}
              className="rounded-lg bg-surface-elevated border border-line-subtle px-2 py-1.5 space-y-1"
            >
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  title="点击切换状态（待办→已实测→仅模拟→未验→失败）"
                  onPointerDown={(e) => e.stopPropagation()}
                  onClick={() => cycleStatus(item.id)}
                  className={`px-1.5 py-0.5 rounded text-[9.5px] font-semibold shrink-0 ${meta.cls}`}
                >
                  {meta.label}
                </button>
                <span className="flex-1 text-[11px] text-ink-primary truncate" title={item.text}>
                  {item.text}
                </span>
                <button
                  type="button"
                  title="删除条目"
                  onPointerDown={(e) => e.stopPropagation()}
                  onClick={() => patchItems(items.filter((x) => x.id !== item.id))}
                  className="text-ink-muted hover:text-rose-400 shrink-0"
                >
                  <Trash2 className="w-3 h-3" />
                </button>
              </div>
              <input
                value={item.note}
                placeholder="批注 / 实测证据..."
                onPointerDown={(e) => e.stopPropagation()}
                onChange={(e) =>
                  updateNode(node.nodeId, {
                    checklist: items.map((x) =>
                      x.id === item.id ? { ...x, note: e.target.value } : x,
                    ),
                  })
                }
                className="w-full bg-surface-panel/70 border border-line-subtle rounded px-1.5 py-0.5 text-[10px] text-ink-secondary outline-none focus:border-brand select-text"
              />
            </div>
          );
        })}
      </div>

      <div className="flex items-center gap-1 shrink-0">
        <input
          value={newText}
          placeholder="新增核查项..."
          onPointerDown={(e) => e.stopPropagation()}
          onChange={(e) => setNewText(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') addItem();
          }}
          className="flex-1 min-w-0 h-6 rounded-md bg-surface-elevated border border-line-subtle px-2 text-[11px] text-ink-primary outline-none focus:border-brand select-text"
        />
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={addItem}
          className="h-6 px-2 rounded-md bg-brand text-white text-[10.5px] font-semibold inline-flex items-center gap-0.5 shrink-0"
        >
          <Plus className="w-3 h-3" />
          添加
        </button>
      </div>
    </div>
  );
}

/** 4. core.canvas_portal — 子画布传送门节点 */
export function CanvasPortalNodeBody({ node }: { node: CanvasNodeIR }) {
  const manifest = useGraphCanvasStore((s) => s.manifest);
  const activeCanvasId = useGraphCanvasStore((s) => s.activeCanvasId);
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const selectCanvas = useGraphCanvasStore((s) => s.selectCanvas);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const allCanvases = flattenCanvases(manifest?.canvases ?? []);
  const targetCanvas = allCanvases.find((c) => c.canvasId === node.targetCanvasId);

  const enterPortal = async () => {
    if (!targetCanvas) {
      pushToast('请先在下拉框中绑定一个目标子画布', 'info');
      return;
    }
    if (targetCanvas.canvasId === activeCanvasId) {
      pushToast('当前已位于目标画布中', 'info');
      return;
    }
    await selectCanvas(targetCanvas.canvasId);
    pushToast(`已钻入子画布「${targetCanvas.title}」`, 'success');
  };

  return (
    <div
      onDoubleClick={(e) => {
        e.stopPropagation();
        void enterPortal();
      }}
      className="flex-1 min-h-0 flex flex-col justify-between p-3 gap-2 text-xs cursor-pointer"
    >
      <div className="space-y-1">
        <div className="flex items-center justify-between gap-1.5">
          <span className="text-[10.5px] font-semibold text-violet-400 inline-flex items-center gap-1">
            <ExternalLink className="w-3 h-3" />
            子画布传送门
          </span>
          {targetCanvas && (
            <span className="text-[9.5px] font-mono text-ink-muted truncate max-w-[120px]">
              {targetCanvas.relativePath}
            </span>
          )}
        </div>
        <select
          value={node.targetCanvasId ?? ''}
          onPointerDown={(e) => e.stopPropagation()}
          onChange={(e) => updateNode(node.nodeId, { targetCanvasId: e.target.value }, true)}
          className="w-full h-7 rounded-md bg-surface-elevated border border-line-subtle px-2 text-[11px] text-ink-primary outline-none focus:border-brand"
        >
          <option value="">— 选择目标子画布 —</option>
          {allCanvases.map((c) => (
            <option key={c.canvasId} value={c.canvasId}>
              {c.title}
              {c.canvasId === activeCanvasId ? ' (当前)' : ''}
            </option>
          ))}
        </select>
      </div>

      <button
        type="button"
        disabled={!targetCanvas}
        onPointerDown={(e) => e.stopPropagation()}
        onClick={() => void enterPortal()}
        className="w-full h-7 rounded-lg bg-violet-600 hover:bg-violet-500 disabled:opacity-45 text-white text-[11px] font-semibold inline-flex items-center justify-center gap-1.5 transition-colors"
      >
        <Check className="w-3 h-3 hidden" />
        <X className="w-3 h-3 hidden" />
        <ExternalLink className="w-3 h-3" />
        <span>{targetCanvas ? `双击或点击进入「${targetCanvas.title}」` : '请先绑定子画布'}</span>
      </button>
    </div>
  );
}
