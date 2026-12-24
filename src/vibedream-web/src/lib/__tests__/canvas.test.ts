import type { CanvasNodeIR } from '@/bridge/contractTypes';
import {
  MAX_ZOOM,
  MIN_ZOOM,
  buildBezierPath,
  computeBounds,
  computeFitViewport,
  computeMediaLockedSize,
  computeSnapAlignment,
  rectsIntersect,
  screenToWorld,
  worldToScreen,
  zoomAtPoint,
} from '@/lib/canvasMath';
import { evaluateCanvasEdgeUsage } from '@/lib/edgeUsage';
import {
  BUILTIN_EXECUTION_PRESETS,
  computeRecommendedTimeoutMs,
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
} from '@/lib/executionPresets';
import { buildNodeCatalogTree } from '@/lib/nodeCatalogTree';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { describe, expect, it } from 'vitest';

function makeNode(partial: Partial<CanvasNodeIR>): CanvasNodeIR {
  return {
    nodeId: partial.nodeId ?? 'n1',
    prototypeId: partial.prototypeId ?? 'core.text',
    modId: partial.modId ?? 'core',
    primitiveKind: partial.primitiveKind ?? 'textContainer',
    fileSubKind: partial.fileSubKind ?? 'generic',
    flowMode: partial.flowMode ?? 'none',
    portDirection: partial.portDirection ?? 'inputOutput',
    title: partial.title ?? 'Node',
    summary: partial.summary ?? '',
    x: partial.x ?? 0,
    y: partial.y ?? 0,
    width: partial.width ?? 280,
    height: partial.height ?? 160,
    borderColor: partial.borderColor ?? '',
    accentColor: '#38BDF8',
    fontSize: 13,
    textContent: '',
    isFileDirty: false,
    isExpanded: true,
    moduleViewMode: 'asClassShowMembers',
    executionState: 'inactive',
    slots: [],
    createdAtMs: Date.now(),
    updatedAtMs: Date.now(),
    ...partial,
  };
}

describe('canvasMath', () => {
  it('round-trips screenToWorld and worldToScreen accurately', () => {
    const vp = { x: 140, y: -60, zoom: 1.5 };
    const rect = { left: 20, top: 80 };
    const world = screenToWorld(320, 260, rect, vp);
    const back = worldToScreen(world.x, world.y, vp);
    expect(back.x).toBeCloseTo(300, 4);
    expect(back.y).toBeCloseTo(180, 4);
  });

  it('zoomAtPoint clamps zoom and preserves pointer world anchor', () => {
    const vp = { x: 100, y: 50, zoom: 1 };
    const anchor = { x: 400, y: 300 };
    const beforeWorld = screenToWorld(anchor.x, anchor.y, { left: 0, top: 0 }, vp);

    const next = zoomAtPoint(vp, anchor.x, anchor.y, 1.8);
    const afterWorld = screenToWorld(anchor.x, anchor.y, { left: 0, top: 0 }, next);
    expect(afterWorld.x).toBeCloseTo(beforeWorld.x, 4);
    expect(afterWorld.y).toBeCloseTo(beforeWorld.y, 4);

    expect(zoomAtPoint(vp, 0, 0, 99).zoom).toBe(MAX_ZOOM);
    expect(zoomAtPoint(vp, 0, 0, 0.01).zoom).toBe(MIN_ZOOM);
  });

  it('computeBounds expands width when tailAttachment is present', () => {
    const plain = makeNode({ x: 100, y: 50, width: 300, height: 180 });
    const withTail = makeNode({
      x: 100,
      y: 50,
      width: 300,
      height: 180,
      tailAttachment: {
        tailId: 't1',
        outputKind: 'text',
        title: '产物',
        textPreview: 'ok',
        exitCode: 0,
        updatedAtMs: 1,
      },
    });
    expect(computeBounds([withTail]).width).toBe(computeBounds([plain]).width + 240);
  });

  it('computeFitViewport centers graph and buildBezierPath formats cubic curve', () => {
    const vp = computeFitViewport([makeNode({ x: 0, y: 0, width: 400, height: 200 })], 1200, 800);
    expect(vp.zoom).toBeGreaterThanOrEqual(MIN_ZOOM);
    expect(vp.zoom).toBeLessThanOrEqual(1.15);
    expect(buildBezierPath(0, 0, 200, 100)).toContain('M 0 0 C');
    expect(
      rectsIntersect(
        { x: 0, y: 0, width: 100, height: 100 },
        { x: 50, y: 50, width: 100, height: 100 },
      ),
    ).toBe(true);
    expect(
      rectsIntersect(
        { x: 0, y: 0, width: 50, height: 50 },
        { x: 60, y: 60, width: 50, height: 50 },
      ),
    ).toBe(false);
  });

  it('computes locked-long-edge authoritative media sizes and magnetic snap guides', () => {
    const landscape = computeMediaLockedSize(1920, 1080, 360);
    expect(landscape.width).toBe(360);
    expect(landscape.height).toBe(203);

    const portrait = computeMediaLockedSize(1080, 1920, 360);
    expect(portrait.height).toBe(360);
    expect(portrait.width).toBe(203);

    const snapped = computeSnapAlignment(
      { x: 105, y: 204, width: 200, height: 150 },
      [{ x: 100, y: 200, width: 240, height: 150 }],
      8,
    );
    expect(snapped.x).toBe(100);
    expect(snapped.y).toBe(200);
    expect(snapped.guides.length).toBe(2);
  });
});

describe('useWorkspaceUiStore', () => {
  it('supports dual-mode ribbon, bidirectional focus mode, backstage tab, and 5-domain DPI clamp', () => {
    const ui = useWorkspaceUiStore.getState();
    expect(ui.ribbonMode).toBe('classic');
    ui.toggleRibbonMode();
    expect(useWorkspaceUiStore.getState().ribbonMode).toBe('compact');
    ui.toggleRibbonMode();
    expect(useWorkspaceUiStore.getState().ribbonMode).toBe('classic');

    ui.toggleFocusMode();
    expect(useWorkspaceUiStore.getState().focusMode).toBe(true);
    ui.toggleFocusMode();
    expect(useWorkspaceUiStore.getState().focusMode).toBe(false);

    ui.setActiveRibbonTab('file');
    expect(useWorkspaceUiStore.getState().fileBackstageOpen).toBe(true);
    expect(useWorkspaceUiStore.getState().activeRibbonTab).toBe('home');

    ui.setDpiScale('ribbon', 2.5);
    expect(useWorkspaceUiStore.getState().dpi.ribbon).toBe(1.3);
    ui.setDpiScale('editorFont', 4);
    expect(useWorkspaceUiStore.getState().dpi.editorFont).toBe(12);
    ui.setDpiScale('sidebarFont', 30);
    expect(useWorkspaceUiStore.getState().dpi.sidebarFont).toBe(18);
    ui.setTheme('sepia', false);
    expect(useWorkspaceUiStore.getState().theme).toBe('sepia');
    ui.setTheme('eyecare', false);
    expect(useWorkspaceUiStore.getState().theme).toBe('eyecare');
  });
});

describe('useGraphCanvasStore', () => {
  it('bootstraps fallback workspace, enforces FileContainer outputOnly rule, and supports undo/redo', async () => {
    await useGraphCanvasStore.getState().bootstrap();
    const state = useGraphCanvasStore.getState();
    expect(state.initialized).toBe(true);
    expect(state.graph).not.toBeNull();

    const fileNode = await state.addNodeFromPrototype('core.file.image', 100, 100, '封面图');
    const textNode = await state.addNodeFromPrototype('core.text', 420, 100, '提示词');
    const execNode = await state.addNodeFromPrototype('core.execution', 760, 100, '执行器');

    // FileContainer is outputOnly ("仅发") -> incoming edge MUST be rejected
    const forbidden = useGraphCanvasStore.getState().connectEdge(textNode.nodeId, fileNode.nodeId);
    expect(forbidden.ok).toBe(false);
    expect(forbidden.reason).toContain('仅发');

    // Self-loop rejected
    const selfLoop = useGraphCanvasStore.getState().connectEdge(textNode.nodeId, textNode.nodeId);
    expect(selfLoop.ok).toBe(false);

    // Valid edge: FileContainer -> TextContainer & TextContainer -> ExecutionContainer
    const ok1 = useGraphCanvasStore.getState().connectEdge(fileNode.nodeId, textNode.nodeId);
    const ok2 = useGraphCanvasStore.getState().connectEdge(textNode.nodeId, execNode.nodeId);
    expect(ok1.ok).toBe(true);
    expect(ok2.ok).toBe(true);

    // Duplicate edge rejected
    const dup = useGraphCanvasStore.getState().connectEdge(textNode.nodeId, execNode.nodeId);
    expect(dup.ok).toBe(false);

    const edgeCountAfterConnect = useGraphCanvasStore.getState().graph?.edges.length ?? 0;
    useGraphCanvasStore.getState().undo();
    expect(useGraphCanvasStore.getState().graph?.edges.length).toBe(edgeCountAfterConnect - 1);
    useGraphCanvasStore.getState().redo();
    expect(useGraphCanvasStore.getState().graph?.edges.length).toBe(edgeCountAfterConnect);

    // Fallback execution creates tailAttachment
    const runRes = await useGraphCanvasStore.getState().runSingleNode(execNode.nodeId);
    expect(runRes.succeeded).toBe(true);
    const updatedExec = useGraphCanvasStore
      .getState()
      .graph?.nodes.find((n) => n.nodeId === execNode.nodeId);
    expect(updatedExec?.tailAttachment).toBeDefined();

    // Batch toggle mod enablement (core stays locked)
    await useGraphCanvasStore.getState().batchToggleModsEnabled(['text-alchemy', 'core'], false);
    expect(useGraphCanvasStore.getState().manifest?.enabledMods).toContain('core');
    expect(useGraphCanvasStore.getState().manifest?.enabledMods).not.toContain('text-alchemy');
    await useGraphCanvasStore.getState().batchToggleModsEnabled(['text-alchemy'], true);
    expect(useGraphCanvasStore.getState().manifest?.enabledMods).toContain('text-alchemy');

    // Camera viewport MUST survive external graph sync & repeated executions
    useGraphCanvasStore.getState().setViewport({ x: 333, y: -120, zoom: 1.35 });
    const gNow = useGraphCanvasStore.getState().graph;
    expect(gNow).not.toBeNull();
    if (gNow) {
      useGraphCanvasStore.getState().syncExternalGraph({
        ...gNow,
        viewport: { x: 0, y: 0, zoom: 0.5 },
      });
    }
    expect(useGraphCanvasStore.getState().graph?.viewport).toEqual({ x: 333, y: -120, zoom: 1.35 });

    // Multi-result execution tail history & switcher
    await useGraphCanvasStore.getState().runSingleNode(execNode.nodeId);
    const afterSecondRun = useGraphCanvasStore
      .getState()
      .graph?.nodes.find((n) => n.nodeId === execNode.nodeId);
    expect(afterSecondRun?.tailHistory?.length).toBeGreaterThanOrEqual(2);
    expect(useGraphCanvasStore.getState().graph?.viewport).toEqual({ x: 333, y: -120, zoom: 1.35 });

    useGraphCanvasStore.getState().selectTailResult(execNode.nodeId, 0);
    const afterSwitch = useGraphCanvasStore
      .getState()
      .graph?.nodes.find((n) => n.nodeId === execNode.nodeId);
    expect(afterSwitch?.activeTailIndex).toBe(0);
    expect(afterSwitch?.tailAttachment?.tailId).toBe(afterSwitch?.tailHistory?.[0]?.tailId);
  });

  it('builds 2/3-level nodeCatalogTree with all 14 Momos BT nodes and mod grouping', async () => {
    await useGraphCanvasStore.getState().bootstrap();
    const { enabledPrototypes, allMods } = useGraphCanvasStore.getState();
    const tree = buildNodeCatalogTree(enabledPrototypes, allMods);

    expect(tree.fileProtos.length).toBe(4);
    expect(tree.behaviorGroups.map((g) => g.id)).toEqual(['composite', 'decorator', 'leaf']);
    expect(tree.behaviorGroups[0].items.length).toBe(5);
    expect(tree.behaviorGroups[1].items.length).toBe(6);
    expect(tree.behaviorGroups[2].items.length).toBe(3);
    expect(tree.modGroups.length).toBeGreaterThanOrEqual(1);
  });

  it('removes hardcoded fake video presets and dynamically resolves mod-declared profiles', () => {
    expect(BUILTIN_EXECUTION_PRESETS.map((p) => p.id)).toEqual(['default']);

    const modProfiles = [
      {
        id: 'h3_local_480p',
        modId: 'video-gen',
        name: 'MiniMax-H3 本机 480p',
        configFile: 'profiles/h3_local_480p.json',
        category: 'video',
        status: 'ready',
        description: '480p profile',
        estimatedRuntimeSec: 720,
        parameters: { resolution: '480p', duration: '5s' },
        options: { duration: ['3s', '5s'] },
      },
    ];
    const resolved = resolveExecutionProfilesForNode('video-gen', modProfiles);
    expect(resolved[0].id).toBe('h3_local_480p');
    expect(resolved.some((p) => p.id === 'kling-2.1')).toBe(false);

    const vidNode = makeNode({
      modId: 'video-gen',
      primitiveKind: 'executionContainer',
    });
    const defId = resolveDefaultProfileIdForNode(vidNode, resolved, []);
    expect(defId).toBe('h3_local_480p');
    expect(computeRecommendedTimeoutMs(resolved[0], 30000)).toBe(1440000);
  });

  it('marks unused or over-limit incoming execution edges for dotted rendering', () => {
    const modProfiles = [
      {
        id: 'h3_local_480p',
        modId: 'video-gen',
        name: 'H3 480p',
        configFile: 'profiles/h3_local_480p.json',
        category: 'video',
        description: '',
        inputLimits: { image: 2, video: 0, text: 1 },
        parameters: {},
      },
    ];
    const execNode = makeNode({
      nodeId: 'exec1',
      modId: 'video-gen',
      primitiveKind: 'executionContainer',
    });
    const img1 = makeNode({
      nodeId: 'img1',
      primitiveKind: 'fileContainer',
      fileSubKind: 'image',
    });
    const img2 = makeNode({
      nodeId: 'img2',
      primitiveKind: 'fileContainer',
      fileSubKind: 'image',
    });
    const img3 = makeNode({
      nodeId: 'img3',
      primitiveKind: 'fileContainer',
      fileSubKind: 'image',
    });
    const vid1 = makeNode({
      nodeId: 'vid1',
      primitiveKind: 'fileContainer',
      fileSubKind: 'video',
    });
    const edges = [
      {
        edgeId: 'e1',
        sourceNodeId: 'img1',
        targetNodeId: 'exec1',
        semanticKind: 'normal' as const,
        branchKind: 'default' as const,
        label: '',
      },
      {
        edgeId: 'e2',
        sourceNodeId: 'img2',
        targetNodeId: 'exec1',
        semanticKind: 'normal' as const,
        branchKind: 'default' as const,
        label: '',
      },
      {
        edgeId: 'e3',
        sourceNodeId: 'img3',
        targetNodeId: 'exec1',
        semanticKind: 'normal' as const,
        branchKind: 'default' as const,
        label: '',
      },
      {
        edgeId: 'e4',
        sourceNodeId: 'vid1',
        targetNodeId: 'exec1',
        semanticKind: 'normal' as const,
        branchKind: 'default' as const,
        label: '',
      },
    ];

    const usage = evaluateCanvasEdgeUsage(
      [execNode, img1, img2, img3, vid1],
      edges,
      modProfiles,
      [],
    );
    expect(usage.get('e1')?.used).toBe(true);
    expect(usage.get('e2')?.used).toBe(true);
    expect(usage.get('e3')?.used).toBe(false); // 3rd image exceeds limit 2
    expect(usage.get('e4')?.used).toBe(false); // video limit is 0
  });
});
