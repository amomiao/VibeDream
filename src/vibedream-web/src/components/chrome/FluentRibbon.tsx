import type { ThemeAppearance } from '@/bridge/contractTypes';
import { buildNodeCatalogTree } from '@/lib/nodeCatalogTree';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { type RibbonTab, useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Blocks,
  Bot,
  ChevronDown,
  ChevronRight,
  ChevronUp,
  FileText,
  FolderOpen,
  GitBranch,
  Layers,
  Magnet,
  Map as MapIcon,
  Maximize2,
  Package,
  Play,
  Plus,
  Puzzle,
  Redo2,
  Save,
  Search,
  SlidersHorizontal,
  Undo2,
  Upload,
} from 'lucide-react';
import type React from 'react';
import { useMemo, useRef, useState } from 'react';

interface FluentRibbonProps {
  onSpawnPrototype: (prototypeId: string) => void;
  onBindLocalFile: () => void;
  onFitScreen: () => void;
  onRunDag: () => void;
}

const TABS: Array<{ id: RibbonTab; label: string; tip: string }> = [
  { id: 'file', label: '文件', tip: '文件' },
  { id: 'home', label: '开始', tip: '开始' },
  { id: 'nodes', label: '节点', tip: '节点' },
  { id: 'run', label: '执行', tip: '执行' },
  { id: 'mods', label: '模组与模板', tip: '模组' },
  { id: 'view', label: '视图', tip: '视图' },
];

const APPEARANCE_ITEMS: Array<{ id: ThemeAppearance; label: string; swatch: string }> = [
  { id: 'dark', label: '深色', swatch: '#1A1A1A' },
  { id: 'light', label: '浅色', swatch: '#F5F5F5' },
  { id: 'sepia', label: '纸色', swatch: '#EFECE6' },
  { id: 'eyecare', label: '护眼绿', swatch: '#DCEAD9' },
];

function Keytip({ text, align = 'center' }: { text: string; align?: 'center' | 'left' }) {
  const visible = useWorkspaceUiStore((s) => s.altKeytipsVisible);
  if (!visible) return null;
  return (
    <span
      className={`pointer-events-none absolute -bottom-5 z-[950] whitespace-nowrap rounded bg-slate-900 text-amber-300 border border-amber-400/50 px-1.5 py-0.5 text-[10px] font-semibold shadow-md ${
        align === 'left' ? 'right-0' : 'left-1/2 -translate-x-1/2'
      }`}
    >
      {text}
    </span>
  );
}

export function FluentRibbon({
  onSpawnPrototype,
  onBindLocalFile,
  onFitScreen,
  onRunDag,
}: FluentRibbonProps) {
  const ribbonMode = useWorkspaceUiStore((s) => s.ribbonMode);
  const toggleRibbonMode = useWorkspaceUiStore((s) => s.toggleRibbonMode);
  const activeTab = useWorkspaceUiStore((s) => s.activeRibbonTab);
  const setActiveTab = useWorkspaceUiStore((s) => s.setActiveRibbonTab);
  const focusMode = useWorkspaceUiStore((s) => s.focusMode);
  const theme = useWorkspaceUiStore((s) => s.theme);
  const setTheme = useWorkspaceUiStore((s) => s.setTheme);
  const toggleSidebar = useWorkspaceUiStore((s) => s.toggleSidebar);
  const minimapOpen = useWorkspaceUiStore((s) => s.minimapOpen);
  const setMinimapOpen = useWorkspaceUiStore((s) => s.setMinimapOpen);
  const snapAlignEnabled = useWorkspaceUiStore((s) => s.snapAlignEnabled);
  const toggleSnapAlign = useWorkspaceUiStore((s) => s.toggleSnapAlign);
  const setFindBarOpen = useWorkspaceUiStore((s) => s.setFindBarOpen);
  const setQuickParamOpen = useWorkspaceUiStore((s) => s.setQuickParamOpen);
  const openModManager = useWorkspaceUiStore((s) => s.openModManager);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const allMods = useGraphCanvasStore((s) => s.allMods);
  const enabledPrototypes = useGraphCanvasStore((s) => s.enabledPrototypes);
  const undoLen = useGraphCanvasStore((s) => s.undoStack.length);
  const redoLen = useGraphCanvasStore((s) => s.redoStack.length);
  const undo = useGraphCanvasStore((s) => s.undo);
  const redo = useGraphCanvasStore((s) => s.redo);
  const showEdges = useGraphCanvasStore((s) => s.showEdges);
  const toggleShowEdges = useGraphCanvasStore((s) => s.toggleShowEdges);
  const saveNow = useGraphCanvasStore((s) => s.saveNow);

  const catalog = useMemo(
    () => buildNodeCatalogTree(enabledPrototypes, allMods),
    [enabledPrototypes, allMods],
  );

  // Ribbon「节点」页签多级下拉菜单（使用 fixed 定位避免被 Ribbon 横向滚动条裁切，带零间隙桥接与防抖）
  const [ribbonMenu, setRibbonMenu] = useState<{
    kind: 'file' | 'workflow' | 'behavior' | 'mod';
    left: number;
    top: number;
  } | null>(null);
  const [ribbonSubKey, setRibbonSubKey] = useState<string | null>(null);
  const ribbonCloseTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  const cancelRibbonSubClose = () => {
    if (ribbonCloseTimerRef.current) {
      clearTimeout(ribbonCloseTimerRef.current);
      ribbonCloseTimerRef.current = null;
    }
  };

  const scheduleRibbonSubClose = () => {
    cancelRibbonSubClose();
    ribbonCloseTimerRef.current = setTimeout(() => setRibbonSubKey(null), 160);
  };

  const closeRibbonMenu = () => {
    cancelRibbonSubClose();
    setRibbonMenu(null);
    setRibbonSubKey(null);
  };

  const toggleRibbonDropdown = (
    kind: 'file' | 'workflow' | 'behavior' | 'mod',
    e: React.MouseEvent<HTMLButtonElement>,
  ) => {
    if (ribbonMenu?.kind === kind) {
      closeRibbonMenu();
      return;
    }
    const r = e.currentTarget.getBoundingClientRect();
    setRibbonMenu({
      kind,
      left: Math.min(r.left, window.innerWidth - 240),
      top: r.bottom + 6,
    });
    setRibbonSubKey(null);
  };

  if (focusMode) return null;

  const isClassic = ribbonMode === 'classic';

  return (
    <header
      id="vd-ribbon"
      className="shrink-0 border-b border-line-subtle bg-surface-ribbon select-none relative z-[400] overflow-visible"
    >
      {/* Top Tab Strip (neutral gray divider in dark mode) */}
      <div className="vd-ribbon-tab-row px-3 flex items-center justify-between border-b border-line-subtle overflow-visible">
        <div className="flex items-center gap-1 overflow-visible">
          {TABS.map((tab) => {
            const active = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                onClick={() => setActiveTab(tab.id)}
                className={`relative px-3 py-1 rounded-t-md font-medium transition-colors ${
                  tab.id === 'file'
                    ? 'bg-brand text-white hover:bg-brand-hover mr-1 rounded-md py-0.5'
                    : active
                      ? 'text-brand border-b-2 border-brand bg-surface-panel'
                      : 'text-ink-secondary hover:text-ink-primary hover:bg-surface-elevated'
                }`}
              >
                {tab.label}
                <Keytip text={tab.tip} />
              </button>
            );
          })}
        </div>

        <div className="flex items-center gap-1.5 overflow-visible">
          <button
            type="button"
            title="画布查找"
            onClick={() => setFindBarOpen(true)}
            className="relative px-2 py-1 rounded-md text-ink-secondary hover:text-ink-primary hover:bg-surface-elevated flex items-center gap-1"
          >
            <Search className="w-3.5 h-3.5" />
            <span className="hidden md:inline">查找</span>
            <Keytip text="查找" />
          </button>
          <button
            type="button"
            title="视图与参数"
            onClick={() => setQuickParamOpen(true)}
            className="relative px-2 py-1 rounded-md text-ink-secondary hover:text-ink-primary hover:bg-surface-elevated flex items-center gap-1"
          >
            <SlidersHorizontal className="w-3.5 h-3.5" />
            <span className="hidden md:inline">参数 F1</span>
            <Keytip text="参数" />
          </button>
          <button
            type="button"
            title={isClassic ? '切换单行精简' : '切换经典功能区'}
            onClick={toggleRibbonMode}
            className="relative px-2 py-1 rounded-md text-ink-secondary hover:text-ink-primary hover:bg-surface-elevated flex items-center gap-1"
          >
            {isClassic ? (
              <ChevronUp className="w-3.5 h-3.5" />
            ) : (
              <ChevronDown className="w-3.5 h-3.5" />
            )}
            <span>{isClassic ? '精简' : '经典'}</span>
            <Keytip text="双态" align="left" />
          </button>
        </div>
      </div>

      {/* Ribbon Command Surface */}
      <div
        className={`px-3 flex items-center gap-3 overflow-x-auto overflow-y-visible ${
          isClassic ? 'vd-ribbon-surface-classic' : 'vd-ribbon-surface-compact'
        }`}
      >
        {activeTab === 'home' && (
          <>
            <RibbonGroup title="存档" compact={!isClassic}>
              <RibbonBtn
                icon={Save}
                label="保存"
                tip="保存"
                compact={!isClassic}
                onClick={async () => {
                  await saveNow();
                  pushToast('工作目录已保存', 'success');
                }}
              />
              <RibbonBtn
                icon={Undo2}
                label="撤销"
                tip="撤销"
                compact={!isClassic}
                disabled={undoLen === 0}
                onClick={undo}
              />
              <RibbonBtn
                icon={Redo2}
                label="重做"
                tip="重做"
                compact={!isClassic}
                disabled={redoLen === 0}
                onClick={redo}
              />
            </RibbonGroup>

            <RibbonGroup title="快速添加" compact={!isClassic}>
              <RibbonBtn
                icon={Plus}
                label="文字"
                tip="文字"
                compact={!isClassic}
                onClick={() => onSpawnPrototype('core.text')}
              />
              <RibbonBtn
                icon={Upload}
                label="本地文件"
                tip="文件"
                compact={!isClassic}
                onClick={onBindLocalFile}
              />
              <RibbonBtn
                icon={Play}
                label="执行节点"
                tip="执行"
                compact={!isClassic}
                onClick={() => onSpawnPrototype('core.execution')}
              />
              <RibbonBtn
                icon={Blocks}
                label="模块节点"
                tip="模块"
                compact={!isClassic}
                onClick={() => onSpawnPrototype('core.module')}
              />
              <RibbonBtn
                icon={Bot}
                label="行为节点"
                tip="行为"
                compact={!isClassic}
                onClick={() => onSpawnPrototype('core.bt.sequence')}
              />
            </RibbonGroup>

            <RibbonGroup title="运行与模组" compact={!isClassic}>
              <RibbonBtn
                icon={Play}
                label="运行流程"
                tip="运行"
                accent
                compact={!isClassic}
                onClick={onRunDag}
              />
              <RibbonBtn
                icon={Package}
                label="模组管理"
                tip="模组"
                compact={!isClassic}
                onClick={() => openModManager('mods')}
              />
              <RibbonBtn
                icon={Layers}
                label="模板整合包"
                tip="模板"
                compact={!isClassic}
                onClick={() => openModManager('templates')}
              />
            </RibbonGroup>
          </>
        )}

        {activeTab === 'nodes' && (
          <>
            <RibbonGroup title="基础节点" compact={!isClassic}>
              {catalog.baseDirect.map((proto) => (
                <button
                  key={proto.prototypeId}
                  type="button"
                  title={proto.description}
                  onClick={() => onSpawnPrototype(proto.prototypeId)}
                  className="shrink-0 rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-2.5 py-1.5 flex items-center gap-2 text-ink-primary transition-colors"
                >
                  <span
                    className="w-2.5 h-2.5 rounded-full shrink-0"
                    style={{ backgroundColor: proto.accentColor || '#479ef5' }}
                  />
                  <span className="font-medium whitespace-nowrap">{proto.displayName}</span>
                </button>
              ))}

              <button
                type="button"
                onClick={(e) => toggleRibbonDropdown('file', e)}
                className={`shrink-0 rounded-lg border px-2.5 py-1.5 flex items-center gap-1.5 transition-colors ${
                  ribbonMenu?.kind === 'file'
                    ? 'border-brand bg-brand/15 text-brand font-semibold'
                    : 'border-line-subtle bg-surface-panel text-ink-primary hover:border-brand'
                }`}
              >
                <FileText className="w-3.5 h-3.5 text-emerald-400 shrink-0" />
                <span className="whitespace-nowrap">文件节点</span>
                <ChevronDown className="w-3.5 h-3.5 opacity-70" />
              </button>

              {catalog.workflowProtos.length > 0 && (
                <button
                  type="button"
                  onClick={(e) => toggleRibbonDropdown('workflow', e)}
                  className={`shrink-0 rounded-lg border px-2.5 py-1.5 flex items-center gap-1.5 transition-colors ${
                    ribbonMenu?.kind === 'workflow'
                      ? 'border-brand bg-brand/15 text-brand font-semibold'
                      : 'border-line-subtle bg-surface-panel text-ink-primary hover:border-brand'
                  }`}
                >
                  <Package className="w-3.5 h-3.5 text-amber-400 shrink-0" />
                  <span className="whitespace-nowrap">编排与协同</span>
                  <ChevronDown className="w-3.5 h-3.5 opacity-70" />
                </button>
              )}
            </RibbonGroup>

            <RibbonGroup title="行为树 (Momos)" compact={!isClassic}>
              <button
                type="button"
                onClick={(e) => toggleRibbonDropdown('behavior', e)}
                className={`shrink-0 rounded-lg border px-2.5 py-1.5 flex items-center gap-1.5 transition-colors ${
                  ribbonMenu?.kind === 'behavior'
                    ? 'border-brand bg-brand/15 text-brand font-semibold'
                    : 'border-line-subtle bg-surface-panel text-ink-primary hover:border-brand'
                }`}
              >
                <Bot className="w-3.5 h-3.5 text-sky-400 shrink-0" />
                <span className="whitespace-nowrap">行为节点 (组合 / 修饰 / 叶子)</span>
                <ChevronDown className="w-3.5 h-3.5 opacity-70" />
              </button>
            </RibbonGroup>

            <RibbonGroup title="扩展模组" compact={!isClassic}>
              <button
                type="button"
                onClick={(e) => toggleRibbonDropdown('mod', e)}
                className={`shrink-0 rounded-lg border px-2.5 py-1.5 flex items-center gap-1.5 transition-colors ${
                  ribbonMenu?.kind === 'mod'
                    ? 'border-brand bg-brand/15 text-brand font-semibold'
                    : 'border-line-subtle bg-surface-panel text-ink-primary hover:border-brand'
                }`}
              >
                <Puzzle className="w-3.5 h-3.5 text-violet-400 shrink-0" />
                <span className="whitespace-nowrap">模组节点 ({catalog.modGroups.length})</span>
                <ChevronDown className="w-3.5 h-3.5 opacity-70" />
              </button>
              <button
                type="button"
                onClick={() => openModManager('mods')}
                className="shrink-0 rounded-lg border border-line-subtle bg-surface-panel hover:border-brand px-2.5 py-1.5 flex items-center gap-1.5 text-ink-secondary hover:text-ink-primary transition-colors"
              >
                <Package className="w-3.5 h-3.5 shrink-0" />
                <span className="whitespace-nowrap">管理模组</span>
              </button>
            </RibbonGroup>
          </>
        )}

        {activeTab === 'run' && (
          <RibbonGroup title="流程执行" compact={!isClassic}>
            <RibbonBtn
              icon={Play}
              label="运行全部节点"
              tip="全量"
              accent
              compact={!isClassic}
              onClick={onRunDag}
            />
            <RibbonBtn
              icon={SlidersHorizontal}
              label="视图与参数"
              tip="参数"
              compact={!isClassic}
              onClick={() => setQuickParamOpen(true)}
            />
          </RibbonGroup>
        )}

        {activeTab === 'mods' && (
          <RibbonGroup title="模组与整合包" compact={!isClassic}>
            <RibbonBtn
              icon={Package}
              label="模组管理"
              tip="模组"
              accent
              compact={!isClassic}
              onClick={() => openModManager('mods')}
            />
            <RibbonBtn
              icon={Layers}
              label="模板整合包"
              tip="模板"
              compact={!isClassic}
              onClick={() => openModManager('templates')}
            />
          </RibbonGroup>
        )}

        {activeTab === 'view' && (
          <>
            <RibbonGroup title="画布与面板" compact={!isClassic}>
              <RibbonBtn
                icon={FolderOpen}
                label="侧栏切换"
                tip="侧栏"
                compact={!isClassic}
                onClick={toggleSidebar}
              />
              <RibbonBtn
                icon={Maximize2}
                label="适应屏幕"
                tip="适配"
                compact={!isClassic}
                onClick={onFitScreen}
              />
              <RibbonBtn
                icon={GitBranch}
                label={showEdges ? '隐藏连线' : '显示连线'}
                tip="连线"
                compact={!isClassic}
                onClick={toggleShowEdges}
              />
              <RibbonBtn
                icon={MapIcon}
                label={minimapOpen ? '隐藏小地图' : '显示小地图'}
                tip="地图"
                compact={!isClassic}
                onClick={() => setMinimapOpen(!minimapOpen)}
              />
              <RibbonBtn
                icon={Magnet}
                label={snapAlignEnabled ? '吸附对齐:开' : '吸附对齐:关'}
                tip="吸附"
                accent={snapAlignEnabled}
                compact={!isClassic}
                onClick={toggleSnapAlign}
              />
              <RibbonBtn
                icon={SlidersHorizontal}
                label="缩放与参数"
                tip="缩放"
                compact={!isClassic}
                onClick={() => setQuickParamOpen(true)}
              />
            </RibbonGroup>

            <RibbonGroup title="外观主题" compact={!isClassic}>
              {APPEARANCE_ITEMS.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  onClick={() => setTheme(item.id)}
                  className={`shrink-0 rounded-lg border px-2.5 py-1.5 flex items-center gap-1.5 transition-colors ${
                    theme === item.id
                      ? 'border-brand bg-brand/15 text-brand font-semibold'
                      : 'border-line-subtle bg-surface-panel text-ink-primary hover:border-brand/60'
                  }`}
                >
                  <span
                    className="w-3 h-3 rounded-full border border-line-strong shrink-0"
                    style={{ backgroundColor: item.swatch }}
                  />
                  <span className="whitespace-nowrap">{item.label}</span>
                </button>
              ))}
            </RibbonGroup>
          </>
        )}
      </div>

      {/* Fixed-Position 2/3-Level Cascading Dropdown Overlay for Ribbon「节点」Tab */}
      {ribbonMenu && (
        <>
          <div
            className="fixed inset-0 z-[880]"
            onPointerDown={(e) => {
              e.stopPropagation();
              closeRibbonMenu();
            }}
          />
          <div
            style={{ left: ribbonMenu.left, top: ribbonMenu.top }}
            onPointerDown={(e) => e.stopPropagation()}
            onMouseEnter={cancelRibbonSubClose}
            onMouseLeave={scheduleRibbonSubClose}
            className="vd-glass-strong vd-ui-scaled fixed z-[890] w-52 rounded-xl p-1.5 text-ink-primary space-y-0.5 overflow-visible"
          >
            {ribbonMenu.kind === 'file' &&
              catalog.fileProtos.map((proto) => (
                <button
                  key={proto.prototypeId}
                  type="button"
                  onClick={() => {
                    onSpawnPrototype(proto.prototypeId);
                    closeRibbonMenu();
                  }}
                  className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated text-left"
                >
                  <span
                    className="w-2 h-2 rounded-full shrink-0"
                    style={{ backgroundColor: proto.accentColor }}
                  />
                  <span className="truncate">{proto.displayName}</span>
                </button>
              ))}

            {ribbonMenu.kind === 'workflow' &&
              catalog.workflowProtos.map((proto) => (
                <button
                  key={proto.prototypeId}
                  type="button"
                  title={proto.description}
                  onClick={() => {
                    onSpawnPrototype(proto.prototypeId);
                    closeRibbonMenu();
                  }}
                  className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated text-left"
                >
                  <span
                    className="w-2 h-2 rounded-full shrink-0"
                    style={{ backgroundColor: proto.accentColor }}
                  />
                  <span className="truncate">{proto.displayName}</span>
                </button>
              ))}

            {ribbonMenu.kind === 'behavior' &&
              catalog.behaviorGroups.map((grp) => {
                const subKey = `bt:${grp.id}`;
                const flipLeft = ribbonMenu.left + 216 + 220 > window.innerWidth;
                return (
                  <div
                    key={grp.id}
                    className="relative"
                    onMouseEnter={() => {
                      cancelRibbonSubClose();
                      setRibbonSubKey(subKey);
                    }}
                  >
                    <button
                      type="button"
                      onClick={() => setRibbonSubKey((v) => (v === subKey ? null : subKey))}
                      className={`w-full flex items-center justify-between rounded-lg px-2.5 py-1.5 ${
                        ribbonSubKey === subKey
                          ? 'bg-surface-elevated'
                          : 'hover:bg-surface-elevated'
                      }`}
                    >
                      <span className="flex items-center gap-2">
                        <span
                          className="w-2 h-2 rounded-full shrink-0"
                          style={{ backgroundColor: grp.accent }}
                        />
                        <span>
                          {grp.label} ({grp.items.length})
                        </span>
                      </span>
                      <ChevronRight className="w-3.5 h-3.5 text-ink-muted" />
                    </button>

                    {ribbonSubKey === subKey && (
                      <div
                        onMouseEnter={cancelRibbonSubClose}
                        className={`absolute top-0 z-[900] ${
                          flipLeft ? 'right-full pr-1.5' : 'left-full pl-1.5'
                        }`}
                      >
                        <div className="vd-glass-strong w-56 max-h-[300px] overflow-y-auto rounded-xl p-1.5 space-y-0.5">
                          {grp.items.map((proto) => (
                            <button
                              key={proto.prototypeId}
                              type="button"
                              title={proto.description}
                              onClick={() => {
                                onSpawnPrototype(proto.prototypeId);
                                closeRibbonMenu();
                              }}
                              className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated text-left"
                            >
                              <span
                                className="w-2 h-2 rounded-full shrink-0"
                                style={{ backgroundColor: proto.accentColor }}
                              />
                              <span className="truncate">{proto.displayName}</span>
                            </button>
                          ))}
                        </div>
                      </div>
                    )}
                  </div>
                );
              })}

            {ribbonMenu.kind === 'mod' &&
              (catalog.modGroups.length === 0 ? (
                <div className="px-2.5 py-2 text-ink-muted text-center">
                  当前项目尚未启用扩展模组
                </div>
              ) : (
                catalog.modGroups.map((mod) => {
                  const subKey = `mod:${mod.modId}`;
                  const flipLeft = ribbonMenu.left + 216 + 220 > window.innerWidth;
                  return (
                    <div
                      key={mod.modId}
                      className="relative"
                      onMouseEnter={() => {
                        cancelRibbonSubClose();
                        setRibbonSubKey(subKey);
                      }}
                    >
                      <button
                        type="button"
                        onClick={() => setRibbonSubKey((v) => (v === subKey ? null : subKey))}
                        className={`w-full flex items-center justify-between rounded-lg px-2.5 py-1.5 ${
                          ribbonSubKey === subKey
                            ? 'bg-surface-elevated'
                            : 'hover:bg-surface-elevated'
                        }`}
                      >
                        <span className="truncate">{mod.modName}</span>
                        <ChevronRight className="w-3.5 h-3.5 text-ink-muted shrink-0" />
                      </button>

                      {ribbonSubKey === subKey && (
                        <div
                          onMouseEnter={cancelRibbonSubClose}
                          className={`absolute top-0 z-[900] ${
                            flipLeft ? 'right-full pr-1.5' : 'left-full pl-1.5'
                          }`}
                        >
                          <div className="vd-glass-strong w-56 max-h-[300px] overflow-y-auto rounded-xl p-1.5 space-y-0.5">
                            {mod.items.map((proto) => (
                              <button
                                key={proto.prototypeId}
                                type="button"
                                title={proto.description}
                                onClick={() => {
                                  onSpawnPrototype(proto.prototypeId);
                                  closeRibbonMenu();
                                }}
                                className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated text-left"
                              >
                                <span
                                  className="w-2 h-2 rounded-full shrink-0"
                                  style={{ backgroundColor: proto.accentColor }}
                                />
                                <span className="truncate">{proto.displayName}</span>
                              </button>
                            ))}
                          </div>
                        </div>
                      )}
                    </div>
                  );
                })
              ))}
          </div>
        </>
      )}
    </header>
  );
}

function RibbonGroup({
  title,
  compact,
  children,
}: {
  title: string;
  compact: boolean;
  children: React.ReactNode;
}) {
  return (
    <div className="flex flex-col justify-between h-full py-1 pr-3 border-r border-line-subtle last:border-r-0 shrink-0">
      <div className="flex items-center gap-1.5 flex-1">{children}</div>
      {!compact && (
        <div className="vd-ribbon-group-lbl text-ink-muted text-center leading-none pt-0.5">
          {title}
        </div>
      )}
    </div>
  );
}

function RibbonBtn({
  icon: Icon,
  label,
  tip,
  compact,
  accent,
  disabled,
  onClick,
}: {
  icon: React.ComponentType<{ className?: string }>;
  label: string;
  tip: string;
  compact: boolean;
  accent?: boolean;
  disabled?: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onClick}
      className={`relative rounded-lg transition-colors disabled:opacity-35 disabled:pointer-events-none ${
        compact
          ? 'vd-ribbon-btn-sm px-2.5 flex items-center gap-1.5'
          : 'vd-ribbon-btn-lg px-2 flex flex-col items-center justify-center gap-1'
      } ${
        accent
          ? 'bg-brand text-white hover:bg-brand-hover shadow-sm'
          : 'text-ink-primary hover:bg-surface-elevated'
      }`}
    >
      <Icon className="w-4 h-4 shrink-0" />
      <span className="whitespace-nowrap">{label}</span>
      <Keytip text={tip} />
    </button>
  );
}
