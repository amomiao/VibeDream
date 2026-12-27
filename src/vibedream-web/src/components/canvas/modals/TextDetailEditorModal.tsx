import { MarkdownRenderer } from '@/components/common/MarkdownRenderer';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Check, Columns2, Eye, FileCode2, Type, X } from 'lucide-react';
import { useEffect, useState } from 'react';

type EditorPaneMode = 'split' | 'source' | 'preview';

/**
 * 双击文字节点 / 文件文本节点唤起的详细编辑窗口：
 * 支持左侧 Markdown/代码源码、右侧 GFM 表格/Callout/Mermaid 实时分栏预览。
 */
export function TextDetailEditorModal() {
  const nodeId = useWorkspaceUiStore((s) => s.detailTextNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setDetailTextNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const updateNode = useGraphCanvasStore((s) => s.updateNode);

  const [draft, setDraft] = useState('');
  const [paneMode, setPaneMode] = useState<EditorPaneMode>('split');

  useEffect(() => {
    if (node) setDraft(node.textContent ?? '');
  }, [node]);

  // Modal hotkey capture isolation: prevent Ctrl+Z/Esc leaking to behind canvas
  useEffect(() => {
    if (!nodeId) return;
    if (document.activeElement instanceof HTMLElement) {
      document.activeElement.blur();
    }
    const onCaptureKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.stopPropagation();
        setNodeId(null);
      } else if (
        (e.ctrlKey || e.metaKey) &&
        (e.key.toLowerCase() === 'z' || e.key.toLowerCase() === 'y')
      ) {
        const tag = (e.target as HTMLElement | null)?.tagName;
        if (tag !== 'INPUT' && tag !== 'TEXTAREA') {
          e.stopPropagation();
        }
      }
    };
    window.addEventListener('keydown', onCaptureKey, true);
    return () => window.removeEventListener('keydown', onCaptureKey, true);
  }, [nodeId, setNodeId]);

  if (!nodeId || !node) return null;

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1060] bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="vd-glass-strong w-full max-w-5xl max-h-[88vh] rounded-2xl flex flex-col overflow-hidden">
        <div className="h-12 shrink-0 border-b border-line-subtle px-5 flex items-center justify-between gap-3">
          <span className="text-sm font-bold text-ink-primary flex items-center gap-2 truncate">
            <Type className="w-4 h-4 text-sky-400 shrink-0" />
            <span className="truncate">Markdown 详细编辑 — {node.title}</span>
          </span>

          <div className="flex items-center gap-2 shrink-0">
            <div className="flex rounded-lg bg-surface-elevated p-0.5 border border-line-subtle text-[11px]">
              <button
                type="button"
                onClick={() => setPaneMode('source')}
                className={`px-2 py-1 rounded-md inline-flex items-center gap-1 ${
                  paneMode === 'source' ? 'bg-brand text-white font-semibold' : 'text-ink-secondary'
                }`}
              >
                <FileCode2 className="w-3 h-3" />
                源码
              </button>
              <button
                type="button"
                onClick={() => setPaneMode('split')}
                className={`px-2 py-1 rounded-md inline-flex items-center gap-1 ${
                  paneMode === 'split' ? 'bg-brand text-white font-semibold' : 'text-ink-secondary'
                }`}
              >
                <Columns2 className="w-3 h-3" />
                分栏预览
              </button>
              <button
                type="button"
                onClick={() => setPaneMode('preview')}
                className={`px-2 py-1 rounded-md inline-flex items-center gap-1 ${
                  paneMode === 'preview'
                    ? 'bg-brand text-white font-semibold'
                    : 'text-ink-secondary'
                }`}
              >
                <Eye className="w-3 h-3" />
                仅预览
              </button>
            </div>
            <button
              type="button"
              onClick={() => setNodeId(null)}
              className="p-1 rounded-lg text-ink-muted hover:text-ink-primary"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        <div
          className={`flex-1 min-h-0 p-4 grid gap-3 overflow-hidden ${
            paneMode === 'split' ? 'grid-cols-2' : 'grid-cols-1'
          }`}
        >
          {paneMode !== 'preview' && (
            <textarea
              rows={16}
              autoFocus
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
              placeholder="支持 GFM 标题、表格、代码块、> [!NOTE] Callout 与 ```mermaid 图表..."
              className="vd-editor-font w-full h-full min-h-[380px] resize-none rounded-xl bg-surface-elevated border border-line-subtle p-3.5 text-ink-primary leading-relaxed outline-none focus:border-brand font-mono text-[12.5px]"
            />
          )}
          {paneMode !== 'source' && (
            <div className="h-full min-h-[380px] overflow-y-auto rounded-xl bg-surface-panel border border-line-subtle p-4 text-[13px]">
              {draft.trim() ? (
                <MarkdownRenderer content={draft} />
              ) : (
                <div className="text-xs text-ink-muted">输入 Markdown 内容后将在此实时预览</div>
              )}
            </div>
          )}
        </div>

        <div className="h-14 shrink-0 border-t border-line-subtle px-5 flex items-center justify-between">
          <span className="text-xs text-ink-muted">字数: {draft.length}</span>
          <div className="flex gap-2">
            <button
              type="button"
              onClick={() => setNodeId(null)}
              className="rounded-xl px-4 py-1.5 text-xs text-ink-secondary hover:bg-surface-elevated"
            >
              取消
            </button>
            <button
              type="button"
              onClick={() => {
                updateNode(node.nodeId, { textContent: draft }, true);
                pushToast('文本内容已保存', 'success');
                setNodeId(null);
              }}
              className="inline-flex items-center gap-1.5 rounded-xl bg-brand hover:bg-brand-hover px-4 py-1.5 text-xs font-semibold text-white"
            >
              <Check className="w-3.5 h-3.5" />
              保存并关闭
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
