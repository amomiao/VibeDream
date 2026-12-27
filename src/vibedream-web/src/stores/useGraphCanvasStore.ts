import type {
  AppInitPayload,
  BTExecutionState,
  BehaviorTraceStep,
  CanvasEdgeIR,
  CanvasGraphIR,
  CanvasNodeIR,
  EdgeBranchKind,
  EdgeSemanticKind,
  ExecutionProgressEvent,
  GraphViewportIR,
  ModExecutionProfile,
  ModLoadIssue,
  ModManifest,
  NodePrototypeManifest,
  RecentProjectEntry,
  TemplatePackManifest,
  VibeProjectManifest,
  WorkspacePayload,
} from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { computeFitViewport } from '@/lib/canvasMath';
import { create } from 'zustand';

interface Snapshot {
  nodes: CanvasNodeIR[];
  edges: CanvasEdgeIR[];
}

export interface DraftEdgeState {
  sourceNodeId: string;
  sourceSlotId?: string;
  sourceBranch: EdgeBranchKind;
  semanticKind: EdgeSemanticKind;
  cursorWorldX: number;
  cursorWorldY: number;
}

let saveTimer: ReturnType<typeof setTimeout> | null = null;
let saveSeq = 0;

function cloneSnap(graph: CanvasGraphIR): Snapshot {
  return {
    nodes: structuredClone(graph.nodes),
    edges: structuredClone(graph.edges),
  };
}

interface GraphCanvasState {
  initialized: boolean;
  dataRootDir: string;
  defaultWorkspacesDir: string;
  workspaceRoot: string;
  projectFilePath: string;
  activeCanvasId: string;
  manifest: VibeProjectManifest | null;
  graph: CanvasGraphIR | null;
  allMods: ModManifest[];
  allTemplates: TemplatePackManifest[];
  modLoadIssues: ModLoadIssue[];
  enabledPrototypes: NodePrototypeManifest[];
  enabledProfiles: ModExecutionProfile[];
  recentProjects: RecentProjectEntry[];

  selectedNodeIds: string[];
  hoveredNodeId: string | null;
  selectedEdgeId: string | null;
  pulseNodeId: string | null;
  toolMode: 'select' | 'pan';
  showEdges: boolean;
  draftEdge: DraftEdgeState | null;
  savingState: 'saved' | 'saving';

  undoStack: Snapshot[];
  redoStack: Snapshot[];
  execLogs: Array<{ id: string; nodeId: string; line: string; ts: number }>;
  execProgressMap: Record<string, ExecutionProgressEvent>;
  execStartedAtMap: Record<string, number>;
  lastBtTrace: BehaviorTraceStep[];

  bootstrap: () => Promise<void>;
  applyWorkspacePayload: (payload: WorkspacePayload) => void;
  createWorkspace: (title: string, templateId: string, parentDir?: string) => Promise<void>;
  openWorkspace: (dir?: string) => Promise<void>;
  selectCanvas: (canvasId: string) => Promise<void>;
  createCanvas: (title: string, parentCanvasId?: string) => Promise<void>;
  mountTemplateCanvas: (
    templateId: string,
    title?: string,
    parentCanvasId?: string,
  ) => Promise<void>;
  renameCanvas: (canvasId: string, title: string) => Promise<void>;
  deleteCanvas: (canvasId: string) => Promise<void>;
  addCanvasAsModuleNode: (canvasId: string, x?: number, y?: number) => Promise<CanvasNodeIR | null>;
  setDataRootDirs: (dataRootDir: string, defaultWorkspacesDir?: string) => void;
  toggleModEnabled: (modId: string, enable: boolean) => Promise<void>;
  batchToggleModsEnabled: (modIds: string[], enable: boolean) => Promise<void>;
  reloadMods: () => Promise<void>;

  setViewport: (vp: GraphViewportIR) => void;
  fitViewport: (vw: number, vh: number) => void;
  focusNode: (nodeId: string, vw: number, vh: number) => void;
  setToolMode: (mode: 'select' | 'pan') => void;
  toggleShowEdges: () => void;

  setHoveredNode: (nodeId: string | null) => void;
  selectNodes: (ids: string[], append?: boolean) => void;
  selectEdge: (edgeId: string | null) => void;
  clearSelection: () => void;

  commitUndoPoint: () => void;
  undo: () => void;
  redo: () => void;

  addNodeFromPrototype: (
    prototypeId: string,
    x: number,
    y: number,
    title?: string,
  ) => Promise<CanvasNodeIR>;
  updateNode: (nodeId: string, patch: Partial<CanvasNodeIR>, recordUndo?: boolean) => void;
  upsertNode: (node: CanvasNodeIR) => void;
  moveNodes: (moves: Array<{ nodeId: string; x: number; y: number }>) => void;
  resizeNode: (nodeId: string, width: number, height: number) => void;
  deleteSelected: () => void;
  deleteNodeById: (nodeId: string) => void;

  setDraftEdge: (draft: DraftEdgeState | null) => void;
  connectEdge: (
    sourceNodeId: string,
    targetNodeId: string,
    opts?: {
      sourceSlotId?: string;
      targetSlotId?: string;
      semanticKind?: EdgeSemanticKind;
      branchKind?: EdgeBranchKind;
      label?: string;
    },
  ) => { ok: boolean; reason?: string };
  removeEdge: (edgeId: string) => void;

  runSingleNode: (nodeId: string) => Promise<{ succeeded: boolean; message: string }>;
  cancelSingleNode: (nodeId: string) => Promise<void>;
  runDagPipeline: () => Promise<{ executedCount: number; allSucceeded: boolean }>;
  runBehaviorFromNode: (nodeId: string) => Promise<BehaviorTraceStep[]>;
  selectTailResult: (nodeId: string, index: number) => void;
  selectTailOutputTab: (nodeId: string, outputIndex: number) => void;
  updateBlackboard: (key: string, value: string) => void;
  appendExecLog: (nodeId: string, line: string) => void;
  setExecProgress: (ev: ExecutionProgressEvent) => void;
  clearExecProgress: (nodeId: string) => void;
  syncExternalGraph: (graph: CanvasGraphIR) => void;
  autoLayoutCanvas: (direction?: 'LR' | 'TB', respectGroups?: boolean) => Promise<void>;
  setRecentProjects: (items: RecentProjectEntry[]) => void;
  saveNow: () => Promise<void>;
}

export const useGraphCanvasStore = create<GraphCanvasState>((set, get) => {
  const cancelPendingSave = () => {
    if (saveTimer) {
      clearTimeout(saveTimer);
      saveTimer = null;
    }
    ++saveSeq;
  };

  const scheduleSave = () => {
    set({ savingState: 'saving' });
    if (saveTimer) clearTimeout(saveTimer);
    const ticket = ++saveSeq;
    const expectedCanvasId = get().activeCanvasId;
    saveTimer = setTimeout(() => {
      saveTimer = null;
      const { graph, manifest, activeCanvasId } = get();
      if (!graph || !manifest || activeCanvasId !== expectedCanvasId) return;
      void invokeHost('ws.save', { graph, title: manifest.title })
        .then(() => {
          if (ticket === saveSeq) {
            set({ savingState: 'saved' });
          }
        })
        .catch(() => {
          if (ticket === saveSeq) {
            set({ savingState: 'saved' });
          }
        });
    }, 700);
  };

  return {
    initialized: false,
    dataRootDir: '',
    defaultWorkspacesDir: '',
    workspaceRoot: '',
    projectFilePath: '',
    activeCanvasId: '',
    manifest: null,
    graph: null,
    allMods: [],
    allTemplates: [],
    modLoadIssues: [],
    enabledPrototypes: [],
    enabledProfiles: [],
    recentProjects: [],

    selectedNodeIds: [],
    hoveredNodeId: null,
    selectedEdgeId: null,
    pulseNodeId: null,
    toolMode: 'select',
    showEdges: true,
    draftEdge: null,
    savingState: 'saved',

    undoStack: [],
    redoStack: [],
    execLogs: [],
    execProgressMap: {},
    execStartedAtMap: {},
    lastBtTrace: [],

    bootstrap: async () => {
      const res = await invokeHost<AppInitPayload>('app.init');
      set({
        initialized: true,
        dataRootDir: res.dataRootDir,
        defaultWorkspacesDir: res.defaultWorkspacesDir ?? '',
        allMods: res.mods ?? [],
        allTemplates: res.templates ?? [],
        modLoadIssues: res.modLoadIssues ?? [],
      });
      if (res.workspace) {
        get().applyWorkspacePayload(res.workspace);
      }
    },

    applyWorkspacePayload: (payload) =>
      set({
        workspaceRoot: payload.rootDir,
        projectFilePath: payload.projectFilePath ?? '',
        activeCanvasId: payload.activeCanvasId ?? payload.manifest.activeCanvasId ?? '',
        manifest: payload.manifest,
        graph: payload.graph,
        enabledPrototypes: payload.enabledPrototypes ?? [],
        enabledProfiles: payload.enabledProfiles ?? [],
        recentProjects: payload.recentProjects ?? [],
        selectedNodeIds: [],
        hoveredNodeId: null,
        selectedEdgeId: null,
        undoStack: [],
        redoStack: [],
        savingState: 'saved',
      }),

    createWorkspace: async (title, templateId, parentDir) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload>('ws.create', {
        title,
        templateId,
        ...(parentDir ? { parentDir } : {}),
      });
      if (ws) get().applyWorkspacePayload(ws);
    },

    openWorkspace: async (dir) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload | null>('ws.open', dir ? { dir } : {});
      if (ws) get().applyWorkspacePayload(ws);
    },

    selectCanvas: async (canvasId) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload>('canvas.select', {
        canvasId,
        graph: get().graph,
      });
      if (ws) get().applyWorkspacePayload(ws);
    },

    createCanvas: async (title, parentCanvasId) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload>('canvas.create', {
        title,
        parentCanvasId,
        graph: get().graph,
      });
      if (ws) get().applyWorkspacePayload(ws);
    },

    mountTemplateCanvas: async (templateId, title, parentCanvasId) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload>('canvas.mountTemplate', {
        templateId,
        title,
        parentCanvasId,
        graph: get().graph,
      });
      if (ws) get().applyWorkspacePayload(ws);
    },

    renameCanvas: async (canvasId, title) => {
      const ws = await invokeHost<WorkspacePayload>('canvas.rename', { canvasId, title });
      if (ws) get().applyWorkspacePayload(ws);
    },

    deleteCanvas: async (canvasId) => {
      cancelPendingSave();
      const ws = await invokeHost<WorkspacePayload>('canvas.delete', { canvasId });
      if (ws) get().applyWorkspacePayload(ws);
    },

    addCanvasAsModuleNode: async (canvasId, x = 220, y = 160) => {
      get().commitUndoPoint();
      const created = await invokeHost<CanvasNodeIR | null>('canvas.addAsModuleNode', {
        canvasId,
        x,
        y,
      });
      const g = get().graph;
      if (g && created) {
        set({
          graph: {
            ...g,
            nodes: [...g.nodes.filter((n) => n.nodeId !== created.nodeId), created],
          },
          selectedNodeIds: [created.nodeId],
          selectedEdgeId: null,
        });
      }
      return created;
    },

    setDataRootDirs: (dataRootDir, defaultWorkspacesDir) =>
      set((s) => ({
        dataRootDir,
        defaultWorkspacesDir: defaultWorkspacesDir ?? s.defaultWorkspacesDir,
      })),

    toggleModEnabled: async (modId, enable) => {
      const res = await invokeHost<{
        enabledMods: string[];
        enabledPrototypes: NodePrototypeManifest[];
        enabledProfiles?: ModExecutionProfile[];
      }>('mod.toggleEnable', { modId, enable });
      const curr = get().manifest;
      if (curr) {
        set({
          manifest: { ...curr, enabledMods: res.enabledMods },
          enabledPrototypes: res.enabledPrototypes,
          enabledProfiles: res.enabledProfiles ?? get().enabledProfiles,
        });
      }
    },

    batchToggleModsEnabled: async (modIds, enable) => {
      if (modIds.length === 0) return;
      const res = await invokeHost<{
        enabledMods: string[];
        enabledPrototypes: NodePrototypeManifest[];
        enabledProfiles?: ModExecutionProfile[];
      }>('mod.batchToggleEnable', { modIds, enable });
      const curr = get().manifest;
      if (curr) {
        set({
          manifest: { ...curr, enabledMods: res.enabledMods },
          enabledPrototypes: res.enabledPrototypes,
          enabledProfiles: res.enabledProfiles ?? get().enabledProfiles,
        });
      }
    },

    reloadMods: async () => {
      const res = await invokeHost<{
        mods: ModManifest[];
        templates: TemplatePackManifest[];
        modLoadIssues?: ModLoadIssue[];
        enabledMods: string[];
        enabledPrototypes: NodePrototypeManifest[];
        enabledProfiles?: ModExecutionProfile[];
      }>('mod.list');
      const curr = get().manifest;
      set({
        allMods: res.mods,
        allTemplates: res.templates,
        modLoadIssues: res.modLoadIssues ?? [],
        enabledPrototypes: res.enabledPrototypes,
        enabledProfiles: res.enabledProfiles ?? get().enabledProfiles,
        manifest: curr ? { ...curr, enabledMods: res.enabledMods } : curr,
      });
    },

    // 视野平移与缩放仅更新内存态，不触发磁盘保存，彻底消除滚轮/拖拽卡顿与频繁提示
    setViewport: (viewport) => {
      const g = get().graph;
      if (!g) return;
      set({ graph: { ...g, viewport } });
    },

    fitViewport: (vw, vh) => {
      const g = get().graph;
      if (!g) return;
      set({ graph: { ...g, viewport: computeFitViewport(g.nodes, vw, vh) } });
    },

    focusNode: (nodeId, vw, vh) => {
      const g = get().graph;
      if (!g) return;
      const n = g.nodes.find((x) => x.nodeId === nodeId);
      if (!n) return;
      const zoom = Math.max(0.8, Math.min(1.2, g.viewport.zoom));
      const cx = n.x + n.width / 2;
      const cy = n.y + n.height / 2;
      set({
        graph: {
          ...g,
          viewport: { zoom, x: vw / 2 - cx * zoom, y: vh / 2 - cy * zoom },
        },
        selectedNodeIds: [nodeId],
        selectedEdgeId: null,
        pulseNodeId: nodeId,
      });
      setTimeout(() => {
        if (get().pulseNodeId === nodeId) set({ pulseNodeId: null });
      }, 1400);
    },

    setToolMode: (toolMode) => set({ toolMode }),
    toggleShowEdges: () => set((s) => ({ showEdges: !s.showEdges })),
    setHoveredNode: (hoveredNodeId) => set({ hoveredNodeId }),

    selectNodes: (ids, append = false) =>
      set((s) => ({
        selectedNodeIds: append ? Array.from(new Set([...s.selectedNodeIds, ...ids])) : ids,
        selectedEdgeId: null,
      })),

    selectEdge: (selectedEdgeId) => set({ selectedEdgeId, selectedNodeIds: [] }),
    clearSelection: () => set({ selectedNodeIds: [], selectedEdgeId: null }),

    commitUndoPoint: () => {
      const g = get().graph;
      if (!g) return;
      set((s) => ({
        undoStack: [...s.undoStack.slice(-79), cloneSnap(g)],
        redoStack: [],
      }));
    },

    undo: () => {
      const { graph, undoStack, redoStack } = get();
      if (!graph || undoStack.length === 0) return;
      const prev = undoStack[undoStack.length - 1];
      set({
        graph: { ...graph, nodes: prev.nodes, edges: prev.edges },
        undoStack: undoStack.slice(0, -1),
        redoStack: [...redoStack.slice(-79), cloneSnap(graph)],
        selectedNodeIds: [],
        selectedEdgeId: null,
      });
      scheduleSave();
    },

    redo: () => {
      const { graph, undoStack, redoStack } = get();
      if (!graph || redoStack.length === 0) return;
      const next = redoStack[redoStack.length - 1];
      set({
        graph: { ...graph, nodes: next.nodes, edges: next.edges },
        undoStack: [...undoStack.slice(-79), cloneSnap(graph)],
        redoStack: redoStack.slice(0, -1),
        selectedNodeIds: [],
        selectedEdgeId: null,
      });
      scheduleSave();
    },

    addNodeFromPrototype: async (prototypeId, x, y, title) => {
      get().commitUndoPoint();
      const created = await invokeHost<CanvasNodeIR>('node.createFromPrototype', {
        prototypeId,
        x,
        y,
        title,
      });
      const g = get().graph;
      if (g) {
        set({
          graph: {
            ...g,
            nodes: [...g.nodes.filter((n) => n.nodeId !== created.nodeId), created],
          },
          selectedNodeIds: [created.nodeId],
          selectedEdgeId: null,
        });
      }
      return created;
    },

    updateNode: (nodeId, patch, recordUndo = false) => {
      const g = get().graph;
      if (!g) return;
      if (recordUndo) get().commitUndoPoint();
      set({
        graph: {
          ...g,
          nodes: g.nodes.map((n) =>
            n.nodeId === nodeId ? { ...n, ...patch, updatedAtMs: Date.now() } : n,
          ),
        },
      });
      scheduleSave();
    },

    upsertNode: (node) => {
      const g = get().graph;
      if (!g) return;
      const exists = g.nodes.some((n) => n.nodeId === node.nodeId);
      set({
        graph: {
          ...g,
          nodes: exists
            ? g.nodes.map((n) => (n.nodeId === node.nodeId ? node : n))
            : [...g.nodes, node],
        },
        selectedNodeIds: [node.nodeId],
        selectedEdgeId: null,
      });
    },

    moveNodes: (moves) => {
      const g = get().graph;
      if (!g) return;
      const map = new Map(moves.map((m) => [m.nodeId, m]));
      set({
        graph: {
          ...g,
          nodes: g.nodes.map((n) => {
            const m = map.get(n.nodeId);
            return m ? { ...n, x: Math.round(m.x), y: Math.round(m.y) } : n;
          }),
        },
      });
      scheduleSave();
    },

    resizeNode: (nodeId, width, height) => {
      const g = get().graph;
      if (!g) return;
      set({
        graph: {
          ...g,
          nodes: g.nodes.map((n) =>
            n.nodeId === nodeId
              ? {
                  ...n,
                  width: Math.max(120, Math.round(width)),
                  height: Math.max(110, Math.round(height)),
                }
              : n,
          ),
        },
      });
      scheduleSave();
    },

    deleteSelected: () => {
      const { graph, selectedNodeIds, selectedEdgeId } = get();
      if (!graph) return;
      if (selectedEdgeId) {
        get().removeEdge(selectedEdgeId);
        return;
      }
      if (selectedNodeIds.length === 0) return;
      get().commitUndoPoint();
      const setIds = new Set(selectedNodeIds);
      set({
        graph: {
          ...graph,
          nodes: graph.nodes.filter((n) => !setIds.has(n.nodeId)),
          edges: graph.edges.filter(
            (e) => !setIds.has(e.sourceNodeId) && !setIds.has(e.targetNodeId),
          ),
        },
        selectedNodeIds: [],
      });
      scheduleSave();
    },

    deleteNodeById: (nodeId) => {
      const g = get().graph;
      if (!g) return;
      get().commitUndoPoint();
      set({
        graph: {
          ...g,
          nodes: g.nodes.filter((n) => n.nodeId !== nodeId),
          edges: g.edges.filter((e) => e.sourceNodeId !== nodeId && e.targetNodeId !== nodeId),
        },
        selectedNodeIds: get().selectedNodeIds.filter((id) => id !== nodeId),
      });
      scheduleSave();
    },

    setDraftEdge: (draftEdge) => set({ draftEdge }),

    connectEdge: (sourceNodeId, targetNodeId, opts) => {
      const g = get().graph;
      if (!g) return { ok: false, reason: '未加载画布' };
      if (sourceNodeId === targetNodeId) return { ok: false, reason: '禁止连接到节点自身' };

      const target = g.nodes.find((n) => n.nodeId === targetNodeId);
      if (!target) return { ok: false, reason: '目标节点不存在' };

      // 严格遵循《节点设计.md》：FileContainer 为「仅发」节点，不可接收输入连线！
      if (target.portDirection === 'outputOnly' || target.primitiveKind === 'fileContainer') {
        return { ok: false, reason: `「${target.title}」属于仅发节点，不允许接入输入连线` };
      }

      const duplicate = g.edges.some(
        (e) =>
          e.sourceNodeId === sourceNodeId &&
          e.targetNodeId === targetNodeId &&
          (e.sourceSlotId ?? '') === (opts?.sourceSlotId ?? '') &&
          (e.targetSlotId ?? '') === (opts?.targetSlotId ?? ''),
      );
      if (duplicate) return { ok: false, reason: '已存在相同连线' };

      get().commitUndoPoint();
      const edge: CanvasEdgeIR = {
        edgeId: `edge_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 6)}`,
        sourceNodeId,
        sourceSlotId: opts?.sourceSlotId,
        targetNodeId,
        targetSlotId: opts?.targetSlotId,
        semanticKind: opts?.semanticKind ?? 'normal',
        branchKind: opts?.branchKind ?? 'default',
        label: opts?.label ?? '',
      };

      set({ graph: { ...g, edges: [...g.edges, edge] } });
      scheduleSave();
      return { ok: true };
    },

    removeEdge: (edgeId) => {
      const g = get().graph;
      if (!g) return;
      get().commitUndoPoint();
      set({
        graph: { ...g, edges: g.edges.filter((e) => e.edgeId !== edgeId) },
        selectedEdgeId: null,
      });
      scheduleSave();
    },

    // 执行结果仅合并运行态产物字段（绝不覆盖前端节点坐标/尺寸/连线/镜头，防止异步期间操作回退）
    runSingleNode: async (nodeId) => {
      const g = get().graph;
      if (!g) return { succeeded: false, message: '无活动画布' };
      const now = Date.now();
      set((s) => {
        const nextProg = { ...s.execProgressMap };
        delete nextProg[nodeId];
        return {
          execProgressMap: nextProg,
          execStartedAtMap: { ...s.execStartedAtMap, [nodeId]: now },
          execLogs: s.execLogs.filter((l) => l.nodeId !== nodeId),
        };
      });
      get().updateNode(nodeId, { executionState: 'running' });
      try {
        const res = await invokeHost<{
          succeeded: boolean;
          canceled?: boolean;
          stdout: string;
          stderr: string;
          graphPatchApplied?: boolean;
          graph: CanvasGraphIR;
        }>('exec.runNode', { nodeId, graph: get().graph });
        if (res.graph) {
          const live = get().graph;
          if (live) {
            const remoteMap = new Map(res.graph.nodes.map((n) => [n.nodeId, n]));
            const nextNodes = live.nodes.map((n) => {
              const r = remoteMap.get(n.nodeId);
              if (!r) return n;
              if (res.graphPatchApplied && r.primitiveKind === 'moduleContainer') {
                return {
                  ...n,
                  title: r.title,
                  summary: r.summary,
                  slots: r.slots,
                  configIrFilePath: r.configIrFilePath ?? n.configIrFilePath,
                  sourceRef: r.sourceRef ?? n.sourceRef,
                  updatedAtMs: r.updatedAtMs,
                };
              }
              return {
                ...n,
                executionState: r.executionState,
                execution: r.execution ?? n.execution,
                tailAttachment: r.tailAttachment ?? n.tailAttachment,
                tailHistory: r.tailHistory ?? n.tailHistory,
                activeTailIndex: r.activeTailIndex ?? n.activeTailIndex,
              };
            });
            let nextEdges = live.edges;
            if (res.graphPatchApplied) {
              const liveIds = new Set(live.nodes.map((n) => n.nodeId));
              for (const rn of res.graph.nodes) {
                if (!liveIds.has(rn.nodeId)) nextNodes.push(rn);
              }
              const liveEdgeIds = new Set(live.edges.map((e) => e.edgeId));
              nextEdges = [...live.edges];
              for (const re of res.graph.edges) {
                if (!liveEdgeIds.has(re.edgeId)) nextEdges.push(re);
              }
            }
            set({
              graph: {
                ...live,
                blackboard: res.graph.blackboard ?? live.blackboard,
                nodes: nextNodes,
                edges: nextEdges,
              },
            });
          }
        }
        return {
          succeeded: res.succeeded,
          message: res.succeeded
            ? res.stdout || '执行完成，已在右侧拉出小尾巴'
            : res.canceled
              ? '已手动停止节点执行'
              : res.stderr || '脚本执行失败',
        };
      } finally {
        get().clearExecProgress(nodeId);
      }
    },

    cancelSingleNode: async (nodeId) => {
      const res = await invokeHost<{ executionState?: BTExecutionState } | null>(
        'exec.cancelNode',
        { nodeId },
      );
      get().clearExecProgress(nodeId);
      set((s) => {
        if (!s.graph) return s;
        return {
          graph: {
            ...s.graph,
            nodes: s.graph.nodes.map((n) => {
              if (n.nodeId !== nodeId || n.executionState !== 'running') return n;
              const fallback: BTExecutionState =
                n.tailAttachment?.exitCode === 0 ? 'success' : 'aborted';
              return { ...n, executionState: res?.executionState ?? fallback };
            }),
          },
        };
      });
    },

    runDagPipeline: async () => {
      const res = await invokeHost<{
        executedCount: number;
        allSucceeded: boolean;
        graphPatchApplied?: boolean;
        graph: CanvasGraphIR;
      }>('exec.runDag', { graph: get().graph });
      if (res.graph) {
        const live = get().graph;
        if (live) {
          const remoteMap = new Map(res.graph.nodes.map((n) => [n.nodeId, n]));
          const nextNodes = live.nodes.map((n) => {
            const r = remoteMap.get(n.nodeId);
            if (!r) return n;
            if (res.graphPatchApplied && r.primitiveKind === 'moduleContainer') {
              return {
                ...n,
                title: r.title,
                summary: r.summary,
                slots: r.slots,
                configIrFilePath: r.configIrFilePath ?? n.configIrFilePath,
                sourceRef: r.sourceRef ?? n.sourceRef,
                updatedAtMs: r.updatedAtMs,
              };
            }
            return {
              ...n,
              executionState: r.executionState,
              execution: r.execution ?? n.execution,
              tailAttachment: r.tailAttachment ?? n.tailAttachment,
              tailHistory: r.tailHistory ?? n.tailHistory,
              activeTailIndex: r.activeTailIndex ?? n.activeTailIndex,
            };
          });
          let nextEdges = live.edges;
          if (res.graphPatchApplied) {
            const liveIds = new Set(live.nodes.map((n) => n.nodeId));
            for (const rn of res.graph.nodes) {
              if (!liveIds.has(rn.nodeId)) nextNodes.push(rn);
            }
            const liveEdgeIds = new Set(live.edges.map((e) => e.edgeId));
            nextEdges = [...live.edges];
            for (const re of res.graph.edges) {
              if (!liveEdgeIds.has(re.edgeId)) nextEdges.push(re);
            }
          }
          set({
            graph: {
              ...live,
              blackboard: res.graph.blackboard ?? live.blackboard,
              nodes: nextNodes,
              edges: nextEdges,
            },
          });
        }
      }
      return { executedCount: res.executedCount, allSucceeded: res.allSucceeded };
    },

    runBehaviorFromNode: async (nodeId) => {
      const res = await invokeHost<{ trace: BehaviorTraceStep[]; graph: CanvasGraphIR }>(
        'bt.runFromNode',
        { nodeId, graph: get().graph },
      );
      if (res.graph) {
        const live = get().graph;
        if (live) {
          const remoteMap = new Map(res.graph.nodes.map((n) => [n.nodeId, n]));
          set({
            graph: {
              ...live,
              blackboard: res.graph.blackboard ?? live.blackboard,
              nodes: live.nodes.map((n) => {
                const r = remoteMap.get(n.nodeId);
                return r ? { ...n, executionState: r.executionState } : n;
              }),
            },
            lastBtTrace: res.trace ?? [],
          });
        }
      }
      return res.trace ?? [];
    },

    selectTailResult: (nodeId, index) => {
      const g = get().graph;
      if (!g) return;
      const target = g.nodes.find((n) => n.nodeId === nodeId);
      const history = target?.tailHistory ?? [];
      if (!target || index < 0 || index >= history.length) return;
      const picked = history[index];
      set({
        graph: {
          ...g,
          nodes: g.nodes.map((n) =>
            n.nodeId === nodeId
              ? { ...n, activeTailIndex: index, tailAttachment: picked, updatedAtMs: Date.now() }
              : n,
          ),
        },
      });
      scheduleSave();
    },

    selectTailOutputTab: (nodeId, outputIndex) => {
      const g = get().graph;
      if (!g) return;
      const target = g.nodes.find((n) => n.nodeId === nodeId);
      const tail = target?.tailAttachment;
      const outputs = tail?.outputs ?? [];
      if (!target || !tail || outputIndex < 0 || outputIndex >= outputs.length) return;
      const out = outputs[outputIndex];
      const updatedTail = {
        ...tail,
        activeOutputIndex: outputIndex,
        outputKind: out.outputKind || tail.outputKind,
        fileRelativePath: out.fileRelativePath ?? tail.fileRelativePath,
        mimeType: out.mimeType ?? tail.mimeType,
        textPreview: out.textPreview ?? tail.textPreview,
      };
      set({
        graph: {
          ...g,
          nodes: g.nodes.map((n) => {
            if (n.nodeId !== nodeId) return n;
            const nextHistory = (n.tailHistory ?? []).map((h, i) =>
              i === (n.activeTailIndex ?? -1) ? updatedTail : h,
            );
            return {
              ...n,
              tailAttachment: updatedTail,
              tailHistory: nextHistory.length > 0 ? nextHistory : n.tailHistory,
              updatedAtMs: Date.now(),
            };
          }),
        },
      });
      scheduleSave();
    },

    updateBlackboard: (key, value) => {
      const g = get().graph;
      if (!g || !key.trim()) return;
      set({
        graph: { ...g, blackboard: { ...g.blackboard, [key.trim()]: value } },
      });
      scheduleSave();
    },

    appendExecLog: (nodeId, line) =>
      set((s) => ({
        execLogs: [
          ...s.execLogs.slice(-600),
          { id: `l_${Date.now()}_${Math.random()}`, nodeId, line, ts: Date.now() },
        ],
      })),

    setExecProgress: (ev) =>
      set((s) => ({
        execProgressMap: {
          ...s.execProgressMap,
          [ev.nodeId]: ev,
        },
        execStartedAtMap:
          ev.nodeId in s.execStartedAtMap
            ? s.execStartedAtMap
            : { ...s.execStartedAtMap, [ev.nodeId]: Date.now() },
      })),

    clearExecProgress: (nodeId) =>
      set((s) => {
        if (!(nodeId in s.execProgressMap) && !(nodeId in s.execStartedAtMap)) return s;
        const next = { ...s.execProgressMap };
        delete next[nodeId];
        const nextStart = { ...s.execStartedAtMap };
        delete nextStart[nodeId];
        return { execProgressMap: next, execStartedAtMap: nextStart };
      }),

    syncExternalGraph: (incoming) =>
      set((s) => ({
        graph: {
          ...incoming,
          viewport: s.graph?.viewport ?? incoming.viewport,
        },
      })),

    autoLayoutCanvas: async (direction = 'LR', respectGroups = true) => {
      const curr = get().graph;
      if (!curr) return;
      get().commitUndoPoint();
      const res = await invokeHost<{ ok: boolean; graph?: CanvasGraphIR }>('canvas.autoLayout', {
        graph: curr,
        direction,
        respectGroups,
      });
      if (res?.graph) {
        const posMap = new Map(res.graph.nodes.map((n) => [n.nodeId, n]));
        set((s) => {
          if (!s.graph) return s;
          return {
            graph: {
              ...s.graph,
              nodes: s.graph.nodes.map((n) => {
                const updated = posMap.get(n.nodeId);
                return updated
                  ? {
                      ...n,
                      x: updated.x,
                      y: updated.y,
                      width: updated.width,
                      height: updated.height,
                    }
                  : n;
              }),
            },
            savingState: 'saved',
          };
        });
      }
    },

    setRecentProjects: (recentProjects) => set({ recentProjects }),

    saveNow: async () => {
      const { graph, manifest } = get();
      if (!graph || !manifest) return;
      set({ savingState: 'saving' });
      await invokeHost('ws.save', { graph, title: manifest.title });
      set({ savingState: 'saved' });
    },
  };
});
