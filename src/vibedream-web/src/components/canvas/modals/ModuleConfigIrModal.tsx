import type { CanvasNodeIR, NodeSlotIR } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Blocks, Check, Code2, Plus, Trash2, X } from 'lucide-react';
import { useEffect, useState } from 'react';

const DATA_TYPES: Array<{ value: string; label: string }> = [
  { value: 'String', label: '文本' },
  { value: 'Number', label: '数字' },
  { value: 'Boolean', label: '开关' },
  { value: 'Object', label: '对象' },
  { value: 'Array', label: '列表' },
  { value: 'Null', label: '空值' },
];

/**
 * 模块节点人性化配置弹窗：
 * - 默认「可视化成员编辑」：直接增删改字段名、类型、默认值与端口方向，自动生成合法 ConfigIR 存档文件
 * - 可选切换「高级源码」查看或直接编辑 .ir
 * - 点击外部不关闭，仅通过 × / 取消 / 保存并关闭 关闭
 */
export function ModuleConfigIrModal() {
  const nodeId = useWorkspaceUiStore((s) => s.moduleIrNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setModuleIrNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const updateNode = useGraphCanvasStore((s) => s.updateNode);

  const [mode, setMode] = useState<'visual' | 'source'>('visual');
  const [titleDraft, setTitleDraft] = useState('');
  const [summaryDraft, setSummaryDraft] = useState('');
  const [slots, setSlots] = useState<NodeSlotIR[]>([]);
  const [irText, setIrText] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    if (!nodeId || !node) return;
    setMode('visual');
    setError('');
    setTitleDraft(node.title);
    const cleaned =
      node.summary &&
      !node.summary.includes('文本大头') &&
      !node.summary.includes('ConfigIR 结构条目')
        ? node.summary
        : '';
    setSummaryDraft(cleaned);
    setSlots(structuredClone(node.slots));
    void invokeHost<{ irText: string }>('moduleIr.read', { nodeId })
      .then((res) => setIrText(res.irText || ''))
      .catch(() => {});
  }, [nodeId, node]);

  if (!nodeId || !node) return null;

  const addMember = () => {
    setSlots((prev) => [
      ...prev,
      {
        slotId: `member_${Date.now().toString(36)}_${prev.length + 1}`,
        name: `字段${prev.length + 1}`,
        dataType: 'String',
        valuePreview: '',
        allowInput: true,
        allowOutput: true,
        acceptTypes: ['any'],
        preferredEdgeSemantic: 'normal',
      },
    ]);
  };

  const handleSave = async () => {
    try {
      setError('');
      if (mode === 'visual') {
        const res = await invokeHost<{ node?: CanvasNodeIR; irText?: string }>(
          'moduleIr.saveSlots',
          {
            nodeId,
            title: titleDraft.trim() || node.title,
            summary: summaryDraft.trim(),
            slots,
          },
        );
        updateNode(
          nodeId,
          {
            title: titleDraft.trim() || node.title,
            summary: summaryDraft.trim(),
            slots: res?.node?.slots ?? slots,
            configIrFilePath: res?.node?.configIrFilePath ?? node.configIrFilePath,
          },
          true,
        );
      } else {
        const res = await invokeHost<{ node?: CanvasNodeIR; irText?: string }>('moduleIr.save', {
          nodeId,
          irText,
        });
        if (res?.node) {
          updateNode(
            nodeId,
            { slots: res.node.slots, configIrFilePath: res.node.configIrFilePath },
            true,
          );
        }
      }
      pushToast('模块成员配置已保存', 'success');
      setNodeId(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : '保存失败');
    }
  };

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1060] bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="vd-glass-strong vd-ui-scaled w-full max-w-3xl max-h-[86vh] rounded-2xl flex flex-col overflow-hidden text-xs">
        <div className="h-12 shrink-0 border-b border-line-subtle px-5 flex items-center justify-between gap-3">
          <span className="text-sm font-bold text-ink-primary flex items-center gap-2">
            <Blocks className="w-4 h-4 text-cyan-400" />
            模块节点配置 — {node.title}
          </span>
          <div className="flex items-center gap-2">
            <div className="flex rounded-lg bg-surface-elevated p-0.5 border border-line-subtle">
              <button
                type="button"
                onClick={() => setMode('visual')}
                className={`px-2.5 py-1 rounded-md font-medium ${
                  mode === 'visual' ? 'bg-brand text-white' : 'text-ink-secondary'
                }`}
              >
                可视化编辑
              </button>
              <button
                type="button"
                onClick={() => setMode('source')}
                className={`px-2.5 py-1 rounded-md font-medium inline-flex items-center gap-1 ${
                  mode === 'source' ? 'bg-brand text-white' : 'text-ink-secondary'
                }`}
              >
                <Code2 className="w-3 h-3" />
                高级源码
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

        <div className="flex-1 min-h-0 overflow-y-auto p-5 space-y-4">
          {mode === 'visual' ? (
            <>
              <div className="space-y-2.5">
                <div className="flex items-center gap-3">
                  <span className="text-ink-secondary shrink-0 w-16">模块名称</span>
                  <input
                    value={titleDraft}
                    onChange={(e) => setTitleDraft(e.target.value)}
                    className="flex-1 rounded-lg bg-surface-elevated border border-line-subtle px-3 py-1.5 text-ink-primary outline-none focus:border-brand"
                  />
                </div>
                <div className="flex items-center gap-3">
                  <span className="text-ink-secondary shrink-0 w-16">模块简介</span>
                  <input
                    value={summaryDraft}
                    placeholder="可选：填写此模块的用途简介（显示在模块大头下方）"
                    onChange={(e) => setSummaryDraft(e.target.value)}
                    className="flex-1 rounded-lg bg-surface-elevated border border-line-subtle px-3 py-1.5 text-ink-primary outline-none focus:border-brand"
                  />
                </div>
              </div>

              <div className="flex items-center justify-between pt-1">
                <span className="font-semibold text-ink-secondary">成员列表 ({slots.length})</span>
                <button
                  type="button"
                  onClick={addMember}
                  className="inline-flex items-center gap-1 rounded-lg bg-brand/15 hover:bg-brand/25 text-brand px-2.5 py-1 font-medium"
                >
                  <Plus className="w-3.5 h-3.5" />
                  添加成员
                </button>
              </div>

              <div className="space-y-2">
                {slots.length === 0 ? (
                  <div className="py-8 text-center text-ink-muted rounded-xl border border-dashed border-line-subtle">
                    暂无成员，点击右上角「添加成员」即可创建结构字段
                  </div>
                ) : (
                  slots.map((slot, idx) => {
                    const portMode =
                      slot.allowInput && slot.allowOutput
                        ? 'inout'
                        : slot.allowInput
                          ? 'in'
                          : 'out';
                    return (
                      <div
                        key={slot.slotId}
                        className="grid grid-cols-12 gap-2 items-center rounded-xl bg-surface-elevated border border-line-subtle p-2"
                      >
                        <input
                          value={slot.name}
                          placeholder="字段名"
                          onChange={(e) =>
                            setSlots((prev) =>
                              prev.map((x, i) => (i === idx ? { ...x, name: e.target.value } : x)),
                            )
                          }
                          className="col-span-3 rounded-lg bg-surface-panel border border-line-subtle px-2 py-1 text-ink-primary outline-none focus:border-brand"
                        />
                        <select
                          value={slot.dataType}
                          onChange={(e) => {
                            const dt = e.target.value;
                            setSlots((prev) =>
                              prev.map((x, i) =>
                                i === idx
                                  ? {
                                      ...x,
                                      dataType: dt,
                                      preferredEdgeSemantic:
                                        dt === 'Object' || dt === 'Array'
                                          ? 'typeAssociation'
                                          : 'normal',
                                    }
                                  : x,
                              ),
                            );
                          }}
                          className="col-span-2 rounded-lg bg-surface-panel border border-line-subtle px-2 py-1 text-ink-primary outline-none"
                        >
                          {DATA_TYPES.map((t) => (
                            <option key={t.value} value={t.value}>
                              {t.label}
                            </option>
                          ))}
                        </select>
                        <input
                          value={slot.valuePreview ?? ''}
                          placeholder="默认值"
                          onChange={(e) =>
                            setSlots((prev) =>
                              prev.map((x, i) =>
                                i === idx ? { ...x, valuePreview: e.target.value } : x,
                              ),
                            )
                          }
                          className="col-span-4 rounded-lg bg-surface-panel border border-line-subtle px-2 py-1 font-mono text-ink-primary outline-none focus:border-brand"
                        />
                        <select
                          value={portMode}
                          onChange={(e) => {
                            const m = e.target.value;
                            setSlots((prev) =>
                              prev.map((x, i) =>
                                i === idx
                                  ? {
                                      ...x,
                                      allowInput: m === 'in' || m === 'inout',
                                      allowOutput: m === 'out' || m === 'inout',
                                    }
                                  : x,
                              ),
                            );
                          }}
                          className="col-span-2 rounded-lg bg-surface-panel border border-line-subtle px-1.5 py-1 text-ink-primary outline-none"
                        >
                          <option value="inout">收 | 发</option>
                          <option value="in">仅收</option>
                          <option value="out">仅发</option>
                        </select>
                        <button
                          type="button"
                          onClick={() => setSlots((prev) => prev.filter((_, i) => i !== idx))}
                          className="col-span-1 flex justify-center p-1 text-ink-muted hover:text-rose-400"
                        >
                          <Trash2 className="w-3.5 h-3.5" />
                        </button>
                      </div>
                    );
                  })
                )}
              </div>
            </>
          ) : (
            <textarea
              rows={15}
              value={irText}
              onChange={(e) => setIrText(e.target.value)}
              spellCheck={false}
              className="vd-editor-font w-full rounded-xl bg-slate-950 border border-line-subtle p-3 font-mono text-sky-300 leading-relaxed outline-none focus:border-brand"
            />
          )}

          {error && (
            <div className="rounded-xl bg-rose-500/15 border border-rose-500/40 px-3 py-2 text-rose-300">
              {error}
            </div>
          )}
        </div>

        <div className="h-14 shrink-0 border-t border-line-subtle px-5 flex items-center justify-end gap-2">
          <button
            type="button"
            onClick={() => setNodeId(null)}
            className="rounded-xl px-4 py-1.5 text-ink-secondary hover:bg-surface-elevated"
          >
            取消
          </button>
          <button
            type="button"
            onClick={() => void handleSave()}
            className="inline-flex items-center gap-1.5 rounded-xl bg-brand hover:bg-brand-hover px-4 py-1.5 font-semibold text-white"
          >
            <Check className="w-3.5 h-3.5" />
            保存并关闭
          </button>
        </div>
      </div>
    </div>
  );
}
