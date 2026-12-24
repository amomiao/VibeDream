import type { ExecutionScriptKind, NodeSlotIR } from '@/bridge/contractTypes';
import {
  type ExecutionModelPreset,
  buildFlexibleMediaSlots,
  computeRecommendedTimeoutMs,
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
  resolveParamControl,
  saveCustomExecutionPreset,
} from '@/lib/executionPresets';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Check, CopyPlus, Play, Plus, Terminal, Trash2, X } from 'lucide-react';
import { useEffect, useState } from 'react';

interface ExecutionConfigModalProps {
  onRunNode: (nodeId: string) => void;
}

/**
 * 执行节点配置窗口（支持模组声明式配置文件切换、超时配置、自由输入槽位与脚本编辑）：
 * - 点击外部遮罩不关闭，仅通过 × / 取消 / 保存 关闭。
 */
export function ExecutionConfigModal({ onRunNode }: ExecutionConfigModalProps) {
  const nodeId = useWorkspaceUiStore((s) => s.execConfigNodeId);
  const setNodeId = useWorkspaceUiStore((s) => s.setExecConfigNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const node = useGraphCanvasStore((s) => s.graph?.nodes.find((n) => n.nodeId === nodeId));
  const enabledProfiles = useGraphCanvasStore((s) => s.enabledProfiles);
  const allMods = useGraphCanvasStore((s) => s.allMods);
  const updateNode = useGraphCanvasStore((s) => s.updateNode);

  const [presets, setPresets] = useState<ExecutionModelPreset[]>([]);
  const [modelPresetId, setModelPresetId] = useState('default');
  const [timeoutMs, setTimeoutMs] = useState(30000);
  const [paramsMap, setParamsMap] = useState<Record<string, string>>({});
  const [slots, setSlots] = useState<NodeSlotIR[]>([]);
  const [scriptKind, setScriptKind] = useState<ExecutionScriptKind>('powerShell');
  const [scriptContent, setScriptContent] = useState('');

  useEffect(() => {
    if (!node) return;
    const resolved = resolveExecutionProfilesForNode(node.modId, enabledProfiles);
    setPresets(resolved);
    setSlots(structuredClone(node.slots));
    setScriptKind(node.execution?.scriptKind ?? 'powerShell');
    setScriptContent(node.execution?.scriptContent ?? '');
    const defId = resolveDefaultProfileIdForNode(node, resolved, allMods);
    setModelPresetId(defId);
    setTimeoutMs(node.execution?.timeoutMs ?? 30000);
    const active = resolved.find((p) => p.id === defId);
    const params =
      node.execution?.parameters && Object.keys(node.execution.parameters).length > 0
        ? node.execution.parameters
        : (active?.parameters ?? {});
    setParamsMap({ ...params });
  }, [node, enabledProfiles, allMods]);

  if (!nodeId || !node) return null;

  const activePreset = presets.find((p) => p.id === modelPresetId);

  const handleSelectPreset = (nextId: string) => {
    setModelPresetId(nextId);
    const found = presets.find((p) => p.id === nextId);
    if (!found) return;
    setParamsMap({ ...found.parameters });
    setTimeoutMs(computeRecommendedTimeoutMs(found, timeoutMs));
    if (found.defaultRefMediaCount) {
      setSlots(buildFlexibleMediaSlots(found.defaultRefMediaCount));
    }
  };

  const handleCopyAsPreset = () => {
    const name = window.prompt('输入新配置文件名称:', `${node.title} 配置`);
    if (!name?.trim()) return;
    const customId = `custom_${Date.now().toString(36)}`;
    const newPreset: ExecutionModelPreset = {
      id: customId,
      modId: node.modId,
      name: name.trim(),
      configFile: `configs/${customId}.json`,
      category: 'custom',
      description: '用户复制保存的配置文件',
      timeoutMs,
      parameters: { ...paramsMap },
      options: activePreset?.options,
      parameterSchemas: activePreset?.parameterSchemas,
      inputLimits: activePreset?.inputLimits,
      defaultRefMediaCount:
        slots.filter((s) => s.acceptTypes.includes('image')).length || undefined,
    };
    const updated = saveCustomExecutionPreset(newPreset, enabledProfiles);
    setPresets(updated);
    setModelPresetId(newPreset.id);
    pushToast(`已复制为配置文件「${newPreset.name}」`, 'success');
  };

  const addSlot = () => {
    setSlots((prev) => [
      ...prev,
      {
        slotId: `in_${Date.now().toString(36)}`,
        name: `参考输入 ${prev.length + 1}`,
        dataType: 'Image',
        allowInput: true,
        allowOutput: false,
        acceptTypes: ['image', 'video'],
        preferredEdgeSemantic: 'normal',
      },
    ]);
  };

  const applyChanges = () => {
    updateNode(
      node.nodeId,
      {
        slots,
        execution: {
          scriptKind,
          scriptContent,
          scriptFilePath: node.execution?.scriptFilePath,
          modelPresetId,
          configProfileName:
            activePreset?.name ?? node.execution?.configProfileName ?? '默认脚本配置',
          promptText: node.execution?.promptText ?? '',
          parameters: { ...paramsMap },
          timeoutMs: Math.max(0, Math.round(timeoutMs)),
          lastStdout: node.execution?.lastStdout ?? '',
          lastStderr: node.execution?.lastStderr ?? '',
          lastExitCode: node.execution?.lastExitCode ?? 0,
        },
      },
      true,
    );
  };

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1060] bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="vd-glass-strong vd-ui-scaled w-full max-w-3xl max-h-[88vh] rounded-2xl flex flex-col overflow-hidden text-xs">
        <div className="h-12 shrink-0 border-b border-line-subtle px-5 flex items-center justify-between">
          <span className="text-sm font-bold text-ink-primary flex items-center gap-2">
            <Terminal className="w-4 h-4 text-brand" />
            执行节点配置 — {node.title}
          </span>
          <button
            type="button"
            onClick={() => setNodeId(null)}
            className="p-1 rounded-lg text-ink-muted hover:text-ink-primary"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto p-5 space-y-5">
          {/* Declarative Mod Config Profile & Timeout */}
          <section className="rounded-xl border border-line-subtle bg-surface-panel p-3.5 space-y-3">
            <div className="flex items-center justify-between gap-2 flex-wrap">
              <span className="font-semibold text-ink-primary">执行配置文件与超时设置</span>
              <div className="flex items-center gap-2">
                <select
                  value={modelPresetId}
                  onChange={(e) => handleSelectPreset(e.target.value)}
                  className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1 text-ink-primary outline-none focus:border-brand"
                >
                  {presets.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.name}
                    </option>
                  ))}
                </select>
                <button
                  type="button"
                  onClick={handleCopyAsPreset}
                  className="inline-flex items-center gap-1 rounded-lg bg-brand/15 hover:bg-brand/25 text-brand px-2.5 py-1 font-medium"
                >
                  <CopyPlus className="w-3.5 h-3.5" />
                  复制为配置文件
                </button>
              </div>
            </div>

            {activePreset && (
              <div className="rounded-lg bg-surface-elevated/70 border border-line-subtle px-3 py-2 text-[11px] text-ink-secondary leading-relaxed">
                {activePreset.description || '当前预设暂无详细说明'}
              </div>
            )}

            {/* Structured Localized Parameter Controls (No raw string key/value inputs) */}
            <div className="space-y-2.5">
              <div className="flex items-center justify-between">
                <span className="text-[11px] font-semibold text-ink-secondary">
                  配置文件预设参数（控件化）
                </span>
                <span className="text-[10px] font-mono text-ink-muted">
                  {Object.keys(paramsMap).length} 项
                </span>
              </div>
              {Object.keys(paramsMap).length === 0 ? (
                <div className="text-[11px] text-ink-muted py-1">当前预设无额外运行参数</div>
              ) : (
                <div className="grid grid-cols-1 md:grid-cols-2 gap-2.5">
                  {Object.entries(paramsMap).map(([k, v]) => {
                    const ctrl = resolveParamControl(k, v, activePreset);
                    const updateVal = (nextVal: string) =>
                      setParamsMap((prev) => ({ ...prev, [k]: nextVal }));

                    if (ctrl.controlType === 'boolean') {
                      const checked = v.toLowerCase() === 'true';
                      return (
                        <div
                          key={k}
                          className="flex items-center justify-between gap-2 rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-2"
                          title={ctrl.description || ctrl.label}
                        >
                          <span className="font-medium text-ink-primary truncate">
                            {ctrl.label}
                          </span>
                          <button
                            type="button"
                            role="switch"
                            aria-checked={checked}
                            onClick={() => updateVal(checked ? 'false' : 'true')}
                            className={`h-6 px-2.5 rounded-full text-[11px] font-semibold border transition-colors shrink-0 ${
                              checked
                                ? 'border-brand bg-brand text-white'
                                : 'border-line-strong bg-surface-panel text-ink-secondary'
                            }`}
                          >
                            {checked ? '已开启' : '已关闭'}
                          </button>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'chips' && ctrl.options && ctrl.options.length > 0) {
                      return (
                        <div
                          key={k}
                          className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-2 space-y-1.5"
                          title={ctrl.description || ctrl.label}
                        >
                          <div className="font-medium text-ink-primary text-[11px]">
                            {ctrl.label}
                          </div>
                          <div className="flex gap-1 flex-wrap">
                            {ctrl.options.map((opt) => (
                              <button
                                key={opt}
                                type="button"
                                onClick={() => updateVal(opt)}
                                className={`px-2 py-0.5 rounded-md text-[11px] border transition-colors ${
                                  v === opt
                                    ? 'border-brand bg-brand text-white font-semibold'
                                    : 'border-line-subtle bg-surface-panel text-ink-secondary hover:text-ink-primary'
                                }`}
                              >
                                {ctrl.optionLabels?.[opt] ?? opt}
                              </button>
                            ))}
                          </div>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'select' && ctrl.options && ctrl.options.length > 0) {
                      return (
                        <div
                          key={k}
                          className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-2 space-y-1"
                          title={ctrl.description || ctrl.label}
                        >
                          <div className="font-medium text-ink-primary text-[11px]">
                            {ctrl.label}
                          </div>
                          <select
                            value={ctrl.options.includes(v) ? v : ctrl.options[0]}
                            onChange={(e) => updateVal(e.target.value)}
                            className="w-full rounded-md bg-surface-panel border border-line-subtle px-2 py-1 text-[11.5px] text-ink-primary outline-none focus:border-brand"
                          >
                            {ctrl.options.map((opt) => (
                              <option key={opt} value={opt}>
                                {ctrl.optionLabels?.[opt] ?? opt}
                              </option>
                            ))}
                          </select>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'range') {
                      const min = ctrl.min ?? 0;
                      const max = ctrl.max ?? 100;
                      const step = ctrl.step ?? 1;
                      const numeric = Number.isFinite(Number(v)) ? Number(v) : min;
                      const clamped = Math.max(min, Math.min(max, numeric));
                      return (
                        <div
                          key={k}
                          className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-2 space-y-1"
                          title={ctrl.description || ctrl.label}
                        >
                          <div className="flex items-center justify-between text-[11px]">
                            <span className="font-medium text-ink-primary">
                              {ctrl.label}
                              {ctrl.unit ? ` (${ctrl.unit})` : ''}
                            </span>
                            <span className="text-[10px] font-mono text-ink-muted">
                              {min} ~ {max}
                            </span>
                          </div>
                          <div className="flex items-center gap-2">
                            <input
                              type="range"
                              min={min}
                              max={max}
                              step={step}
                              value={clamped}
                              onChange={(e) => updateVal(e.target.value)}
                              className="flex-1 accent-brand cursor-pointer"
                            />
                            <input
                              type="number"
                              min={min}
                              max={max}
                              step={step}
                              value={v}
                              onChange={(e) => updateVal(e.target.value)}
                              className="w-20 shrink-0 rounded-md bg-surface-panel border border-line-subtle px-2 py-0.5 font-mono text-[11px] text-ink-primary text-right outline-none focus:border-brand"
                            />
                          </div>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'number') {
                      return (
                        <div
                          key={k}
                          className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-2 space-y-1"
                          title={ctrl.description || ctrl.label}
                        >
                          <div className="font-medium text-ink-primary text-[11px]">
                            {ctrl.label}
                          </div>
                          <input
                            type="number"
                            value={v}
                            onChange={(e) => updateVal(e.target.value)}
                            className="w-full rounded-md bg-surface-panel border border-line-subtle px-2 py-1 font-mono text-[11.5px] text-ink-primary outline-none focus:border-brand"
                          />
                        </div>
                      );
                    }

                    return (
                      <div
                        key={k}
                        className="rounded-lg bg-surface-elevated/60 border border-line-subtle px-2.5 py-2 space-y-1"
                        title="此参数为预设只读值，请通过上方预设下拉切换"
                      >
                        <div className="flex items-center justify-between text-[11px]">
                          <span className="font-medium text-ink-primary">{ctrl.label}</span>
                          <span className="text-[9.5px] px-1.5 py-0.2 rounded bg-surface-panel text-ink-muted">
                            预设只读
                          </span>
                        </div>
                        <div className="rounded-md bg-surface-panel/70 border border-line-subtle px-2 py-1 font-mono text-[11px] text-ink-secondary truncate">
                          {ctrl.optionLabels?.[v] ?? v}
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </div>

            {/* Timeout Configuration (支持长耗时视频生成：0 = 不限时，最高支持 7,200,000 ms) */}
            <div className="flex items-center justify-between gap-2 flex-wrap pt-2 border-t border-line-subtle">
              <div className="flex items-center gap-2">
                <span className="text-[11px] text-ink-secondary">超时上限 (ms，0=不限时)</span>
                <input
                  type="number"
                  min={0}
                  max={7200000}
                  step={10000}
                  value={timeoutMs}
                  onChange={(e) => setTimeoutMs(Math.max(0, Number(e.target.value) || 0))}
                  className="w-28 rounded-lg bg-surface-elevated border border-line-subtle px-2 py-1 font-mono text-ink-primary outline-none focus:border-brand"
                />
              </div>
              <div className="flex items-center gap-1">
                {[
                  { label: '30秒', ms: 30000 },
                  { label: '10分钟', ms: 600000 },
                  { label: '1小时', ms: 3600000 },
                  { label: '不限时', ms: 0 },
                ].map((opt) => (
                  <button
                    key={opt.label}
                    type="button"
                    onClick={() => setTimeoutMs(opt.ms)}
                    className={`px-2 py-0.5 rounded-md border text-[10.5px] ${
                      timeoutMs === opt.ms
                        ? 'border-brand bg-brand/15 text-brand font-semibold'
                        : 'border-line-subtle bg-surface-elevated text-ink-secondary hover:border-brand/60'
                    }`}
                  >
                    {opt.label}
                  </button>
                ))}
              </div>
            </div>
          </section>

          {/* Flexible Input Slots */}
          <section className="space-y-2.5">
            <div className="flex items-center justify-between">
              <span className="font-semibold text-ink-secondary">输入槽位</span>
              <button
                type="button"
                onClick={addSlot}
                className="inline-flex items-center gap-1 rounded-lg bg-brand/15 hover:bg-brand/25 text-brand px-2.5 py-1 font-medium"
              >
                <Plus className="w-3.5 h-3.5" />
                添加输入槽
              </button>
            </div>

            <div className="space-y-1.5">
              {slots.map((s, idx) => (
                <div
                  key={s.slotId}
                  className="flex items-center gap-2 rounded-xl bg-surface-elevated border border-line-subtle p-2"
                >
                  <input
                    value={s.name}
                    onChange={(e) =>
                      setSlots((prev) =>
                        prev.map((x, i) => (i === idx ? { ...x, name: e.target.value } : x)),
                      )
                    }
                    className="flex-1 rounded-lg bg-surface-panel border border-line-subtle px-2 py-1 text-ink-primary outline-none focus:border-brand"
                  />
                  <select
                    value={s.dataType}
                    onChange={(e) =>
                      setSlots((prev) =>
                        prev.map((x, i) =>
                          i === idx
                            ? {
                                ...x,
                                dataType: e.target.value,
                                acceptTypes: [e.target.value.toLowerCase()],
                              }
                            : x,
                        ),
                      )
                    }
                    className="rounded-lg bg-surface-panel border border-line-subtle px-2 py-1 text-ink-primary outline-none"
                  >
                    <option value="String">文本</option>
                    <option value="Image">图片</option>
                    <option value="Video">视频</option>
                    <option value="Audio">音乐</option>
                    <option value="Object">对象</option>
                  </select>
                  <button
                    type="button"
                    onClick={() => setSlots((prev) => prev.filter((_, i) => i !== idx))}
                    className="p-1 text-ink-muted hover:text-rose-400"
                  >
                    <Trash2 className="w-3.5 h-3.5" />
                  </button>
                </div>
              ))}
            </div>
          </section>

          {/* Script Editor */}
          <section className="space-y-2">
            <div className="flex items-center justify-between">
              <span className="font-semibold text-ink-secondary">脚本内容</span>
              <select
                value={scriptKind}
                onChange={(e) => setScriptKind(e.target.value as ExecutionScriptKind)}
                className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1 text-ink-primary outline-none"
              >
                <option value="python">Python (.py)</option>
                <option value="dotNet">.NET (C# / .dll / .csproj)</option>
                <option value="powerShell">PowerShell (.ps1)</option>
                <option value="batch">Batch (.bat)</option>
              </select>
            </div>

            <textarea
              rows={8}
              value={scriptContent}
              onChange={(e) => setScriptContent(e.target.value)}
              spellCheck={false}
              className="vd-editor-font w-full rounded-xl bg-slate-950 border border-line-subtle p-3 font-mono text-emerald-300 leading-relaxed outline-none focus:border-brand"
            />
          </section>

          {node.execution?.lastStdout && (
            <section className="space-y-1">
              <div className="text-[11px] text-ink-muted">最近输出:</div>
              <pre className="rounded-xl bg-surface-elevated p-2.5 font-mono text-[11px] text-ink-secondary whitespace-pre-wrap max-h-28 overflow-y-auto">
                {node.execution.lastStdout}
              </pre>
            </section>
          )}
        </div>

        <div className="h-14 shrink-0 border-t border-line-subtle px-5 flex items-center justify-between">
          <button
            type="button"
            onClick={() => {
              applyChanges();
              setNodeId(null);
              onRunNode(node.nodeId);
            }}
            className="inline-flex items-center gap-1.5 rounded-xl bg-emerald-600 hover:bg-emerald-500 px-4 py-1.5 font-semibold text-white"
          >
            <Play className="w-3.5 h-3.5 fill-current" />
            保存并执行
          </button>

          <div className="flex gap-2">
            <button
              type="button"
              onClick={() => setNodeId(null)}
              className="rounded-xl px-4 py-1.5 text-ink-secondary hover:bg-surface-elevated"
            >
              取消
            </button>
            <button
              type="button"
              onClick={() => {
                applyChanges();
                pushToast('执行节点配置已保存', 'success');
                setNodeId(null);
              }}
              className="inline-flex items-center gap-1.5 rounded-xl bg-brand hover:bg-brand-hover px-4 py-1.5 font-semibold text-white"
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
