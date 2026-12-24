import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Check, Type, X } from 'lucide-react';
import { useEffect, useState } from 'react';

/**
 * 双击文字节点 / 文件文本节点唤起的详细编辑窗口（遵守 WPF-WebView2 模态快捷键隔离规范）
 */
export function TextDetailEditorModal() {
  const nodeId = useWorkspaceUiStore((s) => s.detailTextNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setDetailTextNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const updateNode = useGraphCanvasStore((s) => s.updateNode);

  const [draft, setDraft] = useState('');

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
      <div className="vd-glass-strong w-full max-w-2xl rounded-2xl flex flex-col overflow-hidden">
        <div className="h-12 border-b border-line-subtle px-5 flex items-center justify-between">
          <span className="text-sm font-bold text-ink-primary flex items-center gap-2">
            <Type className="w-4 h-4 text-sky-400" />
            详细文本编辑 — {node.title}
          </span>
          <button
            type="button"
            onClick={() => setNodeId(null)}
            className="p-1 rounded-lg text-ink-muted hover:text-ink-primary"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5">
          <textarea
            rows={14}
            autoFocus
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            className="vd-editor-font w-full rounded-xl bg-surface-elevated border border-line-subtle p-3.5 text-ink-primary leading-relaxed outline-none focus:border-brand font-sans"
          />
        </div>

        <div className="h-14 border-t border-line-subtle px-5 flex items-center justify-between">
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
