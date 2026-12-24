import type { CanvasNodeIR, NodeSlotIR } from '@/bridge/contractTypes';
import { Plus, Settings2 } from 'lucide-react';
import type React from 'react';

interface ModuleNodeBodyProps {
  node: CanvasNodeIR;
  selected: boolean;
  hovered: boolean;
  showPorts: boolean;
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

/**
 * 模块节点专用双矩形构型（严格还原手绘草图 d09245c0_sketch_mxyg4ir8.png）：
 * 1. 上方为宽“横矩形”大头（承载模块名、说明与配置入口）
 * 2. 下方居中挂接窄“竖矩形”成员区，成员增多时自动向下变长（不截断、不套统一大框）
 * 3. 每个成员条目均独立提供左右 (收|发) 端口锚点
 */
export function ModuleNodeBody({
  node,
  selected,
  hovered,
  showPorts,
  onStartSlotConnect,
  onCompleteSlotConnect,
  onOpenConfigIr,
}: ModuleNodeBodyProps) {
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

  return (
    <div className="flex flex-col items-center w-full select-none">
      {/* 1. Wide Horizontal Header Rectangle ("横矩形" — Updream #262626 / 8px) */}
      <div
        onDoubleClick={(e) => {
          e.stopPropagation();
          onOpenConfigIr(node.nodeId);
        }}
        style={outlineStyle(selected, hovered)}
        className="w-full rounded-[8px] bg-surface-panel px-3.5 py-2.5 space-y-1 cursor-pointer transition-shadow"
      >
        <div className="flex items-center justify-between gap-2">
          <span className="text-xs font-semibold text-ink-primary truncate">{node.title}</span>
          <button
            type="button"
            title="编辑模块成员"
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
        <div className="text-[11px] text-ink-muted truncate">
          {node.summary || '模块节点 · 双击管理成员字段'}
        </div>
      </div>

      {/* 2. Narrow Vertical Hanging Rectangle ("竖矩形" — grows taller automatically as slots increase!) */}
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
            const typeInfo = TYPE_BADGE[slot.dataType] ?? {
              label: slot.dataType,
              cls: 'bg-slate-600 text-white',
            };
            return (
              <div
                key={slot.slotId}
                className="relative h-7 rounded-md border border-line-subtle bg-surface-elevated px-2 flex items-center justify-between gap-2 text-[11px]"
              >
                {/* Left Input Slot Handle (Oversized zero-gap hit zone) */}
                {slot.allowInput && showPorts && (
                  <button
                    type="button"
                    title={`接入 ${slot.name}`}
                    onPointerDown={(e) => e.stopPropagation()}
                    onPointerUp={(e) => {
                      e.stopPropagation();
                      onCompleteSlotConnect(node.nodeId, slot.slotId);
                    }}
                    className="group absolute -left-[34px] top-1/2 -translate-y-1/2 w-[36px] h-[34px] flex items-center justify-start pl-[4px] cursor-crosshair bg-transparent"
                  >
                    <span className="vd-updream-port !w-[22px] !h-[22px] shadow">
                      <Plus className="w-3 h-3" />
                    </span>
                  </button>
                )}

                <span className="font-semibold text-ink-primary truncate">{slot.name}</span>

                <div className="flex items-center gap-1.5 shrink-0">
                  {slot.valuePreview && (
                    <span className="text-[10px] font-mono text-ink-muted max-w-[68px] truncate">
                      {slot.valuePreview}
                    </span>
                  )}
                  <span
                    className={`text-[9px] font-semibold px-1.5 py-0.2 rounded ${typeInfo.cls}`}
                  >
                    {typeInfo.label}
                  </span>
                </div>

                {/* Right Output Slot Handle (Oversized zero-gap hit zone) */}
                {slot.allowOutput && showPorts && (
                  <button
                    type="button"
                    title={`从 ${slot.name} 拉出连线`}
                    onPointerDown={(e) => onStartSlotConnect(e, node, slot)}
                    className="group absolute -right-[34px] top-1/2 -translate-y-1/2 w-[36px] h-[34px] flex items-center justify-end pr-[4px] cursor-crosshair bg-transparent"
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
