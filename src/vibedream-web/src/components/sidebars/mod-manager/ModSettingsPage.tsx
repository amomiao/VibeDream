import type { ModManifest } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { Blocks, FolderOpen, RotateCcw, Save, Settings2 } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';

interface ModSettingsPageProps {
  mods: ModManifest[];
  selectedModId: string | null;
  onSelectModId: (modId: string) => void;
  onRevealDir: (modId: string) => void;
}

/**
 * 独立「模组设置」分页（位于「模组管理」与「整合包管理」之间）：
 * - 左侧为模组选择器（优先列出声明了 [[settings]] 的可配置模组，默认选中第一个模组）；
 * - 右侧为宽敞的独立全页本机配置编辑区，支持长路径编辑、优先定位已填路径的「浏览」、恢复默认与一键落盘。
 */
export function ModSettingsPage({
  mods,
  selectedModId,
  onSelectModId,
  onRevealDir,
}: ModSettingsPageProps) {
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const orderedMods = useMemo(() => {
    const nonCore = mods.filter((m) => !m.isCore);
    return [...nonCore].sort((a, b) => {
      const aHas = (a.settingsSchema?.length ?? 0) > 0 ? 1 : 0;
      const bHas = (b.settingsSchema?.length ?? 0) > 0 ? 1 : 0;
      if (aHas !== bHas) return bHas - aHas;
      return a.name.localeCompare(b.name, 'zh-CN');
    });
  }, [mods]);

  const activeMod = useMemo(() => {
    if (selectedModId) {
      const found = orderedMods.find((m) => m.modId.toLowerCase() === selectedModId.toLowerCase());
      if (found) return found;
    }
    return orderedMods[0] ?? null;
  }, [orderedMods, selectedModId]);

  const [configValues, setConfigValues] = useState<Record<string, string>>({});
  const [configPath, setConfigPath] = useState('');
  const [saving, setSaving] = useState(false);

  const schema = activeMod?.settingsSchema ?? [];

  useEffect(() => {
    if (!activeMod || (activeMod.settingsSchema?.length ?? 0) === 0) {
      setConfigValues({});
      setConfigPath('');
      return;
    }
    let cancelled = false;
    void invokeHost<{ configPath?: string; values?: Record<string, string> }>('mod.getConfig', {
      modId: activeMod.modId,
    })
      .then((res) => {
        if (cancelled) return;
        const defaults: Record<string, string> = {};
        for (const f of activeMod.settingsSchema ?? []) {
          defaults[f.key] = f.defaultValue ?? '';
        }
        setConfigValues({ ...defaults, ...(res?.values ?? {}) });
        setConfigPath(res?.configPath ?? '');
      })
      .catch(() => {
        if (cancelled) return;
        const defaults: Record<string, string> = {};
        for (const f of activeMod.settingsSchema ?? []) {
          defaults[f.key] = f.defaultValue ?? '';
        }
        setConfigValues(defaults);
      });
    return () => {
      cancelled = true;
    };
  }, [activeMod]);

  const handleSave = async () => {
    if (!activeMod) return;
    setSaving(true);
    try {
      const res = await invokeHost<{ configPath?: string }>('mod.saveConfig', {
        modId: activeMod.modId,
        values: configValues,
      });
      if (res?.configPath) setConfigPath(res.configPath);
      pushToast(`已保存模组「${activeMod.name}」的本机配置文件`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '保存模组配置失败', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleResetDefaults = () => {
    if (!activeMod) return;
    const defaults: Record<string, string> = {};
    for (const f of activeMod.settingsSchema ?? []) {
      defaults[f.key] = f.defaultValue ?? '';
    }
    setConfigValues(defaults);
    pushToast('已恢复默认值（点击「保存配置」生效）', 'info');
  };

  const handleBrowsePath = async (
    key: string,
    fieldType: string,
    label: string,
    defaultValue?: string,
  ) => {
    try {
      const currentPath = (configValues[key] ?? defaultValue ?? '').trim();
      const res = await invokeHost<{ path?: string | null }>(
        fieldType === 'dir' ? 'ws.pickFolder' : 'ws.pickFile',
        { title: `选择 ${label}`, initialPath: currentPath || undefined },
      );
      if (res?.path) {
        setConfigValues((prev) => ({ ...prev, [key]: res.path ?? '' }));
      }
    } catch {
      // ignore cancelled dialog
    }
  };

  if (orderedMods.length === 0) {
    return (
      <div className="flex-1 flex flex-col items-center justify-center text-ink-muted text-sm gap-2">
        <Settings2 className="w-8 h-8 opacity-40" />
        <span>当前未安装外部模组</span>
      </div>
    );
  }

  return (
    <div className="flex-1 min-h-0 flex overflow-hidden">
      {/* Left Mod Selector List */}
      <aside className="w-72 shrink-0 border-r border-line-subtle bg-surface-panel/45 p-3 flex flex-col gap-1.5 overflow-y-auto">
        <div className="px-2 py-1 text-[11px] font-bold text-ink-muted uppercase tracking-wider">
          选择模组 ({orderedMods.length})
        </div>
        {orderedMods.map((m) => {
          const active = activeMod?.modId === m.modId;
          const count = m.settingsSchema?.length ?? 0;
          const accent = m.nodes[0]?.accentColor ?? '#4F8CFF';
          return (
            <button
              key={m.modId}
              type="button"
              onClick={() => onSelectModId(m.modId)}
              className={`w-full text-left rounded-xl px-3 py-2.5 border transition-colors flex items-center gap-2.5 ${
                active
                  ? 'border-brand bg-brand/15 text-ink-primary'
                  : 'border-transparent hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary'
              }`}
            >
              <span
                className="w-8 h-8 rounded-lg flex items-center justify-center shrink-0 border border-white/10"
                style={{ backgroundColor: `${accent}22`, color: accent }}
              >
                <Blocks className="w-4 h-4" />
              </span>
              <div className="min-w-0 flex-1">
                <div className="font-semibold text-xs truncate">{m.name}</div>
                <div className="text-[10.5px] font-mono text-ink-muted truncate">
                  {m.modId} · {count > 0 ? `${count} 项配置` : '无本机配置'}
                </div>
              </div>
            </button>
          );
        })}
      </aside>

      {/* Right Spacious Mod Settings Form */}
      <div className="flex-1 min-w-0 flex flex-col overflow-hidden">
        {activeMod && (
          <>
            <div className="shrink-0 px-6 py-4 border-b border-line-subtle bg-surface-panel/35 flex items-center justify-between gap-3">
              <div className="min-w-0">
                <div className="flex items-center gap-2">
                  <Settings2 className="w-4 h-4 text-brand shrink-0" />
                  <h3 className="font-bold text-base text-ink-primary truncate">
                    {activeMod.name}
                  </h3>
                  <span className="px-2 py-0.5 rounded-full bg-surface-elevated border border-line-subtle font-mono text-[11px] text-ink-muted">
                    v{activeMod.version}
                  </span>
                </div>
                <p className="text-xs text-ink-secondary mt-1 truncate">
                  {activeMod.description || '配置随本机环境变化的解释器、模型目录、服务端点与密钥'}
                </p>
              </div>

              <div className="flex items-center gap-2 shrink-0">
                <button
                  type="button"
                  onClick={() => onRevealDir(activeMod.modId)}
                  className="inline-flex items-center gap-1.5 rounded-xl bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 text-xs text-ink-primary"
                >
                  <FolderOpen className="w-3.5 h-3.5" />
                  打开模组目录
                </button>
                {schema.length > 0 && (
                  <>
                    <button
                      type="button"
                      onClick={handleResetDefaults}
                      className="inline-flex items-center gap-1.5 rounded-xl bg-surface-elevated border border-line-subtle hover:border-brand px-3 py-1.5 text-xs text-ink-secondary hover:text-ink-primary"
                    >
                      <RotateCcw className="w-3.5 h-3.5" />
                      恢复默认
                    </button>
                    <button
                      type="button"
                      disabled={saving}
                      onClick={() => void handleSave()}
                      className="inline-flex items-center gap-1.5 rounded-xl bg-brand hover:bg-brand-hover text-white px-4 py-1.5 text-xs font-semibold disabled:opacity-50"
                    >
                      <Save className="w-3.5 h-3.5" />
                      {saving ? '保存中...' : '保存配置'}
                    </button>
                  </>
                )}
              </div>
            </div>

            <div className="flex-1 min-h-0 overflow-y-auto p-6">
              {schema.length === 0 ? (
                <div className="h-full flex flex-col items-center justify-center text-ink-muted text-sm gap-2">
                  <Settings2 className="w-8 h-8 opacity-35" />
                  <div>该模组未在 mod.toml 中声明 [[settings]] 本机配置项</div>
                </div>
              ) : (
                <div className="max-w-3xl space-y-5">
                  {schema.map((field) => {
                    const val = configValues[field.key] ?? field.defaultValue ?? '';
                    const isPath = field.fieldType === 'file' || field.fieldType === 'dir';
                    const isBool = field.fieldType === 'boolean';
                    return (
                      <div
                        key={field.key}
                        className="rounded-xl bg-surface-elevated/60 border border-line-subtle p-4 space-y-2"
                      >
                        <div className="flex items-center justify-between gap-2">
                          <div className="flex items-center gap-2 min-w-0">
                            <span className="font-semibold text-sm text-ink-primary">
                              {field.label}
                            </span>
                            <span className="px-1.5 py-0.5 rounded bg-surface-panel border border-line-subtle font-mono text-[10px] text-ink-muted">
                              {field.fieldType}
                            </span>
                          </div>
                          {field.envVar && (
                            <span className="font-mono text-[11px] px-2 py-0.5 rounded bg-brand/15 text-brand shrink-0">
                              {field.envVar}
                            </span>
                          )}
                        </div>

                        {isBool ? (
                          <button
                            type="button"
                            onClick={() =>
                              setConfigValues((prev) => ({
                                ...prev,
                                [field.key]: val.toLowerCase() === 'true' ? 'false' : 'true',
                              }))
                            }
                            className={`h-8 px-3 rounded-lg text-xs font-semibold border transition-colors ${
                              val.toLowerCase() === 'true'
                                ? 'border-brand bg-brand text-white'
                                : 'border-line-strong bg-surface-panel text-ink-secondary'
                            }`}
                          >
                            {val.toLowerCase() === 'true' ? '已开启 (true)' : '已关闭 (false)'}
                          </button>
                        ) : (
                          <div className="flex items-center gap-2">
                            <input
                              type={field.fieldType === 'secret' ? 'password' : 'text'}
                              value={val}
                              placeholder={field.placeholder || field.defaultValue || '未设置'}
                              onChange={(e) =>
                                setConfigValues((prev) => ({
                                  ...prev,
                                  [field.key]: e.target.value,
                                }))
                              }
                              className="flex-1 min-w-0 rounded-lg bg-surface-panel border border-line-subtle px-3 py-2 font-mono text-xs text-ink-primary outline-none focus:border-brand"
                            />
                            {isPath && (
                              <button
                                type="button"
                                onClick={() =>
                                  void handleBrowsePath(
                                    field.key,
                                    field.fieldType,
                                    field.label,
                                    field.defaultValue,
                                  )
                                }
                                className="px-3.5 py-2 rounded-lg bg-surface-panel border border-line-subtle hover:border-brand text-xs font-medium text-ink-primary shrink-0"
                              >
                                浏览...
                              </button>
                            )}
                          </div>
                        )}

                        {field.description && (
                          <p className="text-xs text-ink-muted leading-relaxed">
                            {field.description}
                          </p>
                        )}
                      </div>
                    );
                  })}

                  {configPath && (
                    <div className="rounded-xl bg-surface-panel/60 border border-line-subtle px-4 py-2.5 text-[11px] font-mono text-ink-muted break-all">
                      本机配置落盘路径：{configPath}
                    </div>
                  )}
                </div>
              )}
            </div>
          </>
        )}
      </div>
    </div>
  );
}
