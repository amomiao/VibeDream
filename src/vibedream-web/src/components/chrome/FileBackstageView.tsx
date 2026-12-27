import type { RecentProjectEntry, ThemeAppearance, WorkspacePayload } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { type DpiScales, useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  ArrowLeft,
  Download,
  FolderOpen,
  FolderSync,
  Package,
  PlusCircle,
  RotateCcw,
  Search,
  Settings,
  SlidersHorizontal,
  Star,
  Trash2,
  Upload,
} from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';

const THEME_OPTIONS: Array<{ id: ThemeAppearance; label: string; swatch: string }> = [
  { id: 'dark', label: '深色', swatch: '#1A1A1A' },
  { id: 'light', label: '浅色', swatch: '#F5F5F5' },
  { id: 'sepia', label: '纸色', swatch: '#EFECE6' },
  { id: 'eyecare', label: '护眼绿', swatch: '#DCEAD9' },
];

export function FileBackstageView() {
  const open = useWorkspaceUiStore((s) => s.fileBackstageOpen);
  const setOpen = useWorkspaceUiStore((s) => s.setFileBackstageOpen);
  const theme = useWorkspaceUiStore((s) => s.theme);
  const setTheme = useWorkspaceUiStore((s) => s.setTheme);
  const dpi = useWorkspaceUiStore((s) => s.dpi);
  const setDpiScale = useWorkspaceUiStore((s) => s.setDpiScale);
  const applyDpiPreset = useWorkspaceUiStore((s) => s.applyDpiPreset);
  const resetDpi = useWorkspaceUiStore((s) => s.resetDpi);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const manifest = useGraphCanvasStore((s) => s.manifest);
  const workspaceRoot = useGraphCanvasStore((s) => s.workspaceRoot);
  const projectFilePath = useGraphCanvasStore((s) => s.projectFilePath);
  const dataRootDir = useGraphCanvasStore((s) => s.dataRootDir);
  const defaultWorkspacesDir = useGraphCanvasStore((s) => s.defaultWorkspacesDir);
  const recentProjects = useGraphCanvasStore((s) => s.recentProjects);
  const allTemplates = useGraphCanvasStore((s) => s.allTemplates);
  const createWorkspace = useGraphCanvasStore((s) => s.createWorkspace);
  const openWorkspace = useGraphCanvasStore((s) => s.openWorkspace);
  const applyWorkspacePayload = useGraphCanvasStore((s) => s.applyWorkspacePayload);
  const setRecentProjects = useGraphCanvasStore((s) => s.setRecentProjects);
  const setDataRootDirs = useGraphCanvasStore((s) => s.setDataRootDirs);

  const [tab, setTab] = useState<'home' | 'transfer' | 'display' | 'settings'>('home');
  const [recentQuery, setRecentQuery] = useState('');
  const [recentFilter, setRecentFilter] = useState<'all' | 'starred'>('all');
  const [recentSort, setRecentSort] = useState<'recent' | 'name'>('recent');

  // New Workspace form aligned to MDSet Studio (folder + *.vibedream association file)
  const [createOpen, setCreateOpen] = useState(false);
  const [newTitle, setNewTitle] = useState('');
  const [newParentDir, setNewParentDir] = useState('');
  const [selectedTemplate, setSelectedTemplate] = useState('blank');

  useEffect(() => {
    if (!open) return;
    setNewParentDir(defaultWorkspacesDir || '');
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, setOpen, defaultWorkspacesDir]);

  const sortedRecent = useMemo(() => {
    const q = recentQuery.trim().toLowerCase();
    const list = recentProjects.filter((r) => {
      if (recentFilter === 'starred' && !r.pinned) return false;
      if (!q) return true;
      return r.title.toLowerCase().includes(q) || r.rootDir.toLowerCase().includes(q);
    });
    return [...list].sort((a, b) => {
      if (recentSort === 'name') {
        return a.title.localeCompare(b.title, 'zh-CN');
      }
      if (a.pinned !== b.pinned) return a.pinned ? -1 : 1;
      return b.lastOpenedAtMs - a.lastOpenedAtMs;
    });
  }, [recentProjects, recentQuery, recentFilter, recentSort]);

  if (!open) return null;

  const pinnedCount = recentProjects.filter((r) => r.pinned).length;

  const handlePickParentDir = async () => {
    const res = await invokeHost<{ path?: string | null }>('ws.pickFolder', {
      title: '选择新工作区存放目录',
    });
    if (res?.path) setNewParentDir(res.path);
  };

  const handleConfirmCreate = async () => {
    const title = newTitle.trim() || '新建工作台';
    try {
      await createWorkspace(title, selectedTemplate, newParentDir.trim() || undefined);
      setNewTitle('');
      setCreateOpen(false);
      setOpen(false);
      pushToast(`已创建工作区「${title}」`, 'success');
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '创建工作区失败', 'error');
    }
  };

  const handleExportZip = async () => {
    try {
      const res = await invokeHost<{ cancelled?: boolean; zipPath?: string }>('ws.exportZip');
      if (!res?.cancelled && res?.zipPath) {
        pushToast(`已导出归档: ${res.zipPath}`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '导出失败', 'error');
    }
  };

  const handleImportZip = async () => {
    try {
      const ws = await invokeHost<WorkspacePayload | null>('ws.importZip');
      if (ws) {
        applyWorkspacePayload(ws);
        setOpen(false);
        pushToast(`已导入工作区「${ws.manifest.title}」`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '导入失败', 'error');
    }
  };

  const handleSwitchDataRoot = async () => {
    try {
      const res = await invokeHost<{
        cancelled?: boolean;
        dataRootDir?: string;
        defaultWorkspacesDir?: string;
      }>('settings.switchDataRoot');
      if (!res?.cancelled && res?.dataRootDir) {
        setDataRootDirs(res.dataRootDir, res.defaultWorkspacesDir);
        pushToast(`数据根目录已更改为 ${res.dataRootDir}`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '切换失败', 'error');
    }
  };

  const handleResetDataRoot = async () => {
    try {
      const res = await invokeHost<{ dataRootDir?: string; defaultWorkspacesDir?: string }>(
        'settings.resetDataRoot',
      );
      if (res?.dataRootDir) {
        setDataRootDirs(res.dataRootDir, res.defaultWorkspacesDir);
        pushToast(`已恢复默认目录: ${res.dataRootDir}`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '重置失败', 'error');
    }
  };

  return (
    <div className="vd-ui-scaled fixed inset-0 z-[800] bg-surface-base flex overflow-hidden">
      {/* Left Backstage Nav (MDSet Studio Layout) */}
      <aside className="w-60 shrink-0 border-r border-line-subtle bg-surface-ribbon p-4 flex flex-col gap-1.5">
        <button
          type="button"
          onClick={() => setOpen(false)}
          className="mb-3 inline-flex items-center gap-2 rounded-lg px-3 py-2 font-semibold text-ink-primary hover:bg-surface-elevated"
        >
          <ArrowLeft className="w-4 h-4 text-brand" />
          返回编辑画布
        </button>

        {[
          { id: 'home' as const, label: '工作区与最近', icon: FolderOpen },
          { id: 'transfer' as const, label: '导入与导出', icon: Package },
          { id: 'display' as const, label: '显示与缩放', icon: SlidersHorizontal },
          { id: 'settings' as const, label: '工作区目录与设置', icon: Settings },
        ].map((item) => {
          const Icon = item.icon;
          return (
            <button
              key={item.id}
              type="button"
              onClick={() => setTab(item.id)}
              className={`inline-flex items-center gap-2.5 text-left rounded-lg px-3 py-2 font-medium transition-colors ${
                tab === item.id
                  ? 'bg-brand text-white'
                  : 'text-ink-secondary hover:bg-surface-elevated hover:text-ink-primary'
              }`}
            >
              <Icon className="w-4 h-4 shrink-0" />
              <span>{item.label}</span>
            </button>
          );
        })}
      </aside>

      {/* Main Content */}
      <main className="flex-1 min-w-0 overflow-y-auto p-7 space-y-5 max-w-5xl">
        {tab === 'home' && (
          <div className="space-y-5">
            <h2 className="font-bold text-ink-primary">工作区与最近项目</h2>

            {/* Pinned Top Action Bar (MDSet Studio style) */}
            <div className="flex flex-wrap items-center gap-2.5">
              <button
                type="button"
                onClick={() => setCreateOpen((v) => !v)}
                className="inline-flex items-center gap-1.5 rounded-lg bg-brand hover:bg-brand-hover px-3.5 py-2 font-semibold text-white"
              >
                <PlusCircle className="w-4 h-4" />
                新建工作区文件夹
              </button>
              <button
                type="button"
                onClick={async () => {
                  await openWorkspace();
                  setOpen(false);
                }}
                className="inline-flex items-center gap-1.5 rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-3.5 py-2 text-ink-primary"
              >
                <FolderOpen className="w-4 h-4" />
                打开已有 .vibedream
              </button>
              <button
                type="button"
                onClick={() => void invokeHost('file.reveal', { relativePath: '' })}
                className="inline-flex items-center gap-1.5 rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-3.5 py-2 text-ink-primary"
              >
                打开当前磁盘目录
              </button>
            </div>

            {/* Expandable Pinned Create Workspace Folder Form */}
            {createOpen && (
              <section className="rounded-xl border border-brand/50 bg-surface-panel p-4 space-y-3">
                <div className="font-bold text-ink-primary">
                  新建独立工作区目录并生成 .vibedream 总关联文件
                </div>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                  <div className="space-y-1">
                    <div className="text-ink-secondary">工作区名称</div>
                    <input
                      value={newTitle}
                      onChange={(e) => setNewTitle(e.target.value)}
                      placeholder="例如：剧情分镜项目"
                      className="w-full rounded-lg bg-surface-elevated border border-line-subtle px-3 py-1.5 text-ink-primary outline-none focus:border-brand"
                    />
                  </div>
                  <div className="space-y-1">
                    <div className="text-ink-secondary">初始模板</div>
                    <select
                      value={selectedTemplate}
                      onChange={(e) => setSelectedTemplate(e.target.value)}
                      className="w-full rounded-lg bg-surface-elevated border border-line-subtle px-3 py-1.5 text-ink-primary outline-none focus:border-brand"
                    >
                      {Array.from(
                        allTemplates.reduce((acc, tpl) => {
                          const groupKey =
                            tpl.ownerModId?.toLowerCase() === 'core'
                              ? tpl.ownerModName || '内置基础与技术栈'
                              : tpl.ownerModName || tpl.ownerModId || '内置基础与技术栈';
                          const list = acc.get(groupKey) ?? [];
                          list.push(tpl);
                          acc.set(groupKey, list);
                          return acc;
                        }, new Map<string, typeof allTemplates>()),
                      ).map(([groupLabel, items]) => (
                        <optgroup key={groupLabel} label={groupLabel}>
                          {items.map((tpl) => (
                            <option key={tpl.templateId} value={tpl.templateId}>
                              {tpl.name}
                            </option>
                          ))}
                        </optgroup>
                      ))}
                    </select>
                  </div>
                </div>

                <div className="space-y-1">
                  <div className="text-ink-secondary">存放位置</div>
                  <div className="flex gap-2">
                    <input
                      value={newParentDir}
                      onChange={(e) => setNewParentDir(e.target.value)}
                      placeholder="默认保存在「文档\VibeDream\workspaces」"
                      className="flex-1 rounded-lg bg-surface-elevated border border-line-subtle px-3 py-1.5 font-mono text-ink-primary outline-none focus:border-brand"
                    />
                    <button
                      type="button"
                      onClick={() => void handlePickParentDir()}
                      className="rounded-lg border border-line-subtle bg-surface-elevated hover:border-brand px-3 py-1.5 text-ink-primary"
                    >
                      浏览位置...
                    </button>
                  </div>
                </div>

                <div className="flex justify-end gap-2 pt-1">
                  <button
                    type="button"
                    onClick={() => setCreateOpen(false)}
                    className="rounded-lg px-3 py-1.5 text-ink-secondary hover:bg-surface-elevated"
                  >
                    取消
                  </button>
                  <button
                    type="button"
                    onClick={() => void handleConfirmCreate()}
                    className="rounded-lg bg-brand hover:bg-brand-hover px-4 py-1.5 font-semibold text-white"
                  >
                    确认创建
                  </button>
                </div>
              </section>
            )}

            {/* Current Active Workspace Card */}
            {manifest && (
              <div
                onClick={() => setOpen(false)}
                className="cursor-pointer rounded-xl border border-brand/40 bg-brand/10 hover:bg-brand/15 p-4 flex items-center justify-between gap-4 transition-colors"
              >
                <div className="min-w-0">
                  <div className="text-brand font-semibold">当前打开的工作区</div>
                  <div className="font-bold text-ink-primary mt-0.5 truncate">{manifest.title}</div>
                  <div className="font-mono text-ink-muted mt-0.5 truncate">
                    {projectFilePath || workspaceRoot}
                  </div>
                </div>
                <span className="shrink-0 text-brand font-medium">点击返回画布 →</span>
              </div>
            )}

            {/* Unity Hub Style Recent Workspaces List */}
            <section className="space-y-3 pt-1">
              <div className="flex items-center justify-between gap-3 flex-wrap">
                <div className="font-bold text-ink-primary">最近打开的工作区</div>
                <div className="flex items-center gap-2 flex-wrap">
                  <div className="relative w-52">
                    <Search className="w-3.5 h-3.5 text-ink-muted absolute left-2.5 top-1/2 -translate-y-1/2" />
                    <input
                      value={recentQuery}
                      onChange={(e) => setRecentQuery(e.target.value)}
                      placeholder="过滤名称或路径..."
                      className="w-full rounded-lg bg-surface-panel border border-line-subtle pl-8 pr-3 py-1.5 text-ink-primary outline-none focus:border-brand"
                    />
                  </div>
                  <button
                    type="button"
                    onClick={() => setRecentFilter('all')}
                    className={`rounded-lg px-2.5 py-1 border ${
                      recentFilter === 'all'
                        ? 'bg-brand text-white border-brand'
                        : 'bg-surface-panel border-line-subtle text-ink-secondary'
                    }`}
                  >
                    全部
                  </button>
                  <button
                    type="button"
                    onClick={() => setRecentFilter('starred')}
                    className={`rounded-lg px-2.5 py-1 border ${
                      recentFilter === 'starred'
                        ? 'bg-brand text-white border-brand'
                        : 'bg-surface-panel border-line-subtle text-ink-secondary'
                    }`}
                  >
                    已收藏 ({pinnedCount})
                  </button>
                  <select
                    value={recentSort}
                    onChange={(e) => setRecentSort(e.target.value as 'recent' | 'name')}
                    className="rounded-lg bg-surface-panel border border-line-subtle px-2.5 py-1 text-ink-primary outline-none"
                  >
                    <option value="recent">按最近打开</option>
                    <option value="name">按名称</option>
                  </select>
                </div>
              </div>

              <div className="space-y-1.5">
                {sortedRecent.length === 0 ? (
                  <div className="py-8 text-center text-ink-muted">暂无匹配的最近工作区</div>
                ) : (
                  sortedRecent.map((item) => (
                    <div
                      key={item.rootDir}
                      onClick={async () => {
                        await openWorkspace(item.projectFilePath || item.rootDir);
                        setOpen(false);
                      }}
                      className="cursor-pointer flex items-center justify-between gap-3 rounded-xl border border-line-subtle bg-surface-panel hover:border-brand/60 px-3.5 py-2.5 transition-colors"
                    >
                      <button
                        type="button"
                        title={item.pinned ? '取消收藏' : '收藏置顶'}
                        onClick={async (e) => {
                          e.stopPropagation();
                          const next = await invokeHost<RecentProjectEntry[]>(
                            'ws.togglePinRecent',
                            { rootDir: item.rootDir },
                          );
                          if (Array.isArray(next)) setRecentProjects(next);
                        }}
                        className={`p-1 rounded ${
                          item.pinned ? 'text-amber-400' : 'text-ink-muted hover:text-ink-primary'
                        }`}
                      >
                        <Star className="w-4 h-4" fill={item.pinned ? 'currentColor' : 'none'} />
                      </button>

                      <div className="min-w-0 flex-1">
                        <div className="font-semibold text-ink-primary truncate flex items-center gap-2">
                          <span>{item.title}</span>
                          <span className="px-1.5 py-0.2 rounded bg-surface-elevated text-ink-muted">
                            {item.canvasCount ?? 1} 画布 · {item.nodeCount} 节点
                          </span>
                        </div>
                        <div className="font-mono text-ink-muted truncate mt-0.5">
                          {item.projectFilePath || item.rootDir}
                        </div>
                      </div>

                      <div className="flex items-center gap-1 shrink-0">
                        <button
                          type="button"
                          title="打开所在目录"
                          onClick={(e) => {
                            e.stopPropagation();
                            void invokeHost('file.reveal', { relativePath: '' });
                          }}
                          className="p-1.5 rounded-lg text-ink-muted hover:text-ink-primary hover:bg-surface-elevated"
                        >
                          <FolderOpen className="w-4 h-4" />
                        </button>
                        <button
                          type="button"
                          title="从列表移除"
                          onClick={async (e) => {
                            e.stopPropagation();
                            const next = await invokeHost<RecentProjectEntry[]>('ws.removeRecent', {
                              rootDir: item.rootDir,
                            });
                            if (Array.isArray(next)) setRecentProjects(next);
                          }}
                          className="p-1.5 rounded-lg text-ink-muted hover:text-rose-400 hover:bg-surface-elevated"
                        >
                          <Trash2 className="w-4 h-4" />
                        </button>
                      </div>
                    </div>
                  ))
                )}
              </div>
            </section>
          </div>
        )}

        {tab === 'transfer' && (
          <section className="rounded-xl border border-line-subtle bg-surface-panel p-5 space-y-4">
            <h2 className="font-bold text-ink-primary">单文件归档导入与导出</h2>
            <p className="text-ink-secondary leading-relaxed">
              每个工作区目录包含 <code>*.vibedream</code> 总项目文件、多画布目录{' '}
              <code>canvases/</code>、资源目录 <code>assets/</code> 与模块结构{' '}
              <code>modules/*.ir</code>。导出为 <code>.vibedream.zip</code> 时自动排除临时缓存。
            </p>
            <div className="flex flex-wrap gap-3">
              <button
                type="button"
                onClick={() => void handleExportZip()}
                className="inline-flex items-center gap-2 rounded-lg bg-brand hover:bg-brand-hover px-4 py-2 font-semibold text-white"
              >
                <Download className="w-4 h-4" />
                导出归档包
              </button>
              <button
                type="button"
                onClick={() => void handleImportZip()}
                className="inline-flex items-center gap-2 rounded-lg border border-line-subtle bg-surface-elevated hover:border-brand px-4 py-2 font-medium text-ink-primary"
              >
                <Upload className="w-4 h-4" />
                导入归档包
              </button>
            </div>
          </section>
        )}

        {tab === 'display' && (
          <div className="space-y-5 max-w-2xl">
            <div className="flex items-center justify-between">
              <h2 className="font-bold text-ink-primary">显示与多域独立缩放</h2>
              <button
                type="button"
                onClick={resetDpi}
                className="inline-flex items-center gap-1.5 rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-3 py-1.5 text-ink-primary"
              >
                <RotateCcw className="w-3.5 h-3.5" />
                恢复默认
              </button>
            </div>

            {/* 4 Themes */}
            <section className="rounded-xl border border-line-subtle bg-surface-panel p-4 space-y-3">
              <div className="font-semibold text-ink-primary">界面外观主题</div>
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5">
                {THEME_OPTIONS.map((t) => (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => setTheme(t.id)}
                    className={`rounded-lg border p-2.5 flex items-center gap-2 transition-colors ${
                      theme === t.id
                        ? 'border-brand bg-brand/10 text-brand font-semibold'
                        : 'border-line-subtle bg-surface-elevated text-ink-primary hover:border-brand/60'
                    }`}
                  >
                    <span
                      className="w-4 h-4 rounded-full border border-line-strong shrink-0"
                      style={{ backgroundColor: t.swatch }}
                    />
                    <span>{t.label}</span>
                  </button>
                ))}
              </div>
            </section>

            {/* DPI Presets */}
            <div className="flex gap-2 flex-wrap">
              <button
                type="button"
                onClick={() =>
                  applyDpiPreset({
                    uiScale: 0.95,
                    iconSize: 15,
                    ribbon: 0.95,
                    sidebarFont: 12,
                    editorFont: 13,
                  })
                }
                className="rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-3 py-1.5 text-ink-primary"
              >
                1080p 紧凑
              </button>
              <button
                type="button"
                onClick={() =>
                  applyDpiPreset({
                    uiScale: 1,
                    iconSize: 16,
                    ribbon: 1,
                    sidebarFont: 13,
                    editorFont: 14,
                  })
                }
                className="rounded-lg bg-brand hover:bg-brand-hover px-3 py-1.5 text-white font-medium"
              >
                2K 推荐
              </button>
              <button
                type="button"
                onClick={() =>
                  applyDpiPreset({
                    uiScale: 1.15,
                    iconSize: 19,
                    ribbon: 1.12,
                    sidebarFont: 15,
                    editorFont: 17,
                  })
                }
                className="rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-3 py-1.5 text-ink-primary"
              >
                4K 舒适
              </button>
            </div>

            {/* 5 Independent DPI Domains */}
            <section className="rounded-xl border border-line-subtle bg-surface-panel p-4 space-y-4">
              {(
                [
                  {
                    key: 'iconSize',
                    label: '1. 图标尺寸域',
                    min: 14,
                    max: 22,
                    step: 1,
                    fmt: (v: number) => `${v} px`,
                  },
                  {
                    key: 'ribbon',
                    label: '2. 顶部功能区缩放域',
                    min: 0.85,
                    max: 1.3,
                    step: 0.05,
                    fmt: (v: number) => `${Math.round(v * 100)}%`,
                  },
                  {
                    key: 'uiScale',
                    label: '3. 全局界面与状态栏缩放域',
                    min: 0.85,
                    max: 1.35,
                    step: 0.05,
                    fmt: (v: number) => `${Math.round(v * 100)}%`,
                  },
                  {
                    key: 'sidebarFont',
                    label: '4. 左侧导航栏字号域',
                    min: 11,
                    max: 18,
                    step: 0.5,
                    fmt: (v: number) => `${v} px`,
                  },
                  {
                    key: 'editorFont',
                    label: '5. 节点文本与编辑器字号域',
                    min: 12,
                    max: 22,
                    step: 0.5,
                    fmt: (v: number) => `${v} px`,
                  },
                ] as Array<{
                  key: keyof DpiScales;
                  label: string;
                  min: number;
                  max: number;
                  step: number;
                  fmt: (v: number) => string;
                }>
              ).map((item) => (
                <div key={item.key} className="space-y-1">
                  <div className="flex justify-between">
                    <span className="font-medium text-ink-primary">{item.label}</span>
                    <span className="font-mono text-brand">{item.fmt(dpi[item.key])}</span>
                  </div>
                  <input
                    type="range"
                    min={item.min}
                    max={item.max}
                    step={item.step}
                    value={dpi[item.key]}
                    onChange={(e) => setDpiScale(item.key, Number(e.target.value))}
                    className="w-full accent-brand"
                  />
                </div>
              ))}
            </section>
          </div>
        )}

        {tab === 'settings' && (
          <section className="rounded-xl border border-line-subtle bg-surface-panel p-5 space-y-4 max-w-2xl">
            <div className="flex items-center justify-between">
              <h2 className="font-bold text-ink-primary">工作区默认保存根目录</h2>
              <button
                type="button"
                onClick={() => void handleResetDataRoot()}
                className="inline-flex items-center gap-1.5 rounded-lg border border-line-subtle bg-surface-elevated hover:border-brand px-3 py-1 text-ink-primary"
              >
                <RotateCcw className="w-3.5 h-3.5" />
                恢复默认
              </button>
            </div>
            <p className="text-ink-secondary leading-relaxed">
              默认保存至系统「文档\VibeDream」目录，集中存放配置、缓存与工作区，与程序本体隔离。
            </p>
            <div className="font-mono rounded-lg bg-surface-elevated border border-line-subtle px-3 py-2 text-ink-primary break-all">
              {dataRootDir}
            </div>
            <button
              type="button"
              onClick={() => void handleSwitchDataRoot()}
              className="inline-flex items-center gap-2 rounded-lg bg-brand hover:bg-brand-hover px-4 py-2 font-semibold text-white"
            >
              <FolderSync className="w-4 h-4" />
              浏览更改目录
            </button>
          </section>
        )}
      </main>
    </div>
  );
}
