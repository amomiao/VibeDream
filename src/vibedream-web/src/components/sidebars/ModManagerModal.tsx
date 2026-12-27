import type { ModLoadIssue, ModManifest, TemplatePackManifest } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { ModBatchBar } from '@/components/sidebars/mod-manager/ModBatchBar';
import { ModDetailDrawer } from '@/components/sidebars/mod-manager/ModDetailDrawer';
import { ModRowItem } from '@/components/sidebars/mod-manager/ModRowItem';
import { ModSettingsPage } from '@/components/sidebars/mod-manager/ModSettingsPage';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  AlertTriangle,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  FolderOpen,
  Layers,
  Package,
  Plus,
  RefreshCw,
  Search,
  Settings2,
  Upload,
  X,
} from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';

const DEFAULT_ENABLED_MODS: string[] = ['core'];
const EMPTY_ISSUES: ModLoadIssue[] = [];
const FINITE_TEMPLATE_TAGS = [
  '基础',
  '技术栈',
  '模组开发',
  '配置工程',
  '游戏开发',
  'AI多媒体',
] as const;

function resolveTemplateOwner(tpl: TemplatePackManifest): { id: string; name: string } {
  const rawId = tpl.ownerModId?.trim();
  const reqNonCore = tpl.requiredMods.find((m) => m && m.toLowerCase() !== 'core');
  const id = rawId || reqNonCore || 'core';
  if (id.toLowerCase() === 'core') {
    return { id: 'core', name: tpl.ownerModName?.trim() || '内置基础与技术栈' };
  }
  return { id, name: tpl.ownerModName?.trim() || id };
}

function resolveTemplateTags(tpl: TemplatePackManifest): string[] {
  if (tpl.tags && tpl.tags.length > 0) return tpl.tags;
  const hay = `${tpl.ownerModId ?? ''} ${tpl.category} ${tpl.templateId} ${tpl.name}`.toLowerCase();
  if (hay.includes('config-studio') || hay.includes('配置')) return ['配置工程'];
  if (hay.includes('game-dev') || hay.includes('游戏')) return ['游戏开发'];
  if (hay.includes('video-gen') || hay.includes('多媒体') || hay.includes('视频')) {
    return ['AI多媒体'];
  }
  if (hay.includes('mod-authoring') || hay.includes('模组开发')) return ['模组开发'];
  if (hay.includes('stack-') || hay.includes('技术栈')) return ['技术栈'];
  return ['基础'];
}

type StatusFilter = 'all' | 'enabled' | 'disabled' | 'core' | 'error';
type SortKey = 'name' | 'status' | 'nodeCount' | 'modified';

export function ModManagerModal() {
  const open = useWorkspaceUiStore((s) => s.modManagerOpen);
  const initialTab = useWorkspaceUiStore((s) => s.modManagerInitialTab);
  const initialFocusModId = useWorkspaceUiStore((s) => s.modManagerFocusModId);
  const close = useWorkspaceUiStore((s) => s.closeModManager);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const allMods = useGraphCanvasStore((s) => s.allMods);
  const allTemplates = useGraphCanvasStore((s) => s.allTemplates);
  const modLoadIssues = useGraphCanvasStore((s) => s.modLoadIssues ?? EMPTY_ISSUES);
  const enabledMods = useGraphCanvasStore((s) => s.manifest?.enabledMods ?? DEFAULT_ENABLED_MODS);
  const toggleModEnabled = useGraphCanvasStore((s) => s.toggleModEnabled);
  const batchToggleModsEnabled = useGraphCanvasStore((s) => s.batchToggleModsEnabled);
  const reloadMods = useGraphCanvasStore((s) => s.reloadMods);
  const mountTemplateCanvas = useGraphCanvasStore((s) => s.mountTemplateCanvas);
  const createWorkspace = useGraphCanvasStore((s) => s.createWorkspace);

  const [tab, setTab] = useState<'mods' | 'settings' | 'templates'>(initialTab);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('all');
  const [tplTagFilter, setTplTagFilter] = useState<string>('all');
  const [collapsedTemplateGroups, setCollapsedTemplateGroups] = useState<Set<string>>(
    () => new Set(),
  );
  const [sortBy, setSortBy] = useState<SortKey>('status');
  const [selectedIds, setSelectedIds] = useState<Set<string>>(() => new Set());
  const [focusedModId, setFocusedModId] = useState<string | null>(null);
  const [settingsModId, setSettingsModId] = useState<string | null>(null);
  const [focusedTemplateId, setFocusedTemplateId] = useState<string | null>(null);

  // 排序快照：仅在打开弹窗或手动刷新时捕获，切换单个模组启用态时不跳动列表顺序
  const [sortSnapshotEnabled, setSortSnapshotEnabled] = useState<Set<string>>(
    () => new Set(['core']),
  );

  useEffect(() => {
    if (open) {
      setTab(initialTab);
      setSettingsModId(initialFocusModId);
      setSelectedIds(new Set());
      const currentEnabled = useGraphCanvasStore.getState().manifest?.enabledMods ?? ['core'];
      setSortSnapshotEnabled(new Set(['core', ...currentEnabled.map((id) => id.toLowerCase())]));
    }
  }, [open, initialTab, initialFocusModId]);

  const enabledSet = useMemo(
    () => new Set(['core', ...enabledMods.map((id) => id.toLowerCase())]),
    [enabledMods],
  );
  const installedSet = useMemo(() => new Set(allMods.map((m) => m.modId.toLowerCase())), [allMods]);

  const q = search.trim().toLowerCase();

  const filteredMods = useMemo(() => {
    const list = allMods.filter((m) => {
      const isEn = m.isCore || enabledSet.has(m.modId.toLowerCase());
      if (statusFilter === 'enabled' && !isEn) return false;
      if (statusFilter === 'disabled' && isEn) return false;
      if (statusFilter === 'core' && !m.isCore) return false;
      if (statusFilter === 'error') {
        const missingDep = (m.dependencies ?? []).some((d) => !enabledSet.has(d.toLowerCase()));
        const hitConflict = (m.conflictsWith ?? []).some((c) => enabledSet.has(c.toLowerCase()));
        if (!missingDep && !hitConflict) return false;
      }
      if (!q) return true;
      return (
        m.name.toLowerCase().includes(q) ||
        m.modId.toLowerCase().includes(q) ||
        m.description.toLowerCase().includes(q) ||
        m.tags.some((t) => t.toLowerCase().includes(q)) ||
        m.nodes.some((n) => n.displayName.toLowerCase().includes(q))
      );
    });

    return [...list].sort((a, b) => {
      if (sortBy === 'nodeCount') return b.nodes.length - a.nodes.length;
      if (sortBy === 'modified') return (b.lastModifiedAtMs ?? 0) - (a.lastModifiedAtMs ?? 0);
      if (sortBy === 'status') {
        const score = (m: ModManifest) =>
          m.isCore ? 2 : sortSnapshotEnabled.has(m.modId.toLowerCase()) ? 1 : 0;
        const diff = score(b) - score(a);
        if (diff !== 0) return diff;
      }
      return a.name.localeCompare(b.name, 'zh-CN');
    });
  }, [allMods, enabledSet, q, sortBy, sortSnapshotEnabled, statusFilter]);

  const filteredTemplates = useMemo(() => {
    const list = allTemplates.filter((tpl) => {
      const tags = resolveTemplateTags(tpl);
      if (tplTagFilter !== 'all' && !tags.includes(tplTagFilter)) return false;
      if (!q) return true;
      const owner = resolveTemplateOwner(tpl);
      return (
        tpl.name.toLowerCase().includes(q) ||
        tpl.templateId.toLowerCase().includes(q) ||
        tpl.category.toLowerCase().includes(q) ||
        tpl.description.toLowerCase().includes(q) ||
        owner.name.toLowerCase().includes(q) ||
        owner.id.toLowerCase().includes(q) ||
        tags.some((t) => t.toLowerCase().includes(q))
      );
    });
    return [...list].sort((a, b) => {
      if (sortBy === 'nodeCount') return b.seedNodes.length - a.seedNodes.length;
      return a.name.localeCompare(b.name, 'zh-CN');
    });
  }, [allTemplates, tplTagFilter, q, sortBy]);

  const groupedTemplates = useMemo(() => {
    const map = new Map<
      string,
      { modId: string; modName: string; items: TemplatePackManifest[] }
    >();
    for (const tpl of filteredTemplates) {
      const owner = resolveTemplateOwner(tpl);
      const matchedMod = allMods.find((m) => m.modId.toLowerCase() === owner.id.toLowerCase());
      const displayName = owner.id === 'core' ? owner.name : (matchedMod?.name ?? owner.name);
      const existing = map.get(owner.id);
      if (existing) {
        existing.items.push(tpl);
      } else {
        map.set(owner.id, { modId: owner.id, modName: displayName, items: [tpl] });
      }
    }
    return Array.from(map.values()).sort((a, b) => {
      if (a.modId === 'core' && b.modId !== 'core') return -1;
      if (a.modId !== 'core' && b.modId === 'core') return 1;
      return a.modName.localeCompare(b.modName, 'zh-CN');
    });
  }, [filteredTemplates, allMods]);

  const toggleTemplateGroup = (modId: string) => {
    setCollapsedTemplateGroups((prev) => {
      const next = new Set(prev);
      if (next.has(modId)) next.delete(modId);
      else next.add(modId);
      return next;
    });
  };

  if (!open) return null;

  const selectableIds = filteredMods.filter((m) => !m.isCore).map((m) => m.modId);
  const focusedMod = allMods.find((m) => m.modId === focusedModId) ?? filteredMods[0] ?? null;
  const focusedTemplate: TemplatePackManifest | null =
    allTemplates.find((t) => t.templateId === focusedTemplateId) ?? filteredTemplates[0] ?? null;

  const handleToggleCheck = (modId: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(modId)) next.delete(modId);
      else next.add(modId);
      return next;
    });
  };

  const handleRevealDir = (modId?: string) => {
    void invokeHost('mod.revealDir', modId ? { modId } : {});
  };

  const handleCopyId = async (modId: string) => {
    try {
      await navigator.clipboard.writeText(modId);
      pushToast(`已复制模组 ID: ${modId}`, 'success');
    } catch {
      pushToast(`模组 ID: ${modId}`, 'info');
    }
  };

  const handleInstallModZip = async () => {
    try {
      const res = await invokeHost<{
        cancelled?: boolean;
        installedMods?: string[];
        installedTemplates?: string[];
      }>('mod.installZip', {});
      if (res?.cancelled) return;
      await reloadMods();
      const modsTxt = res?.installedMods?.length ? `模组: ${res.installedMods.join(', ')}` : '';
      const tplTxt = res?.installedTemplates?.length
        ? `模板: ${res.installedTemplates.length} 个`
        : '';
      const summary = [modsTxt, tplTxt].filter(Boolean).join('；') || '已完成导入';
      pushToast(`已导入 .zip 模组包（${summary}）`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '导入 .zip 模组包失败', 'error');
    }
  };

  const handleMountTemplate = async (tpl: TemplatePackManifest) => {
    const missing = tpl.requiredMods.filter(
      (mid) => mid.toLowerCase() !== 'core' && !installedSet.has(mid.toLowerCase()),
    );
    try {
      await mountTemplateCanvas(tpl.templateId, tpl.name);
      close();
      pushToast(
        missing.length > 0
          ? `已在顶级画布下挂载「${tpl.name}」（注意：缺少模组 ${missing.join(', ')}）`
          : `已在顶级画布下挂载整合包画布「${tpl.name}」`,
        missing.length > 0 ? 'info' : 'success',
      );
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '挂载整合包画布失败', 'error');
    }
  };

  const handleCreateFromTemplate = async (tpl: TemplatePackManifest) => {
    const missing = tpl.requiredMods.filter(
      (mid) => mid.toLowerCase() !== 'core' && !installedSet.has(mid.toLowerCase()),
    );
    await createWorkspace(tpl.name, tpl.templateId);
    close();
    pushToast(
      missing.length > 0
        ? `已创建工作区（注意：缺少模组 ${missing.join(', ')}）`
        : `已从模板整合包「${tpl.name}」创建新工作区`,
      missing.length > 0 ? 'info' : 'success',
    );
  };

  return (
    <div
      onWheel={(e) => e.stopPropagation()}
      className="fixed inset-0 z-[1050] bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
      onClick={close}
    >
      <div
        className="vd-glass-strong vd-ui-scaled w-[94vw] max-w-[1380px] h-[86vh] min-h-[680px] rounded-2xl flex flex-col overflow-hidden"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Top Toolbar (Unified for Mods & Template Packs) */}
        <div className="h-14 shrink-0 border-b border-line-subtle px-4 flex items-center justify-between gap-3">
          <div className="flex rounded-xl bg-surface-elevated p-0.5 border border-line-subtle shrink-0">
            <button
              type="button"
              onClick={() => setTab('mods')}
              className={`inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 font-semibold transition-colors ${
                tab === 'mods' ? 'bg-brand text-white' : 'text-ink-secondary hover:text-ink-primary'
              }`}
            >
              <Package className="w-3.5 h-3.5" />
              模组管理 ({allMods.length})
              {modLoadIssues.length > 0 && (
                <span className="ml-0.5 px-1.5 py-0.5 rounded-full bg-amber-700 text-white font-semibold text-[10px]">
                  {modLoadIssues.length}
                </span>
              )}
            </button>
            <button
              type="button"
              onClick={() => {
                setSettingsModId(null);
                setTab('settings');
              }}
              className={`inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 font-semibold transition-colors ${
                tab === 'settings'
                  ? 'bg-brand text-white'
                  : 'text-ink-secondary hover:text-ink-primary'
              }`}
            >
              <Settings2 className="w-3.5 h-3.5" />
              模组设置
            </button>
            <button
              type="button"
              onClick={() => setTab('templates')}
              className={`inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 font-semibold transition-colors ${
                tab === 'templates'
                  ? 'bg-brand text-white'
                  : 'text-ink-secondary hover:text-ink-primary'
              }`}
            >
              <Layers className="w-3.5 h-3.5" />
              整合包管理 ({allTemplates.length})
            </button>
          </div>

          <div className="flex items-center gap-2 min-w-0">
            <div className="relative w-52">
              <Search className="w-3.5 h-3.5 text-ink-muted absolute left-2.5 top-1/2 -translate-y-1/2" />
              <input
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="搜索名称/ID/节点/标签..."
                className="w-full rounded-xl bg-surface-elevated border border-line-subtle pl-8 pr-3 py-1.5 text-ink-primary outline-none focus:border-brand"
              />
            </div>
            <button
              type="button"
              title="从 .zip 压缩包导入安装模组与配套整合包"
              onClick={() => void handleInstallModZip()}
              className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-xl bg-brand/15 hover:bg-brand text-brand hover:text-white border border-brand/30 font-semibold transition-colors shrink-0"
            >
              <Upload className="w-3.5 h-3.5" />
              <span>导入 .zip</span>
            </button>
            <button
              type="button"
              title="打开本地 mods/ 文件夹"
              onClick={() => handleRevealDir()}
              className="p-2 rounded-xl bg-surface-elevated border border-line-subtle text-ink-secondary hover:text-ink-primary hover:border-brand"
            >
              <FolderOpen className="w-3.5 h-3.5" />
            </button>
            <button
              type="button"
              title="重新扫描本地目录并刷新排序"
              onClick={async () => {
                await reloadMods();
                const currentEnabled = useGraphCanvasStore.getState().manifest?.enabledMods ?? [
                  'core',
                ];
                setSortSnapshotEnabled(
                  new Set(['core', ...currentEnabled.map((id) => id.toLowerCase())]),
                );
                pushToast('已重新扫描本地模组与整合包目录', 'success');
              }}
              className="p-2 rounded-xl bg-surface-elevated border border-line-subtle text-ink-secondary hover:text-ink-primary hover:border-brand"
            >
              <RefreshCw className="w-3.5 h-3.5" />
            </button>
            <button
              type="button"
              onClick={close}
              className="p-1.5 rounded-lg text-ink-muted hover:text-ink-primary"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        {/* Body: Shared Split Layout (Compact Row List + Right Detail Drawer) */}
        {tab === 'mods' ? (
          <div className="flex-1 min-h-0 flex overflow-hidden">
            <div className="flex-1 min-w-0 flex flex-col p-4 gap-2.5 overflow-hidden">
              <div className="flex items-center justify-between gap-2 flex-wrap shrink-0">
                <div className="flex items-center gap-1 flex-wrap">
                  {(
                    [
                      ['all', '全部'],
                      ['enabled', '已启用'],
                      ['disabled', '未启用'],
                      ['core', '核心'],
                      ['error', `异常 (${modLoadIssues.length})`],
                    ] as Array<[StatusFilter, string]>
                  ).map(([key, label]) => (
                    <button
                      key={key}
                      type="button"
                      onClick={() => setStatusFilter(key)}
                      className={`px-2.5 py-1 rounded-full font-medium transition-colors ${
                        statusFilter === key
                          ? 'bg-brand text-white'
                          : 'bg-surface-elevated text-ink-secondary hover:text-ink-primary border border-line-subtle'
                      }`}
                    >
                      {label}
                    </button>
                  ))}
                </div>

                <select
                  value={sortBy}
                  onChange={(e) => setSortBy(e.target.value as SortKey)}
                  aria-label="排序方式"
                  className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1 text-ink-primary outline-none focus:border-brand"
                >
                  <option value="status">排序: 启用状态</option>
                  <option value="name">排序: 名称</option>
                  <option value="nodeCount">排序: 节点数量</option>
                  <option value="modified">排序: 最近修改</option>
                </select>
              </div>

              <ModBatchBar
                selectableCount={selectableIds.length}
                selectedCount={selectedIds.size}
                onSelectAll={() => setSelectedIds(new Set(selectableIds))}
                onInvertSelection={() =>
                  setSelectedIds((prev) => {
                    const next = new Set<string>();
                    for (const id of selectableIds) {
                      if (!prev.has(id)) next.add(id);
                    }
                    return next;
                  })
                }
                onClearSelection={() => setSelectedIds(new Set())}
                onBatchEnable={async () => {
                  const ids = Array.from(selectedIds);
                  await batchToggleModsEnabled(ids, true);
                  pushToast(`已批量启用 ${ids.length} 个模组`, 'success');
                  setSelectedIds(new Set());
                }}
                onBatchDisable={async () => {
                  const ids = Array.from(selectedIds);
                  await batchToggleModsEnabled(ids, false);
                  pushToast(`已批量停用 ${ids.length} 个模组`, 'info');
                  setSelectedIds(new Set());
                }}
              />

              {modLoadIssues.length > 0 && (
                <div className="shrink-0 rounded-xl border border-amber-500/40 bg-amber-500/10 p-2.5 space-y-1 text-amber-200">
                  <div className="font-semibold flex items-center gap-1.5">
                    <AlertTriangle className="w-3.5 h-3.5 text-amber-400" />
                    检测到 {modLoadIssues.length} 项加载异常
                  </div>
                  <div className="max-h-16 overflow-y-auto space-y-0.5 font-mono text-amber-100/80">
                    {modLoadIssues.map((issue) => (
                      <div key={`${issue.path}_${issue.timestampMs}`} className="truncate">
                        [{issue.kind}] {issue.message} — {issue.path}
                      </div>
                    ))}
                  </div>
                </div>
              )}

              <div className="flex-1 min-h-0 overflow-y-auto space-y-1.5 pr-1">
                {filteredMods.length === 0 ? (
                  <div className="py-12 text-center text-ink-muted">
                    未找到匹配的模组，可切换筛选条件或打开 mods/ 目录添加。
                  </div>
                ) : (
                  filteredMods.map((mod) => {
                    const isEn = mod.isCore || enabledSet.has(mod.modId.toLowerCase());
                    const missingDeps = (mod.dependencies ?? []).filter(
                      (d) => !enabledSet.has(d.toLowerCase()),
                    );
                    const conflicts = (mod.conflictsWith ?? []).filter((c) =>
                      enabledSet.has(c.toLowerCase()),
                    );
                    return (
                      <ModRowItem
                        key={mod.modId}
                        mod={mod}
                        enabled={isEn}
                        checked={selectedIds.has(mod.modId)}
                        focused={focusedMod?.modId === mod.modId}
                        missingDeps={missingDeps}
                        conflicts={conflicts}
                        onToggleCheck={handleToggleCheck}
                        onFocus={setFocusedModId}
                        onToggleEnabled={async (target, next) => {
                          await toggleModEnabled(target.modId, next);
                          pushToast(
                            next
                              ? `已启用模组「${target.name}」，解锁 ${target.nodes.length} 个节点`
                              : `已停用模组「${target.name}」`,
                            'success',
                          );
                        }}
                      />
                    );
                  })
                )}
              </div>
            </div>

            <ModDetailDrawer
              mod={focusedMod}
              enabled={
                focusedMod
                  ? focusedMod.isCore || enabledSet.has(focusedMod.modId.toLowerCase())
                  : false
              }
              enabledModIds={enabledMods}
              onCopyId={(id) => void handleCopyId(id)}
              onRevealDir={handleRevealDir}
              onOpenSettings={(modId) => {
                setSettingsModId(modId);
                setTab('settings');
              }}
            />
          </div>
        ) : tab === 'settings' ? (
          <ModSettingsPage
            mods={allMods}
            selectedModId={settingsModId}
            onSelectModId={setSettingsModId}
            onRevealDir={handleRevealDir}
          />
        ) : (
          /* Template Packs Page — Reuses the exact same PCL2 Compact Row List + Detail Drawer layout! */
          <div className="flex-1 min-h-0 flex overflow-hidden">
            <div className="flex-1 min-w-0 flex flex-col p-4 gap-2.5 overflow-hidden">
              <div className="flex items-center justify-between gap-2 flex-wrap shrink-0">
                <div className="flex items-center gap-1 flex-wrap">
                  <button
                    type="button"
                    onClick={() => setTplTagFilter('all')}
                    className={`px-2.5 py-1 rounded-full font-medium transition-colors ${
                      tplTagFilter === 'all'
                        ? 'bg-brand text-white'
                        : 'bg-surface-elevated text-ink-secondary hover:text-ink-primary border border-line-subtle'
                    }`}
                  >
                    全部
                  </button>
                  {FINITE_TEMPLATE_TAGS.map((tag) => (
                    <button
                      key={tag}
                      type="button"
                      onClick={() => setTplTagFilter(tag)}
                      className={`px-2.5 py-1 rounded-full font-medium transition-colors ${
                        tplTagFilter === tag
                          ? 'bg-brand text-white'
                          : 'bg-surface-elevated text-ink-secondary hover:text-ink-primary border border-line-subtle'
                      }`}
                    >
                      {tag}
                    </button>
                  ))}
                </div>

                <select
                  value={sortBy === 'nodeCount' ? 'nodeCount' : 'name'}
                  onChange={(e) => setSortBy(e.target.value as SortKey)}
                  aria-label="整合包排序"
                  className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1 text-ink-primary outline-none focus:border-brand"
                >
                  <option value="name">排序: 名称</option>
                  <option value="nodeCount">排序: 预设节点数</option>
                </select>
              </div>

              <div className="flex-1 min-h-0 overflow-y-auto space-y-2.5 pr-1">
                {groupedTemplates.length === 0 ? (
                  <div className="py-12 text-center text-ink-muted">未找到匹配的整合包</div>
                ) : (
                  groupedTemplates.map((group) => {
                    const isCollapsed = collapsedTemplateGroups.has(group.modId);
                    return (
                      <section
                        key={group.modId}
                        className="rounded-xl border border-line-subtle bg-surface-panel/45 overflow-hidden"
                      >
                        <button
                          type="button"
                          onClick={() => toggleTemplateGroup(group.modId)}
                          className="w-full px-3 py-2 flex items-center justify-between gap-2 bg-surface-elevated/80 hover:bg-surface-elevated border-b border-line-subtle/70 text-left transition-colors"
                        >
                          <div className="flex items-center gap-2 min-w-0">
                            {isCollapsed ? (
                              <ChevronRight className="w-3.5 h-3.5 text-ink-muted shrink-0" />
                            ) : (
                              <ChevronDown className="w-3.5 h-3.5 text-brand shrink-0" />
                            )}
                            <Package className="w-3.5 h-3.5 text-brand shrink-0" />
                            <span className="font-bold text-ink-primary truncate">
                              {group.modName}
                            </span>
                            <span className="font-mono text-[10px] text-ink-muted truncate">
                              {group.modId}
                            </span>
                          </div>
                          <span className="px-2 py-0.5 rounded-full bg-surface-panel border border-line-subtle text-[10px] text-ink-secondary shrink-0">
                            {group.items.length} 张画布
                          </span>
                        </button>

                        {!isCollapsed && (
                          <div className="p-2 space-y-1.5">
                            {group.items.map((tpl) => {
                              const missing = tpl.requiredMods.filter(
                                (mid) =>
                                  mid.toLowerCase() !== 'core' &&
                                  !installedSet.has(mid.toLowerCase()),
                              );
                              const isFocused = focusedTemplate?.templateId === tpl.templateId;
                              const tags = resolveTemplateTags(tpl);
                              return (
                                <div
                                  key={tpl.templateId}
                                  onClick={() => setFocusedTemplateId(tpl.templateId)}
                                  className={`flex items-center gap-3 rounded-xl border px-3 py-2 cursor-pointer transition-colors ${
                                    isFocused
                                      ? 'border-brand bg-brand/10'
                                      : 'border-line-subtle bg-surface-elevated/60 hover:border-brand/50'
                                  }`}
                                >
                                  <div className="w-8 h-8 rounded-lg bg-brand/15 text-brand flex items-center justify-center shrink-0 border border-brand/20">
                                    <Layers className="w-4 h-4" />
                                  </div>

                                  <div className="flex-1 min-w-0">
                                    <div className="flex items-center gap-1.5 flex-wrap">
                                      <span className="font-bold text-ink-primary truncate">
                                        {tpl.name}
                                      </span>
                                      {tags.map((tag) => (
                                        <span
                                          key={tag}
                                          className="px-1.5 py-0.2 rounded bg-surface-panel border border-line-subtle text-ink-muted text-[10px]"
                                        >
                                          {tag}
                                        </span>
                                      ))}
                                      {missing.length > 0 && (
                                        <span className="inline-flex items-center gap-0.5 px-1.5 py-0.2 rounded-full bg-amber-500/20 text-amber-300 text-[10px] font-semibold">
                                          <AlertTriangle className="w-2.5 h-2.5" />缺{' '}
                                          {missing.length} 个模组
                                        </span>
                                      )}
                                    </div>
                                    <div className="flex items-center gap-2 text-ink-muted mt-0.5 truncate">
                                      <span>{tpl.seedNodes.length} 个预设节点</span>
                                      <span>·</span>
                                      <span>依赖 {tpl.requiredMods.length} 个模组</span>
                                      <span>·</span>
                                      <span className="truncate">{tpl.description}</span>
                                    </div>
                                  </div>

                                  <button
                                    type="button"
                                    onClick={(e) => {
                                      e.stopPropagation();
                                      void handleMountTemplate(tpl);
                                    }}
                                    className="shrink-0 inline-flex items-center gap-1 rounded-lg bg-brand hover:bg-brand-hover px-3 py-1.5 text-white font-semibold"
                                  >
                                    <Plus className="w-3.5 h-3.5" />
                                    挂载画布
                                  </button>
                                </div>
                              );
                            })}
                          </div>
                        )}
                      </section>
                    );
                  })
                )}
              </div>
            </div>

            {/* Right Detail Drawer for Template Pack (matching ModDetailDrawer) */}
            <aside className="hidden md:flex w-72 shrink-0 border-l border-line-subtle bg-surface-panel/50 p-4 flex-col gap-4 overflow-y-auto">
              {focusedTemplate ? (
                <>
                  <div className="space-y-2">
                    <div className="flex items-start gap-2.5">
                      <div className="w-10 h-10 rounded-xl bg-brand/15 text-brand flex items-center justify-center shrink-0 border border-brand/20">
                        <Layers className="w-5 h-5" />
                      </div>
                      <div className="min-w-0 flex-1">
                        <div className="font-bold text-ink-primary leading-snug">
                          {focusedTemplate.name}
                        </div>
                        <div className="font-mono text-ink-muted mt-0.5 text-[10px]">
                          {focusedTemplate.templateId} ·{' '}
                          {resolveTemplateOwner(focusedTemplate).name}
                        </div>
                        <div className="flex items-center gap-1 flex-wrap mt-1">
                          {resolveTemplateTags(focusedTemplate).map((tag) => (
                            <span
                              key={tag}
                              className="px-1.5 py-0.2 rounded bg-surface-elevated border border-line-subtle text-ink-muted text-[10px]"
                            >
                              {tag}
                            </span>
                          ))}
                        </div>
                      </div>
                    </div>

                    <p className="text-ink-secondary leading-relaxed">
                      {focusedTemplate.description}
                    </p>

                    <button
                      type="button"
                      onClick={() => void handleMountTemplate(focusedTemplate)}
                      className="w-full inline-flex items-center justify-center gap-1.5 rounded-lg bg-brand hover:bg-brand-hover py-2 font-semibold text-white"
                    >
                      <Plus className="w-3.5 h-3.5" />
                      挂载到顶级画布下
                    </button>
                    <button
                      type="button"
                      onClick={() => void handleCreateFromTemplate(focusedTemplate)}
                      className="w-full inline-flex items-center justify-center gap-1.5 rounded-lg bg-surface-elevated hover:border-brand border border-line-subtle py-1.5 font-medium text-ink-secondary hover:text-ink-primary transition-colors"
                    >
                      另建独立项目
                    </button>
                  </div>

                  <div className="border-t border-line-subtle pt-3 space-y-1.5">
                    <div className="font-bold text-ink-secondary">所需模组</div>
                    <div className="space-y-1">
                      {focusedTemplate.requiredMods.map((mid) => {
                        const ok =
                          mid.toLowerCase() === 'core' || installedSet.has(mid.toLowerCase());
                        return (
                          <div
                            key={mid}
                            className={`flex items-center gap-1.5 ${ok ? 'text-emerald-400' : 'text-amber-300'}`}
                          >
                            {ok ? (
                              <CheckCircle2 className="w-3.5 h-3.5 shrink-0" />
                            ) : (
                              <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                            )}
                            <span className="font-mono truncate">{mid}</span>
                          </div>
                        );
                      })}
                    </div>
                  </div>

                  <div className="border-t border-line-subtle pt-3 space-y-2">
                    <div className="font-bold text-ink-secondary">
                      内置初始节点 ({focusedTemplate.seedNodes.length})
                    </div>
                    {focusedTemplate.seedNodes.length === 0 ? (
                      <div className="text-ink-muted">空白画布</div>
                    ) : (
                      <div className="space-y-1">
                        {focusedTemplate.seedNodes.map((n) => (
                          <div
                            key={n.refKey}
                            className="rounded-lg bg-surface-elevated border border-line-subtle px-2.5 py-1.5"
                          >
                            <div className="font-semibold text-ink-primary truncate">{n.title}</div>
                            <div className="font-mono text-ink-muted text-[10px] truncate">
                              {n.prototypeId}
                            </div>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                </>
              ) : (
                <div className="flex-1 flex items-center justify-center text-ink-muted text-center">
                  点击左侧整合包查看详情
                </div>
              )}
            </aside>
          </div>
        )}

        {/* Bottom Status Bar */}
        <div className="h-8 shrink-0 border-t border-line-subtle bg-surface-panel/40 px-4 flex items-center justify-between text-ink-muted">
          <span>项目级隔离生效：切换模组仅影响当前工作区，排序将于下次打开时刷新。</span>
          <span className="font-mono">
            已启用 {enabledSet.size} / {allMods.length}
          </span>
        </div>
      </div>
    </div>
  );
}
