import type { CanvasNodeIR, NodeSlotIR } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { Plus, Settings2 } from 'lucide-react';
import type React from 'react';

interface ModuleNodeBodyProps {
  node: CanvasNodeIR;
  selected: boolean;
  hovered: boolean;
  showPorts: boolean;
  onStartHeaderConnect: (e: React.PointerEvent, node: CanvasNodeIR) => void;
  onCompleteHeaderConnect: (nodeId: string) => void;
  onStartSlotConnect: (e: React.PointerEvent, node: CanvasNodeIR, slot: NodeSlotIR) => void;
  onCompleteSlotConnect: (nodeId: string, slotId: string) => void;
  onOpenConfigIr: (nodeId: string) => void;
}

const TYPE_BADGE: Record<string, { label: string; cls: string }> = {
  Object: { label: '对象', cls: 'bg-sky-600 text-white' },
  Array: { label: '列表', cls: 'bg-indigo-600 text-white' },
  String: { label: '文本', cls: 'bg-emerald-600 text-white' },
  Number: { label: '数字', cls: 'bg-amber-600 text-white' },
  Boolean: { label: '开关', cls: 'bg-pink-600 text-white' },
  Null: { label: '空值', cls: 'bg-slate-600 text-white' },
};

const HEX_COLOR_RE = /^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/;

export function getCleanModuleSummary(summary?: string): string {
  const s = (summary ?? '').trim();
  if (!s || s.includes('文本大头') || s.includes('ConfigIR 结构条目')) return '';
  return s;
}

/**
 * 模块节点专用双矩形构型：
 * 1. 上方为宽“横矩形”大头（承载模块名、可选简介与成员编辑入口，自身亦带独立收/发端口仅作结构指向）
 * 2. 下方居中挂接窄“竖矩形”成员区，成员增多时自动向下变长
 * 3. 每个成员条目提供独立左右 (收|发) 端口锚点，并支持 ConfigIR `vibe.widget = "color"` 色块微件
 */
export function ModuleNodeBody({
  node,
  selected,
  hovered,
  showPorts,
  onStartHeaderConnect,
  onCompleteHeaderConnect,
  onStartSlotConnect,
  onCompleteSlotConnect,
  onOpenConfigIr,
}: ModuleNodeBodyProps) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const cleanSummary = getCleanModuleSummary(node.summary);

  const outlineStyle = (isSel: boolean, isHov: boolean): React.CSSProperties => ({
    outline: `1px solid ${
      node.borderColor ||
      (isSel
        ? 'var(--vd-node-border-selected)'
        : isHov
          ? 'var(--vd-node-border-hover)'
          : 'var(--vd-node-border-normal)')
    }`,
    boxShadow: isSel
      ? '0 0 0 2px var(--vd-node-glow-selected), var(--vd-shadow-floating)'
      : 'var(--vd-shadow-node)',
  });

  const handleColorChange = (slot: NodeSlotIR, nextHex: string) => {
    const updatedSlots = node.slots.map((s) =>
      s.slotId === slot.slotId ? { ...s, valuePreview: nextHex } : s,
    );
    updateNode(node.nodeId, { slots: updatedSlots }, false);
    void invokeHost('moduleIr.updateSlotValue', {
      nodeId: node.nodeId,
      slotId: slot.slotId,
      value: nextHex,
    }).catch(() => {});
  };

  return (
    <div className="flex flex-col items-center w-full select-none">
      {/* 1. Wide Horizontal Header Rectangle（大头本身亦具备收/发端口，仅作结构指向） */}
      <div
        onDoubleClick={(e) => {
          e.stopPropagation();
          onOpenConfigIr(node.nodeId);
        }}
        style={outlineStyle(selected, hovered)}
        className="relative w-full rounded-[8px] bg-surface-panel px-3.5 py-2.5 space-y-1 cursor-pointer transition-shadow"
      >
        {/* Header Left Input Port */}
        {showPorts && (
          <button
            type="button"
            title="接入模块大头（仅结构指向）"
            onPointerDown={(e) => e.stopPropagation()}
            onPointerUp={(e) => {
              e.stopPropagation();
              onCompleteHeaderConnect(node.nodeId);
            }}
            className="group absolute -left-[46px] top-1/2 -translate-y-1/2 z-[70] w-[48px] h-[44px] flex items-center justify-start pl-[6px] cursor-crosshair bg-transparent"
          >
            <span className="vd-updream-port !w-[22px] !h-[22px] shadow">
              <Plus className="w-3 h-3" />
            </span>
          </button>
        )}

        {/* Header Right Output Port */}
        {showPorts && (
          <button
            type="button"
            title="从模块大头拉出连线（仅结构指向）"
            onPointerDown={(e) => onStartHeaderConnect(e, node)}
            className="group absolute -right-[46px] top-1/2 -translate-y-1/2 z-[70] w-[48px] h-[44px] flex items-center justify-end pr-[6px] cursor-crosshair bg-transparent"
          >
            <span className="vd-updream-port !w-[22px] !h-[22px] shadow">
              <Plus className="w-3 h-3" />
            </span>
          </button>
        )}

        <div className="flex items-center justify-between gap-2">
          <span className="text-xs font-semibold text-ink-primary truncate">{node.title}</span>
          <button
            type="button"
            title="编辑模块成员与简介"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={(e) => {
              e.stopPropagation();
              onOpenConfigIr(node.nodeId);
            }}
            className="inline-flex items-center gap-1 text-[10px] font-medium px-2 py-0.5 rounded-full bg-surface-elevated hover:bg-brand hover:text-white text-ink-secondary border border-line-subtle shrink-0 transition-colors"
          >
            <Settings2 className="w-3 h-3" />
            成员 {node.slots.length}
          </button>
        </div>
        {cleanSummary && (
          <div className="text-[11px] text-ink-muted truncate" title={cleanSummary}>
            {cleanSummary}
          </div>
        )}
      </div>

      {/* 2. Narrow Vertical Hanging Rectangle（成员增多时自动向下变长） */}
      <div
        style={{
          width: 'calc(100% - 36px)',
          ...outlineStyle(selected, hovered),
        }}
        className="mt-[1px] rounded-b-[8px] bg-surface-elevated px-2.5 py-2 space-y-1.5 transition-shadow"
      >
        {node.slots.length === 0 ? (
          <div className="py-2 text-center text-[11px] text-ink-muted">
            暂无成员，点击上方编辑添加
          </div>
        ) : (
          node.slots.map((slot) => {
            const isMapSummary = Boolean(slot.tags?.['vibe.mapSummary']);
            const hasConflict = slot.tags?.['agg.conflict'] === 'true';
            const typeInfo = isMapSummary
              ? { label: '字典', cls: 'bg-purple-600 text-white' }
              : (TYPE_BADGE[slot.dataType] ?? {
                  label: slot.dataType,
                  cls: 'bg-slate-600 text-white',
                });
            const valStr = (slot.valuePreview ?? '').trim();
            const isColorWidget = slot.widget === 'color' && HEX_COLOR_RE.test(valStr);
            const pickerHex = valStr.length === 9 ? valStr.slice(0, 7) : valStr;
            const tooltip = [
              slot.displayLabel ? `${slot.displayLabel} (${slot.name})` : slot.name,
              slot.description || '',
              hasConflict ? '⚠ 聚合检测到多类型冲突' : '',
              slot.valuePreview ? `值/摘要: ${slot.valuePreview}` : '',
            ]
              .filter(Boolean)
              .join('\n');

            return (
              <div
                key={slot.slotId}
                data-slot-id={slot.slotId}
                title={tooltip}
                className={`relative h-7 rounded-md border bg-surface-elevated px-2 flex items-center justify-between gap-1.5 text-[11px] ${
                  hasConflict ? 'border-amber-500/70' : 'border-line-subtle'
                }`}
              >
                {/* Left Input Slot Handle */}
                {slot.allowInput && showPorts && (
                  <button
                    type="button"
                    data-slot-id={slot.slotId}
                    title={`接入 ${slot.displayLabel || slot.name}`}
                    onPointerDown={(e) => e.stopPropagation()}
                    onPointerUp={(e) => {
                      e.stopPropagation();
                      onCompleteSlotConnect(node.nodeId, slot.slotId);
                    }}
                    className="group absolute -left-[34px] top-1/2 -translate-y-1/2 z-[70] w-[36px] h-[34px] flex items-center justify-start pl-[4px] cursor-crosshair bg-transparent"
                  >
                    <span className="vd-updream-port !w-[22px] !h-[22px] shadow">
                      <Plus className="w-3 h-3" />
                    </span>
                  </button>
                )}

                <div className="flex items-center gap-1 min-w-0 flex-1">
                  {hasConflict && (
                    <span
                      className="w-1.5 h-1.5 rounded-full bg-amber-400 shrink-0"
                      title="存在多类型冲突"
                    />
                  )}
                  <span className="font-semibold text-ink-primary truncate">
                    {slot.displayLabel || slot.name}
                  </span>
                  {slot.displayLabel && slot.displayLabel !== slot.name && (
                    <span className="text-[9.5px] font-mono text-ink-muted truncate max-w-[74px] opacity-75">
                      {slot.name}
                    </span>
                  )}
                </div>

                <div className="flex items-center gap-1.5 shrink-0">
                  {slot.valuePreview && (
                    <span className="text-[10px] font-mono text-ink-muted max-w-[72px] truncate">
                      {slot.valuePreview}
                    </span>
                  )}
                  {isColorWidget && (
                    <label
                      title={`点击修改颜色 (${valStr})`}
                      onPointerDown={(e) => e.stopPropagation()}
                      onClick={(e) => e.stopPropagation()}
                      className="relative w-4 h-4 rounded border border-white/40 shadow-sm cursor-pointer shrink-0 overflow-hidden"
                      style={{ backgroundColor: valStr }}
                    >
                      <input
                        type="color"
                        value={pickerHex}
                        onChange={(e) => handleColorChange(slot, e.target.value)}
                        className="absolute inset-0 opacity-0 cursor-pointer w-full h-full"
                      />
                    </label>
                  )}
                  <span
                    className={`text-[9px] font-semibold px-1.5 py-0.2 rounded ${typeInfo.cls}`}
                  >
                    {typeInfo.label}
                  </span>
                </div>

                {/* Right Output Slot Handle */}
                {slot.allowOutput && showPorts && (
                  <button
                    type="button"
                    title={`从 ${slot.displayLabel || slot.name} 拉出连线`}
                    onPointerDown={(e) => onStartSlotConnect(e, node, slot)}
                    className="group absolute -right-[34px] top-1/2 -translate-y-1/2 z-[70] w-[36px] h-[34px] flex items-center justify-end pr-[4px] cursor-crosshair bg-transparent"
                  >
                    <span
                      className={`vd-updream-port !w-[22px] !h-[22px] shadow ${
                        slot.preferredEdgeSemantic === 'typeAssociation'
                          ? '!border-sky-400 !text-sky-300'
                          : ''
                      }`}
                    >
                      <Plus className="w-3 h-3" />
                    </span>
                  </button>
                )}
              </div>
            );
          })
        )}
      </div>
    </div>
  );
}
