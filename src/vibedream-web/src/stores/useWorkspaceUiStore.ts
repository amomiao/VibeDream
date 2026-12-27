import type { ThemeAppearance } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { create } from 'zustand';

export type RibbonMode = 'classic' | 'compact';
export type RibbonTab = 'file' | 'home' | 'nodes' | 'run' | 'mods' | 'view';

export interface DpiScales {
  uiScale: number; // 0.85 ~ 1.35 (全局界面与状态栏)
  iconSize: number; // 14 ~ 22 px (图标尺寸域)
  ribbon: number; // 0.85 ~ 1.30 (顶部功能区缩放)
  sidebarFont: number; // 11 ~ 18 px (侧边栏字号)
  editorFont: number; // 12 ~ 22 px (节点文本与编辑器字号)
}

export interface ToastNotice {
  id: string;
  message: string;
  tone: 'info' | 'success' | 'error';
}

const DPI_STORAGE_KEY = 'vibedream_dpi_scales_v2';
const THEME_STORAGE_KEY = 'vibedream_theme_v2';
const SNAP_ALIGN_STORAGE_KEY = 'vibedream_snap_align_v1';

function loadInitialSnapAlign(): boolean {
  if (typeof window === 'undefined') return true;
  try {
    const raw = window.localStorage.getItem(SNAP_ALIGN_STORAGE_KEY);
    if (raw === '0' || raw === 'false') return false;
  } catch {
    // ignore
  }
  return true;
}

export const DEFAULT_DPI: DpiScales = {
  uiScale: 1,
  iconSize: 16,
  ribbon: 1,
  sidebarFont: 13,
  editorFont: 14,
};

function loadInitialDpi(): DpiScales {
  if (typeof window === 'undefined') return { ...DEFAULT_DPI };
  try {
    const raw = window.localStorage.getItem(DPI_STORAGE_KEY);
    if (!raw) return { ...DEFAULT_DPI };
    const parsed = JSON.parse(raw) as Partial<DpiScales>;
    return {
      uiScale: Number(parsed.uiScale) || DEFAULT_DPI.uiScale,
      iconSize: Number(parsed.iconSize) || DEFAULT_DPI.iconSize,
      ribbon: Number(parsed.ribbon) || DEFAULT_DPI.ribbon,
      sidebarFont: Number(parsed.sidebarFont) || DEFAULT_DPI.sidebarFont,
      editorFont: Number(parsed.editorFont) || DEFAULT_DPI.editorFont,
    };
  } catch {
    return { ...DEFAULT_DPI };
  }
}

function loadInitialTheme(): ThemeAppearance {
  if (typeof window === 'undefined') return 'dark';
  try {
    const saved = window.localStorage.getItem(THEME_STORAGE_KEY) as ThemeAppearance | null;
    if (saved === 'dark' || saved === 'light' || saved === 'sepia' || saved === 'eyecare') {
      return saved;
    }
  } catch {
    // ignore
  }
  return 'dark';
}

export function applyDpiVarsToDom(dpi: DpiScales) {
  if (typeof document === 'undefined') return;
  const root = document.documentElement.style;
  root.setProperty('--vd-ui-scale', String(dpi.uiScale));
  root.setProperty('--vd-icon-size', `${dpi.iconSize}px`);
  root.setProperty('--vd-ribbon-scale', String(dpi.ribbon));
  root.setProperty('--vd-sidebar-font', `${dpi.sidebarFont}px`);
  root.setProperty('--vd-editor-font', `${dpi.editorFont}px`);
}

export function applyThemeToDom(theme: ThemeAppearance) {
  if (typeof document === 'undefined') return;
  document.documentElement.setAttribute('data-theme', theme);
}

interface WorkspaceUiState {
  theme: ThemeAppearance;
  ribbonMode: RibbonMode;
  activeRibbonTab: RibbonTab;
  fileBackstageOpen: boolean;
  focusMode: boolean;
  readOnlyMode: boolean;
  altKeytipsVisible: boolean;
  sidebarOpen: boolean;
  sidebarWidth: number;
  minimapOpen: boolean;
  snapAlignEnabled: boolean;
  findBarOpen: boolean;
  quickParamOpen: boolean;
  modManagerOpen: boolean;
  modManagerInitialTab: 'mods' | 'settings' | 'templates';
  modManagerFocusModId: string | null;

  detailTextNodeId: string | null;
  execConfigNodeId: string | null;
  execLogNodeId: string | null;
  tailDetailNodeId: string | null;
  moduleIrNodeId: string | null;

  dpi: DpiScales;
  toasts: ToastNotice[];

  setTheme: (theme: ThemeAppearance, syncHost?: boolean) => void;
  cycleTheme: () => void;
  setRibbonMode: (mode: RibbonMode) => void;
  toggleRibbonMode: () => void;
  setActiveRibbonTab: (tab: RibbonTab) => void;
  setFileBackstageOpen: (open: boolean) => void;
  toggleFocusMode: () => void;
  toggleReadOnlyMode: () => void;
  setAltKeytipsVisible: (visible: boolean) => void;
  toggleAltKeytips: () => void;
  toggleSidebar: () => void;
  setSidebarWidth: (width: number) => void;
  setMinimapOpen: (open: boolean) => void;
  setSnapAlignEnabled: (enabled: boolean) => void;
  toggleSnapAlign: () => void;
  setFindBarOpen: (open: boolean) => void;
  setQuickParamOpen: (open: boolean) => void;
  openModManager: (tab?: 'mods' | 'settings' | 'templates', focusModId?: string | null) => void;
  closeModManager: () => void;

  setDetailTextNodeId: (nodeId: string | null) => void;
  setExecConfigNodeId: (nodeId: string | null) => void;
  setExecLogNodeId: (nodeId: string | null) => void;
  setTailDetailNodeId: (nodeId: string | null) => void;
  setModuleIrNodeId: (nodeId: string | null) => void;

  setDpiScale: (domain: keyof DpiScales, value: number) => void;
  applyDpiPreset: (preset: Partial<DpiScales>) => void;
  resetDpi: () => void;
  pushToast: (message: string, tone?: ToastNotice['tone']) => void;
  dismissToast: (id: string) => void;
}

const initialDpi = loadInitialDpi();
const initialTheme = loadInitialTheme();
applyDpiVarsToDom(initialDpi);
applyThemeToDom(initialTheme);

function clampDpi(domain: keyof DpiScales, value: number): number {
  switch (domain) {
    case 'uiScale':
      return Math.min(1.35, Math.max(0.85, Number(value.toFixed(2))));
    case 'ribbon':
      return Math.min(1.3, Math.max(0.85, Number(value.toFixed(2))));
    case 'iconSize':
      return Math.min(22, Math.max(14, Math.round(value)));
    case 'sidebarFont':
      return Math.min(18, Math.max(11, Number(value.toFixed(1))));
    case 'editorFont':
      return Math.min(22, Math.max(12, Number(value.toFixed(1))));
  }
}

export const useWorkspaceUiStore = create<WorkspaceUiState>((set, get) => ({
  theme: initialTheme,
  ribbonMode: 'classic',
  activeRibbonTab: 'home',
  fileBackstageOpen: false,
  focusMode: false,
  readOnlyMode: false,
  altKeytipsVisible: false,
  sidebarOpen: true,
  sidebarWidth: 268,
  minimapOpen: true,
  snapAlignEnabled: loadInitialSnapAlign(),
  findBarOpen: false,
  quickParamOpen: false,
  modManagerOpen: false,
  modManagerInitialTab: 'mods',
  modManagerFocusModId: null,

  detailTextNodeId: null,
  execConfigNodeId: null,
  execLogNodeId: null,
  tailDetailNodeId: null,
  moduleIrNodeId: null,

  dpi: initialDpi,
  toasts: [],

  setTheme: (theme, syncHost = true) => {
    applyThemeToDom(theme);
    try {
      if (typeof window !== 'undefined') window.localStorage.setItem(THEME_STORAGE_KEY, theme);
    } catch {
      // ignore
    }
    set({ theme });
    if (syncHost) {
      void invokeHost('settings.update', { theme }).catch(() => {});
    }
  },
  cycleTheme: () => {
    const order: ThemeAppearance[] = ['dark', 'light', 'sepia', 'eyecare'];
    const idx = order.indexOf(get().theme);
    get().setTheme(order[(idx + 1) % order.length]);
  },
  setRibbonMode: (ribbonMode) => set({ ribbonMode }),
  toggleRibbonMode: () =>
    set((s) => ({ ribbonMode: s.ribbonMode === 'classic' ? 'compact' : 'classic' })),
  setActiveRibbonTab: (tab) => {
    if (tab === 'file') {
      set({ fileBackstageOpen: true });
      return;
    }
    set({ activeRibbonTab: tab, fileBackstageOpen: false });
  },
  setFileBackstageOpen: (fileBackstageOpen) => set({ fileBackstageOpen }),
  toggleFocusMode: () => set((s) => ({ focusMode: !s.focusMode })),
  toggleReadOnlyMode: () => set((s) => ({ readOnlyMode: !s.readOnlyMode })),
  setAltKeytipsVisible: (altKeytipsVisible) => set({ altKeytipsVisible }),
  toggleAltKeytips: () => set((s) => ({ altKeytipsVisible: !s.altKeytipsVisible })),
  toggleSidebar: () => set((s) => ({ sidebarOpen: !s.sidebarOpen })),
  setSidebarWidth: (width) =>
    set({ sidebarWidth: Math.min(440, Math.max(200, Math.round(width))) }),
  setMinimapOpen: (minimapOpen) => set({ minimapOpen }),
  setSnapAlignEnabled: (snapAlignEnabled) => {
    try {
      if (typeof window !== 'undefined') {
        window.localStorage.setItem(SNAP_ALIGN_STORAGE_KEY, snapAlignEnabled ? '1' : '0');
      }
    } catch {
      // ignore
    }
    set({ snapAlignEnabled });
  },
  toggleSnapAlign: () => get().setSnapAlignEnabled(!get().snapAlignEnabled),
  setFindBarOpen: (findBarOpen) => set({ findBarOpen }),
  setQuickParamOpen: (quickParamOpen) => set({ quickParamOpen }),
  openModManager: (tab = 'mods', focusModId = null) =>
    set({
      modManagerOpen: true,
      modManagerInitialTab: tab,
      modManagerFocusModId: focusModId,
      fileBackstageOpen: false,
    }),
  closeModManager: () => set({ modManagerOpen: false }),

  setDetailTextNodeId: (detailTextNodeId) => set({ detailTextNodeId }),
  setExecConfigNodeId: (execConfigNodeId) => set({ execConfigNodeId }),
  setExecLogNodeId: (execLogNodeId) => set({ execLogNodeId }),
  setTailDetailNodeId: (tailDetailNodeId) => set({ tailDetailNodeId }),
  setModuleIrNodeId: (moduleIrNodeId) => set({ moduleIrNodeId }),

  setDpiScale: (domain, value) => {
    const next = { ...get().dpi, [domain]: clampDpi(domain, value) };
    applyDpiVarsToDom(next);
    try {
      if (typeof window !== 'undefined') {
        window.localStorage.setItem(DPI_STORAGE_KEY, JSON.stringify(next));
      }
    } catch {
      // ignore
    }
    set({ dpi: next });
  },

  applyDpiPreset: (preset) => {
    const curr = get().dpi;
    const next: DpiScales = {
      uiScale: preset.uiScale !== undefined ? clampDpi('uiScale', preset.uiScale) : curr.uiScale,
      iconSize:
        preset.iconSize !== undefined ? clampDpi('iconSize', preset.iconSize) : curr.iconSize,
      ribbon: preset.ribbon !== undefined ? clampDpi('ribbon', preset.ribbon) : curr.ribbon,
      sidebarFont:
        preset.sidebarFont !== undefined
          ? clampDpi('sidebarFont', preset.sidebarFont)
          : curr.sidebarFont,
      editorFont:
        preset.editorFont !== undefined
          ? clampDpi('editorFont', preset.editorFont)
          : curr.editorFont,
    };
    applyDpiVarsToDom(next);
    try {
      if (typeof window !== 'undefined') {
        window.localStorage.setItem(DPI_STORAGE_KEY, JSON.stringify(next));
      }
    } catch {
      // ignore
    }
    set({ dpi: next });
  },

  resetDpi: () => {
    const next = { ...DEFAULT_DPI };
    applyDpiVarsToDom(next);
    try {
      if (typeof window !== 'undefined') {
        window.localStorage.setItem(DPI_STORAGE_KEY, JSON.stringify(next));
      }
    } catch {
      // ignore
    }
    set({ dpi: next });
  },

  pushToast: (message, tone = 'info') => {
    const id = `t_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 6)}`;
    set((s) => ({ toasts: [...s.toasts.slice(-4), { id, message, tone }] }));
    setTimeout(() => get().dismissToast(id), 3200);
  },
  dismissToast: (id) => set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) })),
}));
