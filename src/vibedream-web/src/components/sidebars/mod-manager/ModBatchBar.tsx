import { Check, PowerOff, X } from 'lucide-react';

interface ModBatchBarProps {
  selectableCount: number;
  selectedCount: number;
  onSelectAll: () => void;
  onInvertSelection: () => void;
  onClearSelection: () => void;
  onBatchEnable: () => void;
  onBatchDisable: () => void;
}

/** 对标 PCL2 PageInstanceMod 批量操作条 */
export function ModBatchBar({
  selectableCount,
  selectedCount,
  onSelectAll,
  onInvertSelection,
  onClearSelection,
  onBatchEnable,
  onBatchDisable,
}: ModBatchBarProps) {
  if (selectableCount === 0) return null;

  return (
    <div className="flex items-center justify-between gap-2 rounded-xl bg-surface-panel border border-line-subtle px-3 py-1.5 text-[11px]">
      <div className="flex items-center gap-2 text-ink-secondary">
        <button
          type="button"
          onClick={onSelectAll}
          className="px-2 py-0.5 rounded-lg hover:bg-surface-elevated hover:text-ink-primary"
        >
          全选
        </button>
        <button
          type="button"
          onClick={onInvertSelection}
          className="px-2 py-0.5 rounded-lg hover:bg-surface-elevated hover:text-ink-primary"
        >
          反选
        </button>
        <span className="text-ink-muted">
          已选 <strong className="text-ink-primary">{selectedCount}</strong> / {selectableCount} 项
        </span>
      </div>

      {selectedCount > 0 && (
        <div className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={onBatchEnable}
            className="inline-flex items-center gap-1 rounded-lg bg-emerald-600 hover:bg-emerald-500 px-2.5 py-1 text-white font-semibold"
          >
            <Check className="w-3 h-3" />
            批量启用
          </button>
          <button
            type="button"
            onClick={onBatchDisable}
            className="inline-flex items-center gap-1 rounded-lg bg-surface-elevated border border-line-strong hover:border-rose-400 hover:text-rose-300 px-2.5 py-1 text-ink-primary font-semibold"
          >
            <PowerOff className="w-3 h-3" />
            批量停用
          </button>
          <button
            type="button"
            title="清除选择"
            onClick={onClearSelection}
            className="p-1 rounded-lg text-ink-muted hover:text-ink-primary"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      )}
    </div>
  );
}
