import type {
  AppInitPayload,
  CanvasGraphIR,
  CanvasNodeIR,
  ModManifest,
  TemplatePackManifest,
  WorkspacePayload,
} from '@/bridge/contractTypes';

interface WebView2Host {
  postMessage: (message: unknown) => void;
  addEventListener: (event: 'message', handler: (e: { data: unknown }) => void) => void;
}

function getWebView(): WebView2Host | null {
  if (typeof window === 'undefined') return null;
  const w = window as unknown as { chrome?: { webview?: WebView2Host } };
  return w.chrome?.webview ?? null;
}

export function isRunningInWebView2(): boolean {
  return getWebView() !== null;
}

export function resolveLocalAssetUrl(relativePath?: string, maxWidth?: number): string {
  if (!relativePath) return '';
  if (
    relativePath.startsWith('data:') ||
    relativePath.startsWith('http://') ||
    relativePath.startsWith('https://') ||
    relativePath.startsWith('vibedream://')
  ) {
    return relativePath;
  }
  const normalized = relativePath.replace(/\\/g, '/').replace(/^\/+/, '');
  const suffix = maxWidth && maxWidth >= 64 ? `?w=${Math.round(maxWidth)}` : '';
  return `vibedream://asset/${encodeURI(normalized)}${suffix}`;
}

type EventListenerFn = (payload: unknown) => void;

const DEFAULT_IPC_TIMEOUT_MS = 30_000;
const NO_TIMEOUT_METHODS = new Set<string>([
  'exec.runNode',
  'exec.runDag',
  'ws.open',
  'ws.exportZip',
  'ws.importZip',
  'ws.pickFolder',
  'ws.pickFile',
  'file.pickAndBindNode',
  'mod.installZip',
  'settings.switchDataRoot',
]);

const pendingMap = new Map<
  string,
  {
    resolve: (v: unknown) => void;
    reject: (err: Error) => void;
    timer?: ReturnType<typeof setTimeout>;
  }
>();
const eventListeners = new Map<string, Set<EventListenerFn>>();
let initialized = false;
let seq = 1;

function ensureWebViewListener() {
  if (initialized) return;
  const wv = getWebView();
  if (!wv) return;
  initialized = true;

  wv.addEventListener('message', (e) => {
    let raw: unknown;
    try {
      raw = typeof e.data === 'string' ? JSON.parse(e.data) : e.data;
    } catch {
      return;
    }
    if (!raw || typeof raw !== 'object') return;
    const msg = raw as Record<string, unknown>;

    if (typeof msg.event === 'string') {
      const listeners = eventListeners.get(msg.event);
      if (listeners) {
        for (const fn of listeners) fn(msg.payload);
      }
      return;
    }

    if (typeof msg.id === 'string') {
      const pending = pendingMap.get(msg.id);
      if (!pending) return;
      if (pending.timer) clearTimeout(pending.timer);
      pendingMap.delete(msg.id);
      if (msg.ok) {
        pending.resolve(msg.result);
      } else {
        pending.reject(new Error(String(msg.error ?? 'IPC 调用失败')));
      }
    }
  });
}

export function subscribeHostEvent(eventName: string, listener: EventListenerFn): () => void {
  ensureWebViewListener();
  let set = eventListeners.get(eventName);
  if (!set) {
    set = new Set();
    eventListeners.set(eventName, set);
  }
  set.add(listener);
  return () => {
    set?.delete(listener);
  };
}

export async function invokeHost<T = unknown>(
  method: string,
  params: Record<string, unknown> = {},
  options?: { timeoutMs?: number },
): Promise<T> {
  const wv = getWebView();
  if (!wv) {
    return handleBrowserFallback<T>(method, params);
  }

  ensureWebViewListener();
  const id = `rpc_${Date.now().toString(36)}_${seq++}`;
  const effectiveTimeout =
    options?.timeoutMs !== undefined
      ? options.timeoutMs
      : NO_TIMEOUT_METHODS.has(method)
        ? 0
        : DEFAULT_IPC_TIMEOUT_MS;

  return new Promise<T>((resolve, reject) => {
    const timer =
      effectiveTimeout > 0
        ? setTimeout(() => {
            if (!pendingMap.has(id)) return;
            pendingMap.delete(id);
            reject(new Error(`IPC 调用超时 (${method}, ${effectiveTimeout}ms)`));
          }, effectiveTimeout)
        : undefined;

    pendingMap.set(id, {
      resolve: (v) => resolve(v as T),
      reject,
      timer,
    });
    wv.postMessage({ id, method, params });
  });
}

/** 仅供单元测试重置 IPC 桥内部状态 */
export function __resetIpcBridgeForTest() {
  for (const entry of pendingMap.values()) {
    if (entry.timer) clearTimeout(entry.timer);
  }
  pendingMap.clear();
  eventListeners.clear();
  initialized = false;
}

// =========================================================================
// Browser-only Dev Fallback (lets Vite dev / preview run cleanly outside WPF)
// =========================================================================

const FALLBACK_MODS: ModManifest[] = [
  {
    modId: 'core',
    name: 'VibeDream Core 核心原语包',
    version: '2.0.0',
    author: 'VibeDream',
    description: '硬编码支持的 4 大基础容器原语与行为节点。',
    isCore: true,
    rootDirectory: 'core',
    tags: ['core'],
    nodes: [
      {
        prototypeId: 'core.text',
        modId: 'core',
        displayName: '文字节点',
        description: '收 | 发；字号缩放与双击详细编辑',
        category: '基础节点',
        extends: 'textContainer',
        flowMode: 'pipelineDag',
        portDirection: 'inputOutput',
        accentColor: '#38BDF8',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: [],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.file.text',
        modId: 'core',
        displayName: '文本文件',
        description: '仅发；绑定本地文本文件',
        category: '文件节点',
        extends: 'fileContainer',
        flowMode: 'pipelineDag',
        portDirection: 'outputOnly',
        accentColor: '#60A5FA',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: ['.txt', '.md'],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.file.image',
        modId: 'core',
        displayName: '图片文件',
        description: '仅发；本地图片预览',
        category: '文件节点',
        extends: 'fileContainer',
        flowMode: 'pipelineDag',
        portDirection: 'outputOnly',
        accentColor: '#34D399',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: ['.png', '.jpg'],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.file.video',
        modId: 'core',
        displayName: '视频文件',
        description: '仅发；小窗播放视频',
        category: '文件节点',
        extends: 'fileContainer',
        flowMode: 'pipelineDag',
        portDirection: 'outputOnly',
        accentColor: '#A78BFA',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: ['.mp4', '.webm'],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.file.audio',
        modId: 'core',
        displayName: '音乐文件',
        description: '仅发；声波波形预览与播放',
        category: '文件节点',
        extends: 'fileContainer',
        flowMode: 'pipelineDag',
        portDirection: 'outputOnly',
        accentColor: '#FBBF24',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: ['.mp3', '.wav'],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.execution',
        modId: 'core',
        displayName: '执行节点',
        description: '可配置收|发；.bat/.ps1 IO，执行后右侧拉出小尾巴',
        category: '执行与流程',
        extends: 'executionContainer',
        flowMode: 'pipelineDag',
        portDirection: 'inputOutput',
        accentColor: '#4F8CFF',
        allowTailAttachment: true,
        expandable: false,
        autoMatchExtensions: [],
        slots: [
          {
            slotId: 'in_text',
            name: '输入文本',
            direction: 'input',
            dataType: 'String',
            acceptTypes: ['text', 'any'],
            edgeSemantic: 'normal',
          },
        ],
        scriptKind: 'powerShell',
        inlineScript: 'Write-Output "Hello from VibeDream Execution Node"',
      },
      {
        prototypeId: 'core.module',
        modId: 'core',
        displayName: '模块节点',
        description: '文本大头 + 下缀 ConfigIR 矮窄条目',
        category: '结构与架构',
        extends: 'moduleContainer',
        flowMode: 'none',
        portDirection: 'inputOutput',
        accentColor: '#06B6D4',
        allowTailAttachment: false,
        expandable: true,
        autoMatchExtensions: [],
        slots: [],
        scriptKind: 'powerShell',
      },
      {
        prototypeId: 'core.behavior',
        modId: 'core',
        displayName: '条件节点',
        description: '兼容旧版行为节点',
        category: '行为树/兼容',
        extends: 'behaviorContainer',
        flowMode: 'behaviorTree',
        portDirection: 'inputOutput',
        accentColor: '#FACC15',
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: [],
        slots: [],
        scriptKind: 'powerShell',
        defaultBehaviorKind: 'condition',
      },
      ...(
        [
          ['core.bt.sequence', '顺序 Sequence', '行为树/组合', '#38BDF8', 'sequence'],
          ['core.bt.selector', '选择 Selector', '行为树/组合', '#34D399', 'selector'],
          [
            'core.bt.reactive_sequence',
            '响应顺序 ReactiveSequence',
            '行为树/组合',
            '#38BDF8',
            'reactiveSequence',
          ],
          [
            'core.bt.reactive_selector',
            '响应选择 ReactiveSelector',
            '行为树/组合',
            '#34D399',
            'reactiveSelector',
          ],
          ['core.bt.parallel', '并行 Parallel', '行为树/组合', '#A78BFA', 'parallel'],
          ['core.bt.inverter', '取反 Inverter', '行为树/修饰', '#FB923C', 'inverter'],
          ['core.bt.succeeder', '恒成功 Succeeder', '行为树/修饰', '#FB923C', 'succeeder'],
          ['core.bt.failer', '恒失败 Failer', '行为树/修饰', '#FB923C', 'failer'],
          ['core.bt.repeater', '重复 Repeater', '行为树/修饰', '#FB923C', 'repeater'],
          ['core.bt.cooldown', '冷却 Cooldown', '行为树/修饰', '#FB923C', 'cooldown'],
          ['core.bt.timeout', '超时 Timeout', '行为树/修饰', '#FB923C', 'timeout'],
          ['core.bt.condition', '条件 Condition', '行为树/叶子', '#FACC15', 'condition'],
          ['core.bt.action', '动作 Action', '行为树/叶子', '#2DD4BF', 'action'],
          ['core.bt.subtree', '子树 SubTree', '行为树/叶子', '#F472B6', 'subTree'],
        ] as const
      ).map(([id, name, cat, color, kind]) => ({
        prototypeId: id,
        modId: 'core',
        displayName: name,
        description: `${cat} · Momos.BehaviorTree`,
        category: cat,
        extends: 'behaviorContainer' as const,
        flowMode: 'behaviorTree' as const,
        portDirection: 'inputOutput' as const,
        accentColor: color,
        allowTailAttachment: false,
        expandable: false,
        autoMatchExtensions: [],
        slots: [],
        scriptKind: 'powerShell' as const,
        defaultBehaviorKind: kind,
      })),
    ],
  },
  {
    modId: 'text-alchemy',
    name: '文本炼金术 (自定义测试模组)',
    version: '1.0.0',
    author: '1号员工 · 织梦',
    description: '测试模组系统：提供词频统计与格式转换两个 .ps1 执行节点。',
    isCore: false,
    rootDirectory: 'mods/text-alchemy',
    tags: ['test-mod'],
    nodes: [
      {
        prototypeId: 'text-alchemy.word_stats',
        modId: 'text-alchemy',
        displayName: '文本字数与词频分析',
        description: '统计上游文本字符数与词元数并拉出报告小尾巴',
        category: '文本炼金术',
        extends: 'executionContainer',
        flowMode: 'pipelineDag',
        portDirection: 'inputOutput',
        accentColor: '#10B981',
        allowTailAttachment: true,
        expandable: false,
        autoMatchExtensions: [],
        slots: [
          {
            slotId: 'source_text',
            name: '源文本',
            direction: 'input',
            dataType: 'String',
            acceptTypes: ['text'],
            edgeSemantic: 'normal',
          },
        ],
        scriptKind: 'powerShell',
      },
    ],
  },
];

const FALLBACK_TEMPLATES: TemplatePackManifest[] = [
  {
    templateId: 'text-alchemy-demo',
    name: '文本炼金术演示整合包',
    description: '自动启用 text-alchemy 测试模组，体验脚本执行与小尾巴。',
    category: '模组测试',
    requiredMods: ['core', 'text-alchemy'],
    seedNodes: [],
    seedEdges: [],
  },
  {
    templateId: 'blank',
    name: '空白通用工作台',
    description: '仅加载 Core 核心原语包。',
    category: '基础模板',
    requiredMods: ['core'],
    seedNodes: [],
    seedEdges: [],
  },
];

const fallbackWorkspace: WorkspacePayload = {
  rootDir: 'C:\\Users\\Documents\\VibeDream\\workspaces\\DevPreview',
  projectFilePath: 'C:\\Users\\Documents\\VibeDream\\workspaces\\DevPreview\\DevPreview.vibedream',
  activeCanvasId: 'canvas_main',
  manifest: {
    schemaVersion: 3,
    projectId: 'proj_dev',
    title: '示例工作台',
    description: '前端开发模式回退工作区',
    templateId: 'text-alchemy-demo',
    enabledMods: ['core', 'text-alchemy'],
    activeCanvasId: 'canvas_main',
    canvases: [
      {
        canvasId: 'canvas_main',
        title: '主画布',
        relativePath: 'canvases/canvas_main.json',
        createdAtMs: Date.now(),
        updatedAtMs: Date.now(),
        children: [],
      },
    ],
    createdAtMs: Date.now(),
    updatedAtMs: Date.now(),
  },
  graph: {
    schemaVersion: 2,
    graphId: 'graph_dev',
    viewport: { x: 100, y: 80, zoom: 0.9 },
    blackboard: { ready: 'true', hp: '85' },
    nodes: [
      {
        nodeId: 'n_text',
        modId: 'core',
        prototypeId: 'core.text',
        primitiveKind: 'textContainer',
        fileSubKind: 'generic',
        flowMode: 'pipelineDag',
        portDirection: 'inputOutput',
        title: '文本1',
        summary: '文字节点示例',
        textContent: '双击编辑文本，悬浮展示 B 态句柄与改名，选中唤起 C 态悬浮框！',
        x: 60,
        y: 120,
        width: 260,
        height: 180,
        borderColor: '',
        accentColor: '#38BDF8',
        fontSize: 13,
        isFileDirty: false,
        isExpanded: false,
        moduleViewMode: 'asClassShowMembers',
        slots: [],
        executionState: 'inactive',
        createdAtMs: Date.now(),
        updatedAtMs: Date.now(),
      },
      {
        nodeId: 'n_exec',
        modId: 'text-alchemy',
        prototypeId: 'text-alchemy.word_stats',
        primitiveKind: 'executionContainer',
        fileSubKind: 'generic',
        flowMode: 'pipelineDag',
        portDirection: 'inputOutput',
        title: '文本字数与词频分析',
        summary: '执行后右侧拉出小尾巴',
        textContent: '',
        x: 420,
        y: 115,
        width: 300,
        height: 190,
        borderColor: '',
        accentColor: '#10B981',
        fontSize: 13,
        isFileDirty: false,
        isExpanded: false,
        moduleViewMode: 'asClassShowMembers',
        slots: [
          {
            slotId: 'source_text',
            name: '源文本',
            dataType: 'String',
            allowInput: true,
            allowOutput: false,
            acceptTypes: ['text'],
            preferredEdgeSemantic: 'normal',
          },
        ],
        execution: {
          scriptKind: 'powerShell',
          scriptContent: 'Write-Output "Demo"',
          timeoutMs: 30000,
          lastStdout: '',
          lastStderr: '',
          lastExitCode: 0,
        },
        executionState: 'inactive',
        createdAtMs: Date.now(),
        updatedAtMs: Date.now(),
      },
    ],
    edges: [
      {
        edgeId: 'e_1',
        sourceNodeId: 'n_text',
        targetNodeId: 'n_exec',
        targetSlotId: 'source_text',
        semanticKind: 'normal',
        branchKind: 'default',
        label: '',
      },
    ],
  },
  enabledPrototypes: [...FALLBACK_MODS[0].nodes, ...FALLBACK_MODS[1].nodes],
  recentProjects: [],
};

async function handleBrowserFallback<T>(
  method: string,
  params: Record<string, unknown>,
): Promise<T> {
  switch (method) {
    case 'app.init': {
      const payload: AppInitPayload = {
        dataRootDir: 'C:\\Users\\Documents\\VibeDream',
        defaultDataRootDir: 'C:\\Users\\Documents\\VibeDream',
        defaultWorkspacesDir: 'C:\\Users\\Documents\\VibeDream\\workspaces',
        settings: {
          closeToTray: false,
          theme: 'dark',
          ribbonMode: 'classic',
          recentProjects: [],
        },
        mods: FALLBACK_MODS,
        templates: FALLBACK_TEMPLATES,
        modLoadIssues: [],
        workspace: fallbackWorkspace,
      };
      return payload as T;
    }
    case 'ws.pickFolder':
      return { path: null } as T;
    case 'canvas.create': {
      const cid = `canvas_${Date.now().toString(36)}_${seq++}`;
      const title = String(params.title ?? '新画布');
      fallbackWorkspace.manifest.canvases = [
        ...(fallbackWorkspace.manifest.canvases ?? []),
        {
          canvasId: cid,
          title,
          relativePath: `canvases/${cid}.json`,
          createdAtMs: Date.now(),
          updatedAtMs: Date.now(),
          children: [],
        },
      ];
      fallbackWorkspace.activeCanvasId = cid;
      fallbackWorkspace.manifest.activeCanvasId = cid;
      fallbackWorkspace.graph = { ...fallbackWorkspace.graph, graphId: cid, nodes: [], edges: [] };
      return fallbackWorkspace as T;
    }
    case 'canvas.select':
    case 'canvas.rename':
    case 'canvas.delete':
      return fallbackWorkspace as T;
    case 'ws.save': {
      if (params.graph) fallbackWorkspace.graph = params.graph as CanvasGraphIR;
      if (typeof params.title === 'string') fallbackWorkspace.manifest.title = params.title;
      return { saved: true, updatedAtMs: Date.now() } as T;
    }
    case 'node.createFromPrototype': {
      const protoId = String(params.prototypeId ?? 'core.text');
      const proto =
        fallbackWorkspace.enabledPrototypes.find((p) => p.prototypeId === protoId) ??
        FALLBACK_MODS[0].nodes[0];
      const created: CanvasNodeIR = {
        nodeId: `node_${Date.now().toString(36)}_${seq++}`,
        modId: proto.modId,
        prototypeId: proto.prototypeId,
        primitiveKind: proto.extends,
        fileSubKind: proto.prototypeId.includes('audio')
          ? 'audio'
          : proto.prototypeId.includes('video')
            ? 'video'
            : proto.prototypeId.includes('image')
              ? 'image'
              : 'text',
        flowMode: proto.flowMode,
        portDirection: proto.portDirection,
        title: String(params.title ?? proto.displayName),
        summary: proto.description,
        textContent: proto.extends === 'textContainer' ? '双击编辑文本...' : '',
        x: Number(params.x ?? 180),
        y: Number(params.y ?? 160),
        width: 300,
        height: 190,
        borderColor: '',
        accentColor: proto.accentColor,
        fontSize: 13,
        isFileDirty: false,
        isExpanded: false,
        moduleViewMode: 'asClassShowMembers',
        slots: proto.slots.map((s) => ({
          slotId: s.slotId,
          name: s.name,
          dataType: s.dataType,
          allowInput: s.direction !== 'output',
          allowOutput: s.direction !== 'input',
          acceptTypes: s.acceptTypes,
          preferredEdgeSemantic: s.edgeSemantic,
        })),
        execution:
          proto.extends === 'executionContainer'
            ? {
                scriptKind: proto.scriptKind,
                scriptContent: proto.inlineScript ?? '',
                timeoutMs: 30000,
                lastStdout: '',
                lastStderr: '',
                lastExitCode: 0,
              }
            : undefined,
        behavior:
          proto.extends === 'behaviorContainer'
            ? {
                controlKind: proto.defaultBehaviorKind ?? 'condition',
                intentExpression: '检查黑板 ready == true',
                blackboardKey: 'ready',
                compareOp: 'eq',
                compareValue: 'true',
              }
            : undefined,
        executionState: 'inactive',
        createdAtMs: Date.now(),
        updatedAtMs: Date.now(),
      };
      fallbackWorkspace.graph.nodes.push(created);
      return created as T;
    }
    case 'exec.runNode': {
      const nodeId = String(params.nodeId ?? '');
      const graph = (params.graph as CanvasGraphIR) ?? fallbackWorkspace.graph;
      const target = graph.nodes.find((n) => n.nodeId === nodeId);
      if (target) {
        target.executionState = 'success';
        const nextIdx = (target.tailHistory?.length ?? 0) + 1;
        const tail = {
          tailId: `tail_${target.nodeId}_${Date.now().toString(36)}`,
          title: `${target.title} #${nextIdx}`,
          outputKind: 'text',
          textPreview: `第 ${nextIdx} 次生成结果（${new Date().toLocaleTimeString()}）\n配置: ${target.execution?.configProfileName || target.execution?.modelPresetId || 'default'}`,
          exitCode: 0,
          updatedAtMs: Date.now(),
        };
        const history = [...(target.tailHistory ?? []), tail].slice(-20);
        target.tailHistory = history;
        target.activeTailIndex = history.length - 1;
        target.tailAttachment = tail;
      }
      return { succeeded: true, exitCode: 0, stdout: 'OK', stderr: '', graph } as T;
    }
    case 'mod.toggleEnable': {
      const modId = String(params.modId ?? '');
      const enable = Boolean(params.enable);
      if (enable && !fallbackWorkspace.manifest.enabledMods.includes(modId)) {
        fallbackWorkspace.manifest.enabledMods.push(modId);
      } else if (!enable) {
        fallbackWorkspace.manifest.enabledMods = fallbackWorkspace.manifest.enabledMods.filter(
          (m) => m !== modId,
        );
      }
      fallbackWorkspace.enabledPrototypes = FALLBACK_MODS.filter(
        (m) => m.isCore || fallbackWorkspace.manifest.enabledMods.includes(m.modId),
      ).flatMap((m) => m.nodes);
      return {
        enabledMods: fallbackWorkspace.manifest.enabledMods,
        enabledPrototypes: fallbackWorkspace.enabledPrototypes,
      } as T;
    }
    case 'mod.batchToggleEnable': {
      const modIds = Array.isArray(params.modIds) ? params.modIds.map(String) : [];
      const enable = Boolean(params.enable);
      for (const modId of modIds) {
        if (modId.toLowerCase() === 'core') continue;
        if (enable && !fallbackWorkspace.manifest.enabledMods.includes(modId)) {
          fallbackWorkspace.manifest.enabledMods.push(modId);
        } else if (!enable) {
          fallbackWorkspace.manifest.enabledMods = fallbackWorkspace.manifest.enabledMods.filter(
            (m) => m !== modId,
          );
        }
      }
      fallbackWorkspace.enabledPrototypes = FALLBACK_MODS.filter(
        (m) => m.isCore || fallbackWorkspace.manifest.enabledMods.includes(m.modId),
      ).flatMap((m) => m.nodes);
      return {
        enabledMods: fallbackWorkspace.manifest.enabledMods,
        enabledPrototypes: fallbackWorkspace.enabledPrototypes,
      } as T;
    }
    case 'mod.list':
      return {
        mods: FALLBACK_MODS,
        templates: FALLBACK_TEMPLATES,
        modLoadIssues: [],
        enabledMods: fallbackWorkspace.manifest.enabledMods,
        enabledPrototypes: fallbackWorkspace.enabledPrototypes,
      } as T;
    case 'mod.revealDir':
      return { opened: false, path: 'mods/' } as T;
    case 'agent.explainGraph':
      return {
        summary: `# ${fallbackWorkspace.manifest.title}\n- 节点数: ${fallbackWorkspace.graph.nodes.length}`,
      } as T;
    default:
      return {} as T;
  }
}
