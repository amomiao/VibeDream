import type { ModManifest } from '@/bridge/contractTypes';
import {
  AlertTriangle,
  Blocks,
  CheckCircle2,
  Copy,
  FolderOpen,
  Settings2,
  ShieldCheck,
  Terminal,
} from 'lucide-react';

interface ModDetailDrawerProps {
  mod: ModManifest | null;
  enabled: boolean;
  enabledModIds: string[];
  onCopyId: (modId: string) => void;
  onRevealDir: (modId: string) => void;
  onOpenSettings: (modId: string) => void;
}

/** 可折叠右侧详情侧栏：元数据、前往独立模组设置页入口、依赖/冲突检查与节点原型清单 */
export function ModDetailDrawer({
  mod,
  enabled,
  enabledModIds,
  onCopyId,
  onRevealDir,
  onOpenSettings,
}: ModDetailDrawerProps) {
  if (!mod) {
    return (
      <aside className="hidden md:flex w-[380px] shrink-0 border-l border-line-subtle bg-surface-panel/40 p-5 flex-col items-center justify-center text-center text-xs text-ink-muted">
        <Blocks className="w-7 h-7 mb-2 opacity-40" />
        <div>点击左侧任意模组查看</div>
        <div>依赖校验、本机环境设置入口与节点原型详情</div>
      </aside>
    );
  }

  const enabledSet = new Set(enabledModIds.map((id) => id.toLowerCase()));
  const deps = mod.dependencies ?? [];
  const conflicts = mod.conflictsWith ?? [];
  const schema = mod.settingsSchema ?? [];
  const accent = mod.nodes[0]?.accentColor ?? '#4F8CFF';

  return (
    <aside className="hidden md:flex w-[380px] shrink-0 border-l border-line-subtle bg-surface-panel/50 p-5 flex-col gap-4 overflow-y-auto text-xs">
      {/* Header */}
      <div className="space-y-2">
        <div className="flex items-start gap-2.5">
          <div
            className="w-10 h-10 rounded-xl flex items-center justify-center shrink-0 border border-white/10"
            style={{ backgroundColor: `${accent}22`, color: accent }}
          >
            <Blocks className="w-5 h-5" />
          </div>
          <div className="min-w-0 flex-1">
            <div className="font-bold text-ink-primary leading-snug">{mod.name}</div>
            <div className="text-[11px] font-mono text-ink-muted mt-0.5">
              {mod.modId} · v{mod.version}
            </div>
          </div>
        </div>

        <p className="text-[11px] text-ink-secondary leading-relaxed">
          {mod.description || '暂无描述'}
        </p>

        <div className="flex items-center gap-1.5 flex-wrap text-[10px]">
          <span className="px-2 py-0.5 rounded-full bg-surface-elevated border border-line-subtle text-ink-secondary">
            作者: {mod.author || 'Community'}
          </span>
          <span
            className={`px-2 py-0.5 rounded-full font-semibold ${
              mod.isCore
                ? 'bg-emerald-700 text-white'
                : enabled
                  ? 'bg-brand text-white'
                  : 'bg-surface-elevated border border-line-subtle text-ink-muted'
            }`}
          >
            {mod.isCore ? '核心内置' : enabled ? '当前工作区已启用' : '当前工作区未启用'}
          </span>
        </div>

        <div className="flex gap-1.5 pt-1">
          <button
            type="button"
            onClick={() => onCopyId(mod.modId)}
            className="flex-1 inline-flex items-center justify-center gap-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand py-1.5 text-[11px] text-ink-primary"
          >
            <Copy className="w-3 h-3" />
            复制 ID
          </button>
          <button
            type="button"
            onClick={() => onRevealDir(mod.modId)}
            className="flex-1 inline-flex items-center justify-center gap-1 rounded-lg bg-surface-elevated border border-line-subtle hover:border-brand py-1.5 text-[11px] text-ink-primary"
          >
            <FolderOpen className="w-3 h-3" />
            打开目录
          </button>
        </div>
      </div>

      {/* Mod-Level Machine Settings Jump Card */}
      {!mod.isCore && schema.length > 0 && (
        <div className="border-t border-line-subtle pt-3 space-y-2">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[11px] font-bold text-ink-primary inline-flex items-center gap-1.5">
              <Settings2 className="w-3.5 h-3.5 text-brand" />
              模组级本机配置 ({schema.length} 项)
            </span>
            <button
              type="button"
              onClick={() => onOpenSettings(mod.modId)}
              className="inline-flex items-center gap-1 rounded-lg bg-brand hover:bg-brand-hover text-white px-2.5 py-1 text-[11px] font-semibold"
            >
              前往模组设置 →
            </button>
          </div>
          <p className="text-[10.5px] text-ink-muted leading-relaxed">
            本机解释器、模型目录、端点与密钥配置位于独立的「模组设置」分页，点击按钮即可直接定位到此模组。
          </p>
        </div>
      )}

      {/* Dependencies & Conflicts */}
      <div className="border-t border-line-subtle pt-3 space-y-1.5">
        <div className="text-[11px] font-bold text-ink-secondary">依赖与兼容性检查</div>
        {deps.length === 0 && conflicts.length === 0 ? (
          <div className="flex items-center gap-1.5 text-[11px] text-emerald-600 font-medium">
            <ShieldCheck className="w-3.5 h-3.5" />
            <span>无前置依赖与已知冲突</span>
          </div>
        ) : (
          <div className="space-y-1">
            {deps.map((dep) => {
              const ok = dep.toLowerCase() === 'core' || enabledSet.has(dep.toLowerCase());
              return (
                <div
                  key={dep}
                  className={`flex items-center gap-1.5 text-[11px] ${ok ? 'text-emerald-600 font-medium' : 'text-amber-700 font-semibold'}`}
                >
                  {ok ? (
                    <CheckCircle2 className="w-3.5 h-3.5 shrink-0" />
                  ) : (
                    <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                  )}
                  <span className="font-mono truncate">依赖: {dep}</span>
                </div>
              );
            })}
            {conflicts.map((c) => {
              const hit = enabledSet.has(c.toLowerCase());
              return (
                <div
                  key={c}
                  className={`flex items-center gap-1.5 text-[11px] ${hit ? 'text-rose-500 font-semibold' : 'text-ink-muted'}`}
                >
                  <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                  <span className="font-mono truncate">互斥: {c}</span>
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* Declared Node Prototypes */}
      <div className="border-t border-line-subtle pt-3 space-y-2">
        <div className="text-[11px] font-bold text-ink-secondary">
          声明的节点原型 ({mod.nodes.length})
        </div>
        <div className="space-y-1.5">
          {mod.nodes.map((n) => (
            <div
              key={n.prototypeId}
              className="rounded-lg bg-surface-elevated/70 border border-line-subtle p-2 space-y-0.5"
            >
              <div className="flex items-center gap-1.5">
                <span
                  className="w-2 h-2 rounded-full shrink-0"
                  style={{ backgroundColor: n.accentColor }}
                />
                <span className="font-semibold text-ink-primary truncate">{n.displayName}</span>
              </div>
              <div className="flex items-center gap-1.5 text-[10px] text-ink-muted font-mono">
                <span>{n.extends.replace('Container', '')}</span>
                {n.scriptRelativePath && (
                  <>
                    <span>·</span>
                    <span className="inline-flex items-center gap-0.5 truncate">
                      <Terminal className="w-2.5 h-2.5" />
                      {n.scriptRelativePath}
                    </span>
                  </>
                )}
              </div>
            </div>
          ))}
        </div>
      </div>
    </aside>
  );
}
