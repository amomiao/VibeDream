import type { ModManifest } from '@/bridge/contractTypes';
import { AlertTriangle, Blocks, Lock, ShieldCheck } from 'lucide-react';

interface ModRowItemProps {
  mod: ModManifest;
  enabled: boolean;
  checked: boolean;
  focused: boolean;
  missingDeps: string[];
  conflicts: string[];
  onToggleCheck: (modId: string) => void;
  onFocus: (modId: string) => void;
  onToggleEnabled: (mod: ModManifest, nextEnabled: boolean) => void;
}

function formatBytes(bytes?: number): string {
  if (!bytes || bytes <= 0) return '';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

/** 对标 PCL2 MyLocalModItem 的高信息密度紧凑单行卡片 */
export function ModRowItem({
  mod,
  enabled,
  checked,
  focused,
  missingDeps,
  conflicts,
  onToggleCheck,
  onFocus,
  onToggleEnabled,
}: ModRowItemProps) {
  const hasWarning = enabled && (missingDeps.length > 0 || conflicts.length > 0);
  const accent = mod.nodes[0]?.accentColor ?? '#4F8CFF';
  const sizeLabel = formatBytes(mod.fileSizeBytes);

  return (
    <div
      onClick={() => onFocus(mod.modId)}
      className={`group flex items-center gap-3 rounded-xl border px-3 py-2.5 cursor-pointer transition-colors ${
        focused
          ? 'border-brand bg-brand/10'
          : enabled
            ? 'border-line-subtle bg-surface-elevated/60 hover:border-brand/50'
            : 'border-line-subtle/70 bg-surface-panel/50 opacity-80 hover:opacity-100 hover:border-line-strong'
      }`}
    >
      {/* Multi-select checkbox */}
      <input
        type="checkbox"
        checked={checked}
        disabled={mod.isCore}
        onClick={(e) => e.stopPropagation()}
        onChange={() => onToggleCheck(mod.modId)}
        title={mod.isCore ? '核心内置包不可批量停用' : '勾选以批量操作'}
        className="w-3.5 h-3.5 accent-[#4F8CFF] rounded shrink-0 disabled:opacity-30 cursor-pointer disabled:cursor-not-allowed"
      />

      {/* Icon badge */}
      <div
        className="w-9 h-9 rounded-lg flex items-center justify-center shrink-0 border border-white/10"
        style={{ backgroundColor: `${accent}22`, color: accent }}
      >
        <Blocks className="w-4 h-4" />
      </div>

      {/* Main 2-line info */}
      <div className="flex-1 min-w-0">
        <div className="flex items-center gap-1.5 flex-wrap">
          <span className="text-xs font-bold text-ink-primary truncate">{mod.name}</span>
          <span className="text-[10px] font-mono px-1.5 py-0.2 rounded bg-surface-panel border border-line-subtle text-ink-muted shrink-0">
            {mod.modId} v{mod.version}
          </span>
          {mod.isCore && (
            <span className="inline-flex items-center gap-0.5 text-[10px] px-1.5 py-0.2 rounded-full bg-emerald-500/15 text-emerald-400 font-semibold shrink-0">
              <ShieldCheck className="w-2.5 h-2.5" />
              核心
            </span>
          )}
          {!enabled && !mod.isCore && (
            <span className="text-[10px] px-1.5 py-0.2 rounded-full bg-slate-500/20 text-ink-muted shrink-0">
              未启用
            </span>
          )}
          {hasWarning && (
            <span
              title={[
                missingDeps.length > 0 ? `缺少依赖: ${missingDeps.join(', ')}` : '',
                conflicts.length > 0 ? `存在冲突: ${conflicts.join(', ')}` : '',
              ]
                .filter(Boolean)
                .join(' | ')}
              className="inline-flex items-center gap-0.5 text-[10px] px-1.5 py-0.2 rounded-full bg-amber-500/20 text-amber-300 font-semibold shrink-0"
            >
              <AlertTriangle className="w-2.5 h-2.5" />
              依赖警告
            </span>
          )}
        </div>

        <div className="flex items-center gap-2 text-[11px] text-ink-muted mt-0.5 truncate">
          <span>{mod.nodes.length} 个节点原型</span>
          <span>·</span>
          <span className="truncate">{mod.author || 'Community'}</span>
          {sizeLabel && (
            <>
              <span>·</span>
              <span className="font-mono">{sizeLabel}</span>
            </>
          )}
          {mod.tags.length > 0 && (
            <>
              <span>·</span>
              <span className="truncate">{mod.tags.slice(0, 3).join(', ')}</span>
            </>
          )}
        </div>
      </div>

      {/* Right quick toggle switch */}
      <div className="shrink-0 flex items-center gap-2" onClick={(e) => e.stopPropagation()}>
        {mod.isCore ? (
          <span
            title="Core 核心原语包始终启用"
            className="inline-flex items-center gap-1 text-[10px] text-ink-muted px-2 py-1"
          >
            <Lock className="w-3 h-3" />
            锁定
          </span>
        ) : (
          <button
            type="button"
            role="switch"
            aria-checked={enabled}
            aria-label={enabled ? `停用 ${mod.name}` : `启用 ${mod.name}`}
            onClick={() => onToggleEnabled(mod, !enabled)}
            className={`relative w-10 h-5 rounded-full transition-colors ${
              enabled ? 'bg-emerald-500' : 'bg-surface-panel border border-line-strong'
            }`}
          >
            <span
              className={`absolute top-0.5 w-4 h-4 rounded-full bg-white shadow transition-transform ${
                enabled ? 'left-[22px]' : 'left-0.5'
              }`}
            />
          </button>
        )}
      </div>
    </div>
  );
}
