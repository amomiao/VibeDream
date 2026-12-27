import type { CanvasNodeIR, EdgeSemanticKind, NodePrototypeManifest } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { ExecutionComposerBar } from '@/components/canvas/ExecutionComposerBar';
import { NodeFloatingBarC } from '@/components/canvas/NodeFloatingBarC';
import { NodeShellCard } from '@/components/canvas/NodeShellCard';
import { SemanticEdgeLayer } from '@/components/canvas/SemanticEdgeLayer';
import {
  type SnapGuideLine,
  computeBounds,
  computeSnapAlignment,
  rectsIntersect,
  screenToWorld,
  worldToScreen,
  zoomAtPoint,
} from '@/lib/canvasMath';
import { buildNodeCatalogTree } from '@/lib/nodeCatalogTree';
import { applyCanvasDomFindHighlights } from '@/lib/textHighlight';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Bot,
  ChevronDown,
  ChevronRight,
  ChevronUp,
  FileText,
  Hand,
  LayoutGrid,
  Map as MapIcon,
  Maximize2,
  Minus,
  MousePointer2,
  Package,
  Plus,
  Puzzle,
  Search,
  Trash2,
  Upload,
  X,
} from 'lucide-react';
import type React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';

interface DumbCanvasViewportProps {
  containerRef: React.RefObject<HTMLDivElement>;
  onBindLocalFile: (nodeId?: string, worldPos?: { x: number; y: number }) => void;
  onRunExecution: (nodeId: string) => void;
  onRunBehavior: (nodeId: string) => void;
  onFocusNode: (nodeId: string) => void;
}

type CtxMenu =
  | { type: 'blank'; cx: number; cy: number; wx: number; wy: number }
  | { type: 'node'; cx: number; cy: number; node: CanvasNodeIR }
  | null;

export function DumbCanvasViewport({
  containerRef,
  onBindLocalFile,
  onRunExecution,
  onRunBehavior,
  onFocusNode,
}: DumbCanvasViewportProps) {
  const graph = useGraphCanvasStore((s) => s.graph);
  const allMods = useGraphCanvasStore((s) => s.allMods);
  const enabledPrototypes = useGraphCanvasStore((s) => s.enabledPrototypes);
  const selectedNodeIds = useGraphCanvasStore((s) => s.selectedNodeIds);
  const hoveredNodeId = useGraphCanvasStore((s) => s.hoveredNodeId);
  const selectedEdgeId = useGraphCanvasStore((s) => s.selectedEdgeId);
  const pulseNodeId = useGraphCanvasStore((s) => s.pulseNodeId);
  const toolMode = useGraphCanvasStore((s) => s.toolMode);
  const showEdges = useGraphCanvasStore((s) => s.showEdges);
  const draftEdge = useGraphCanvasStore((s) => s.draftEdge);

  const setViewport = useGraphCanvasStore((s) => s.setViewport);
  const fitViewport = useGraphCanvasStore((s) => s.fitViewport);
  const setToolMode = useGraphCanvasStore((s) => s.setToolMode);
  const selectNodes = useGraphCanvasStore((s) => s.selectNodes);
  const selectEdge = useGraphCanvasStore((s) => s.selectEdge);
  const clearSelection = useGraphCanvasStore((s) => s.clearSelection);
  const commitUndoPoint = useGraphCanvasStore((s) => s.commitUndoPoint);
  const moveNodes = useGraphCanvasStore((s) => s.moveNodes);
  const setDraftEdge = useGraphCanvasStore((s) => s.setDraftEdge);
  const connectEdge = useGraphCanvasStore((s) => s.connectEdge);
  const removeEdge = useGraphCanvasStore((s) => s.removeEdge);
  const addNodeFromPrototype = useGraphCanvasStore((s) => s.addNodeFromPrototype);
  const deleteNodeById = useGraphCanvasStore((s) => s.deleteNodeById);
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const autoLayoutCanvas = useGraphCanvasStore((s) => s.autoLayoutCanvas);

  const minimapOpen = useWorkspaceUiStore((s) => s.minimapOpen);
  const setMinimapOpen = useWorkspaceUiStore((s) => s.setMinimapOpen);
  const snapAlignEnabled = useWorkspaceUiStore((s) => s.snapAlignEnabled);
  const readOnlyMode = useWorkspaceUiStore((s) => s.readOnlyMode);
  const findBarOpen = useWorkspaceUiStore((s) => s.findBarOpen);
  const setFindBarOpen = useWorkspaceUiStore((s) => s.setFindBarOpen);
  const openModManager = useWorkspaceUiStore((s) => s.openModManager);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const [spacePressed, setSpacePressed] = useState(false);
  const [snapGuides, setSnapGuides] = useState<SnapGuideLine[]>([]);
  const [pinnedExecNodeId, setPinnedExecNodeId] = useState<string | null>(null);
  const [marquee, setMarquee] = useState<{ sx: number; sy: number; cx: number; cy: number } | null>(
    null,
  );
  const [ctxMenu, setCtxMenu] = useState<CtxMenu>(null);
  // 级联子菜单状态（零间隙桥接 + 160ms 防抖延迟，彻底解决鼠标移入二级/三级菜单时闪退消失 Bug）
  const [activeL1, setActiveL1] = useState<'file' | 'workflow' | 'behavior' | 'mod' | null>(null);
  const [activeL2, setActiveL2] = useState<string | null>(null);
  const menuLeaveTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const worldLayerRef = useRef<HTMLDivElement>(null);
  const [vpSize, setVpSize] = useState({ width: 1200, height: 760 });
  const [findQuery, setFindQuery] = useState('');
  const [findIdx, setFindIdx] = useState(0);

  const catalog = useMemo(
    () => buildNodeCatalogTree(enabledPrototypes, allMods),
    [enabledPrototypes, allMods],
  );

  const cancelMenuClose = () => {
    if (menuLeaveTimerRef.current) {
      clearTimeout(menuLeaveTimerRef.current);
      menuLeaveTimerRef.current = null;
    }
  };

  const scheduleMenuClose = () => {
    cancelMenuClose();
    menuLeaveTimerRef.current = setTimeout(() => {
      setActiveL1(null);
      setActiveL2(null);
    }, 160);
  };

  const closeAllMenus = () => {
    cancelMenuClose();
    setCtxMenu(null);
    setActiveL1(null);
    setActiveL2(null);
  };

  const panRef = useRef<{
    pid: number;
    sx: number;
    sy: number;
    vx: number;
    vy: number;
  } | null>(null);

  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;
    const update = () => setVpSize({ width: el.clientWidth, height: el.clientHeight });
    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    return () => ro.disconnect();
  }, [containerRef]);

  useEffect(() => {
    const down = (e: KeyboardEvent) => {
      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
      if (e.code === 'Space') setSpacePressed(true);
    };
    const up = (e: KeyboardEvent) => {
      if (e.code === 'Space') setSpacePressed(false);
    };
    window.addEventListener('keydown', down);
    window.addEventListener('keyup', up);
    return () => {
      window.removeEventListener('keydown', down);
      window.removeEventListener('keyup', up);
    };
  }, []);

  // 剪贴板粘贴媒体自动创建节点（图片/视频/音频/文本文件）
  useEffect(() => {
    const onPaste = async (e: ClipboardEvent) => {
      const target = e.target as HTMLElement | null;
      const tag = target?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || target?.isContentEditable) {
        return;
      }
      const items = e.clipboardData?.items;
      if (!items || items.length === 0) return;

      const files: File[] = [];
      for (const item of Array.from(items)) {
        if (item.kind === 'file') {
          const f = item.getAsFile();
          if (f) files.push(f);
        }
      }
      if (files.length === 0) return;

      e.preventDefault();
      const el = containerRef.current;
      const vpNow = useGraphCanvasStore.getState().graph?.viewport ?? { x: 100, y: 80, zoom: 0.9 };
      const rect = el?.getBoundingClientRect() ?? { left: 0, top: 0, width: 1000, height: 700 };
      const centerW = screenToWorld(
        rect.left + rect.width / 2,
        rect.top + rect.height / 2,
        rect,
        vpNow,
      );

      for (let i = 0; i < files.length; i++) {
        const file = files[i];
        try {
          const dataUrl = await new Promise<string>((resolve, reject) => {
            const reader = new FileReader();
            reader.onload = () => resolve(String(reader.result ?? ''));
            reader.onerror = () => reject(new Error('读取剪贴板文件失败'));
            reader.readAsDataURL(file);
          });
          const commaIdx = dataUrl.indexOf(',');
          const base64Data = commaIdx >= 0 ? dataUrl.slice(commaIdx + 1) : dataUrl;
          const ext = file.type.includes('/')
            ? file.type.split('/')[1].replace('jpeg', 'jpg')
            : 'png';
          const fileName =
            file.name && file.name !== 'image.png'
              ? file.name
              : `clipboard_${new Date().toISOString().replace(/[:.]/g, '-').slice(11, 19)}.${ext}`;
          const created = await invokeHost<CanvasNodeIR>('file.importDropped', {
            fileName,
            base64Data,
            x: Math.round(centerW.x - 140 + i * 36),
            y: Math.round(centerW.y - 100 + i * 36),
          });
          if (created?.nodeId) {
            upsertNode(created);
            pushToast(`已从剪贴板创建节点「${created.title}」`, 'success');
          }
        } catch (err) {
          pushToast(err instanceof Error ? err.message : '剪贴板粘贴创建节点失败', 'error');
        }
      }
    };
    window.addEventListener('paste', onPaste);
    return () => window.removeEventListener('paste', onPaste);
  }, [containerRef, upsertNode, pushToast]);

  const nodes = graph?.nodes ?? [];
  const edges = graph?.edges ?? [];
  const viewport = graph?.viewport ?? { x: 100, y: 80, zoom: 0.9 };

  const activeFindQuery = findBarOpen ? findQuery.trim() : '';

  const nodeMatchesQuery = (n: CanvasNodeIR, lowerQ: string) => {
    const slotText = (n.slots ?? [])
      .map(
        (s) =>
          `${s.name} ${s.valuePreview ?? ''} ${s.displayLabel ?? ''} ${s.tags?.['vibe.label'] ?? ''}`,
      )
      .join(' ');
    const checkText = (n.checklist ?? []).map((c) => `${c.text} ${c.note ?? ''}`).join(' ');
    const behaviorText = `${n.behavior?.intentExpression ?? ''} ${n.behavior?.blackboardKey ?? ''} ${n.behavior?.compareValue ?? ''}`;
    return `${n.title} ${n.summary} ${n.textContent} ${n.prototypeId} ${n.filePath ?? ''} ${n.group?.stageTag ?? ''} ${slotText} ${checkText} ${behaviorText}`
      .toLowerCase()
      .includes(lowerQ);
  };

  const findMatches = useMemo(() => {
    const q = activeFindQuery.toLowerCase();
    if (!q) return [];
    return nodes.filter((n) => {
      const slotText = (n.slots ?? [])
        .map(
          (s) =>
            `${s.name} ${s.valuePreview ?? ''} ${s.displayLabel ?? ''} ${s.tags?.['vibe.label'] ?? ''}`,
        )
        .join(' ');
      const checkText = (n.checklist ?? []).map((c) => `${c.text} ${c.note ?? ''}`).join(' ');
      const behaviorText = `${n.behavior?.intentExpression ?? ''} ${n.behavior?.blackboardKey ?? ''} ${n.behavior?.compareValue ?? ''}`;
      return `${n.title} ${n.summary} ${n.textContent} ${n.prototypeId} ${n.filePath ?? ''} ${n.group?.stageTag ?? ''} ${slotText} ${checkText} ${behaviorText}`
        .toLowerCase()
        .includes(q);
    });
  }, [nodes, activeFindQuery]);

  const findMatchIdSet = useMemo(() => new Set(findMatches.map((n) => n.nodeId)), [findMatches]);
  const activeFindNodeId =
    findMatches.length > 0 ? findMatches[Math.min(findIdx, findMatches.length - 1)].nodeId : null;

  useEffect(() => {
    const cleanup = applyCanvasDomFindHighlights(
      worldLayerRef.current,
      activeFindQuery,
      activeFindNodeId,
    );
    return cleanup;
  }, [activeFindQuery, activeFindNodeId]);

  const singleSelectedNode =
    selectedNodeIds.length === 1
      ? (nodes.find((n) => n.nodeId === selectedNodeIds[0]) ?? null)
      : null;

  // 若用户将某个执行节点设为常驻，即使取消选中也继续显示其底部执行窗口
  const activeComposerNode = useMemo(() => {
    if (singleSelectedNode?.primitiveKind === 'executionContainer') {
      return singleSelectedNode;
    }
    if (pinnedExecNodeId) {
      const pinned = nodes.find(
        (n) => n.nodeId === pinnedExecNodeId && n.primitiveKind === 'executionContainer',
      );
      if (pinned) return pinned;
    }
    return null;
  }, [singleSelectedNode, pinnedExecNodeId, nodes]);

  const selectedScreenAnchor = useMemo(() => {
    if (!singleSelectedNode || !containerRef.current) return null;
    const rect = containerRef.current.getBoundingClientRect();
    const tl = worldToScreen(singleSelectedNode.x, singleSelectedNode.y, viewport);
    const centerX = rect.left + tl.x + (singleSelectedNode.width * viewport.zoom) / 2;
    return {
      left: centerX,
      top: Math.max(rect.top + 14, rect.top + tl.y - 70),
    };
  }, [singleSelectedNode, viewport, containerRef]);

  const handleWheel = (e: React.WheelEvent) => {
    const el = containerRef.current;
    if (!el) return;
    e.preventDefault();
    const rect = el.getBoundingClientRect();
    const factor = e.deltaY < 0 ? 1.1 : 0.91;
    setViewport(
      zoomAtPoint(viewport, e.clientX - rect.left, e.clientY - rect.top, viewport.zoom * factor),
    );
  };

  const handleBlankPointerDown = (e: React.PointerEvent) => {
    if (e.button === 2) return;
    const el = containerRef.current;
    if (!el) return;
    const rect = el.getBoundingClientRect();
    setCtxMenu(null);

    if (e.button === 1 || toolMode === 'pan' || spacePressed) {
      e.preventDefault();
      el.setPointerCapture(e.pointerId);
      panRef.current = {
        pid: e.pointerId,
        sx: e.clientX,
        sy: e.clientY,
        vx: viewport.x,
        vy: viewport.y,
      };
      const onMove = (ev: PointerEvent) => {
        const p = panRef.current;
        const currVp = useGraphCanvasStore.getState().graph?.viewport;
        if (!p || !currVp || ev.pointerId !== p.pid) return;
        setViewport({ ...currVp, x: p.vx + (ev.clientX - p.sx), y: p.vy + (ev.clientY - p.sy) });
      };
      const cleanup = () => {
        panRef.current = null;
        el.removeEventListener('pointermove', onMove);
        el.removeEventListener('pointerup', cleanup);
        el.removeEventListener('pointercancel', cleanup);
        el.removeEventListener('lostpointercapture', cleanup);
      };
      el.addEventListener('pointermove', onMove);
      el.addEventListener('pointerup', cleanup);
      el.addEventListener('pointercancel', cleanup);
      el.addEventListener('lostpointercapture', cleanup);
      return;
    }

    if (e.button === 0) {
      clearSelection();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      setMarquee({ sx, sy, cx: sx, cy: sy });
      el.setPointerCapture(e.pointerId);
      const onMove = (ev: PointerEvent) => {
        setMarquee({ sx, sy, cx: ev.clientX - rect.left, cy: ev.clientY - rect.top });
      };
      const cleanup = (ev: PointerEvent) => {
        const ex = ev.clientX - rect.left;
        const ey = ev.clientY - rect.top;
        const minX = Math.min(sx, ex);
        const minY = Math.min(sy, ey);
        const w = Math.abs(ex - sx);
        const h = Math.abs(ey - sy);
        if (w > 6 && h > 6) {
          const vpNow = useGraphCanvasStore.getState().graph?.viewport ?? viewport;
          const worldBox = {
            x: (minX - vpNow.x) / vpNow.zoom,
            y: (minY - vpNow.y) / vpNow.zoom,
            width: w / vpNow.zoom,
            height: h / vpNow.zoom,
          };
          const hits = (useGraphCanvasStore.getState().graph?.nodes ?? [])
            .filter((n) => rectsIntersect(worldBox, n))
            .map((n) => n.nodeId);
          selectNodes(hits, false);
        }
        setMarquee(null);
        el.removeEventListener('pointermove', onMove);
        el.removeEventListener('pointerup', cleanup);
        el.removeEventListener('pointercancel', cleanup);
        el.removeEventListener('lostpointercapture', cleanup);
      };
      el.addEventListener('pointermove', onMove);
      el.addEventListener('pointerup', cleanup);
      el.addEventListener('pointercancel', cleanup);
      el.addEventListener('lostpointercapture', cleanup);
    }
  };

  const handleStartNodeDrag = (e: React.PointerEvent, node: CanvasNodeIR) => {
    if (e.button !== 0 || toolMode === 'pan' || spacePressed) return;
    e.stopPropagation();
    setCtxMenu(null);

    let dragIds = selectedNodeIds;
    if (e.shiftKey) {
      selectNodes([node.nodeId], true);
      dragIds = Array.from(new Set([...selectedNodeIds, node.nodeId]));
    } else if (!selectedNodeIds.includes(node.nodeId)) {
      selectNodes([node.nodeId], false);
      dragIds = [node.nodeId];
    }

    // 拖动视觉分组框 (core.group) 时，若未按住 Alt，自动带动框内所有归属节点整体平移
    if (node.primitiveKind === 'groupContainer' && !e.altKey) {
      const allNow = useGraphCanvasStore.getState().graph?.nodes ?? [];
      const insideIds = allNow
        .filter((other) => {
          if (other.nodeId === node.nodeId || other.primitiveKind === 'groupContainer')
            return false;
          const cx = other.x + other.width / 2;
          const cy = other.y + other.height / 2;
          return (
            cx >= node.x && cx <= node.x + node.width && cy >= node.y && cy <= node.y + node.height
          );
        })
        .map((n) => n.nodeId);
      dragIds = Array.from(new Set([...dragIds, ...insideIds]));
    }

    const sx = e.clientX;
    const sy = e.clientY;
    const starts = (useGraphCanvasStore.getState().graph?.nodes ?? [])
      .filter((n) => dragIds.includes(n.nodeId))
      .map((n) => ({ nodeId: n.nodeId, x: n.x, y: n.y }));

    let moved = false;
    const target = e.currentTarget as HTMLElement;
    target.setPointerCapture(e.pointerId);

    const onMove = (ev: PointerEvent) => {
      const dx = ev.clientX - sx;
      const dy = ev.clientY - sy;
      if (!moved && Math.hypot(dx, dy) < 3) return;
      if (!moved) {
        moved = true;
        commitUndoPoint();
      }
      const liveGraph = useGraphCanvasStore.getState().graph;
      const z = liveGraph?.viewport.zoom ?? 1;
      let moveDx = dx / z;
      let moveDy = dy / z;

      if (useWorkspaceUiStore.getState().snapAlignEnabled && !ev.altKey && liveGraph) {
        const dragIdSet = new Set(dragIds);
        const primaryStart = starts.find((p) => p.nodeId === node.nodeId) ?? starts[0];
        const primaryNode = liveGraph.nodes.find((n) => n.nodeId === primaryStart.nodeId);
        if (primaryNode) {
          const resolveBox = (n: CanvasNodeIR, x = n.x, y = n.y) => {
            if (n.primitiveKind === 'moduleContainer') {
              const hasSum = Boolean(
                n.summary?.trim() &&
                  !n.summary.includes('文本大头') &&
                  !n.summary.includes('ConfigIR 结构条目'),
              );
              const h = (hasSum ? 62 : 42) + 16 + Math.max(1, n.slots.length) * 34;
              return { x, y, width: n.width, height: h };
            }
            return { x, y, width: n.width, height: n.height };
          };
          const siblings = liveGraph.nodes
            .filter((n) => !dragIdSet.has(n.nodeId))
            .map((n) => resolveBox(n));
          const candidate = resolveBox(
            primaryNode,
            primaryStart.x + moveDx,
            primaryStart.y + moveDy,
          );
          const snapped = computeSnapAlignment(candidate, siblings, Math.max(5, 7 / z));
          moveDx += snapped.x - candidate.x;
          moveDy += snapped.y - candidate.y;
          setSnapGuides(snapped.guides);
        }
      } else {
        setSnapGuides([]);
      }

      moveNodes(starts.map((p) => ({ nodeId: p.nodeId, x: p.x + moveDx, y: p.y + moveDy })));
    };
    const cleanup = () => {
      setSnapGuides([]);
      target.removeEventListener('pointermove', onMove);
      target.removeEventListener('pointerup', cleanup);
      target.removeEventListener('pointercancel', cleanup);
      target.removeEventListener('lostpointercapture', cleanup);
    };
    target.addEventListener('pointermove', onMove);
    target.addEventListener('pointerup', cleanup);
    target.addEventListener('pointercancel', cleanup);
    target.addEventListener('lostpointercapture', cleanup);
  };

  const handleStartConnect = (
    e: React.PointerEvent,
    node: CanvasNodeIR,
    opts?: {
      sourceSlotId?: string;
      branch?: 'default' | 'trueBranch' | 'falseBranch';
      semantic?: EdgeSemanticKind;
    },
  ) => {
    e.stopPropagation();
    e.preventDefault();
    const el = containerRef.current;
    if (!el) return;
    const rect = el.getBoundingClientRect();
    const startW = screenToWorld(e.clientX, e.clientY, rect, viewport);
    const branch = opts?.branch ?? 'default';
    const semantic = opts?.semantic ?? 'normal';

    setDraftEdge({
      sourceNodeId: node.nodeId,
      sourceSlotId: opts?.sourceSlotId,
      sourceBranch: branch,
      semanticKind: semantic,
      cursorWorldX: startW.x,
      cursorWorldY: startW.y,
    });

    const onMove = (ev: PointerEvent) => {
      const vpNow = useGraphCanvasStore.getState().graph?.viewport ?? viewport;
      const pt = screenToWorld(ev.clientX, ev.clientY, rect, vpNow);
      setDraftEdge({
        sourceNodeId: node.nodeId,
        sourceSlotId: opts?.sourceSlotId,
        sourceBranch: branch,
        semanticKind: semantic,
        cursorWorldX: pt.x,
        cursorWorldY: pt.y,
      });
    };

    const onUp = (ev: PointerEvent) => {
      const under = document.elementFromPoint(ev.clientX, ev.clientY);
      const nodeEl = under?.closest('[data-node-id]') as HTMLElement | null;
      const slotEl = under?.closest('[data-slot-id]') as HTMLElement | null;
      const targetId = nodeEl?.getAttribute('data-node-id');
      const targetSlotId = slotEl?.getAttribute('data-slot-id') || undefined;
      if (targetId && targetId !== node.nodeId) {
        const res = connectEdge(node.nodeId, targetId, {
          sourceSlotId: opts?.sourceSlotId,
          targetSlotId,
          semanticKind: semantic,
          branchKind: branch,
          label: branch === 'falseBranch' ? 'False' : branch === 'trueBranch' ? 'True' : '',
        });
        if (!res.ok && res.reason) {
          pushToast(res.reason, 'error');
        } else {
          pushToast('节点连线成功', 'success');
        }
      }
      setDraftEdge(null);
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onUp);
    };

    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onUp);
  };

  const handleCompleteConnect = (targetNodeId: string, targetSlotId?: string) => {
    const curr = useGraphCanvasStore.getState().draftEdge;
    if (!curr || curr.sourceNodeId === targetNodeId) {
      setDraftEdge(null);
      return;
    }
    const res = connectEdge(curr.sourceNodeId, targetNodeId, {
      sourceSlotId: curr.sourceSlotId,
      targetSlotId,
      semanticKind: curr.semanticKind,
      branchKind: curr.sourceBranch,
      label:
        curr.sourceBranch === 'falseBranch'
          ? 'False'
          : curr.sourceBranch === 'trueBranch'
            ? 'True'
            : '',
    });
    if (!res.ok && res.reason) pushToast(res.reason, 'error');
    else pushToast('节点连线成功', 'success');
    setDraftEdge(null);
  };

  // Minimap projection
  const mini = useMemo(() => {
    const mapW = 188;
    const mapH = 114;
    const b = computeBounds(nodes);
    const pad = 260;
    const minX = Math.min(b.minX - pad, -viewport.x / viewport.zoom - 80);
    const minY = Math.min(b.minY - pad, -viewport.y / viewport.zoom - 80);
    const maxX = Math.max(b.maxX + pad, (vpSize.width - viewport.x) / viewport.zoom + 80);
    const maxY = Math.max(b.maxY + pad, (vpSize.height - viewport.y) / viewport.zoom + 80);
    const scale = Math.min(mapW / Math.max(400, maxX - minX), mapH / Math.max(300, maxY - minY));
    const toM = (wx: number, wy: number) => ({ x: (wx - minX) * scale, y: (wy - minY) * scale });
    return {
      mapW,
      mapH,
      minX,
      minY,
      scale,
      toM,
      vpTL: toM(-viewport.x / viewport.zoom, -viewport.y / viewport.zoom),
      vpW: (vpSize.width / viewport.zoom) * scale,
      vpH: (vpSize.height / viewport.zoom) * scale,
    };
  }, [nodes, viewport, vpSize]);

  const dotStep = Math.max(12, 24 * viewport.zoom);

  const handleDropFiles = async (e: React.DragEvent) => {
    e.preventDefault();
    const files = Array.from(e.dataTransfer?.files ?? []);
    if (files.length === 0 || !containerRef.current) return;
    const basePt = screenToWorld(
      e.clientX,
      e.clientY,
      containerRef.current.getBoundingClientRect(),
      viewport,
    );
    for (let i = 0; i < files.length; i++) {
      const file = files[i];
      try {
        const buf = await file.arrayBuffer();
        const bytes = new Uint8Array(buf);
        let bin = '';
        const chunk = 0x8000;
        for (let off = 0; off < bytes.length; off += chunk) {
          bin += String.fromCharCode(...bytes.subarray(off, off + chunk));
        }
        const base64Data = btoa(bin);
        const created = await invokeHost<CanvasNodeIR | null>('file.importDropped', {
          fileName: file.name,
          base64Data,
          x: Math.round(basePt.x + i * 36),
          y: Math.round(basePt.y + i * 36),
        });
        if (created?.nodeId) {
          upsertNode(created);
          pushToast(`已拖入文件节点「${created.title}」`, 'success');
        }
      } catch (err) {
        pushToast(
          err instanceof Error
            ? `导入 ${file.name} 失败: ${err.message}`
            : `导入 ${file.name} 失败`,
          'error',
        );
      }
    }
  };

  return (
    <div
      ref={containerRef}
      onWheel={handleWheel}
      onPointerDown={handleBlankPointerDown}
      onDragOver={(e) => {
        if (e.dataTransfer?.types?.includes('Files')) {
          e.preventDefault();
          e.dataTransfer.dropEffect = 'copy';
        }
      }}
      onDrop={(e) => void handleDropFiles(e)}
      onContextMenu={(e) => {
        e.preventDefault();
        const el = containerRef.current;
        if (!el) return;
        const wpt = screenToWorld(e.clientX, e.clientY, el.getBoundingClientRect(), viewport);
        setCtxMenu({ type: 'blank', cx: e.clientX, cy: e.clientY, wx: wpt.x, wy: wpt.y });
      }}
      style={{
        backgroundImage: 'radial-gradient(var(--vd-grid-dot) 1.25px, transparent 1.25px)',
        backgroundSize: `${dotStep}px ${dotStep}px`,
        backgroundPosition: `${viewport.x}px ${viewport.y}px`,
      }}
      className={`vd-canvas-viewport relative flex-1 min-w-0 min-h-0 overflow-hidden ${
        toolMode === 'pan' || spacePressed ? 'cursor-grab active:cursor-grabbing' : 'cursor-default'
      }`}
    >
      {/* Chrome-Style Top-Right Floating Find Popover (Ctrl+F — WPF-WebView2 Skill Baseline) */}
      {findBarOpen && (
        <div
          onPointerDown={(e) => e.stopPropagation()}
          className="vd-glass-strong absolute top-3 right-3 z-[320] rounded-xl px-2.5 py-1.5 flex items-center gap-1.5 text-xs"
        >
          <Search className="w-3.5 h-3.5 text-brand" />
          <input
            value={findQuery}
            autoFocus
            onChange={(e) => {
              const nextQ = e.target.value;
              setFindQuery(nextQ);
              setFindIdx(0);
              const q = nextQ.trim().toLowerCase();
              if (q) {
                const first = nodes.find((n) => nodeMatchesQuery(n, q));
                if (first) onFocusNode(first.nodeId);
              }
            }}
            onKeyDown={(e) => {
              if (e.key === 'Escape') setFindBarOpen(false);
              if (e.key === 'Enter' && findMatches.length > 0) {
                const next = (findIdx + 1) % findMatches.length;
                setFindIdx(next);
                onFocusNode(findMatches[next].nodeId);
              }
            }}
            placeholder="查找画布节点..."
            className="w-44 bg-transparent outline-none text-ink-primary placeholder:text-ink-muted"
          />
          <span className="text-[10px] font-mono text-ink-muted">
            {findMatches.length > 0 ? `${findIdx + 1}/${findMatches.length}` : '0/0'}
          </span>
          <button
            type="button"
            disabled={findMatches.length === 0}
            onClick={() => {
              const prev = (findIdx - 1 + findMatches.length) % findMatches.length;
              setFindIdx(prev);
              onFocusNode(findMatches[prev].nodeId);
            }}
            className="p-0.5 rounded hover:bg-surface-elevated disabled:opacity-35"
          >
            <ChevronUp className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            disabled={findMatches.length === 0}
            onClick={() => {
              const next = (findIdx + 1) % findMatches.length;
              setFindIdx(next);
              onFocusNode(findMatches[next].nodeId);
            }}
            className="p-0.5 rounded hover:bg-surface-elevated disabled:opacity-35"
          >
            <ChevronDown className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            onClick={() => setFindBarOpen(false)}
            className="p-0.5 rounded text-ink-muted hover:text-ink-primary"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      )}

      {/* Semantic SVG Edge Layer */}
      {showEdges && (
        <SemanticEdgeLayer
          nodes={nodes}
          edges={edges}
          viewport={viewport}
          selectedNodeIds={selectedNodeIds}
          selectedEdgeId={selectedEdgeId}
          draftEdge={draftEdge}
          onSelectEdge={selectEdge}
          onDeleteEdge={removeEdge}
        />
      )}

      {/* Selected Edge Delete Pill */}
      {selectedEdgeId && (
        <div
          onPointerDown={(e) => e.stopPropagation()}
          onWheel={(e) => e.stopPropagation()}
          className="absolute top-3 left-1/2 -translate-x-1/2 z-[300]"
        >
          <button
            type="button"
            onClick={() => removeEdge(selectedEdgeId)}
            className="vd-glass-strong rounded-full px-3.5 py-1.5 text-xs text-rose-400 hover:bg-rose-500/15 inline-flex items-center gap-1.5 font-semibold"
          >
            <Trash2 className="w-3.5 h-3.5" />
            删除选中连线
          </button>
        </div>
      )}

      {/* Transformed DOM World Layer (z-[20] strictly above SemanticEdgeLayer so node '+' ports win over existing wires!) */}
      <div
        ref={worldLayerRef}
        className="absolute top-0 left-0 origin-top-left z-[20]"
        style={{
          transform: `translate3d(${viewport.x}px, ${viewport.y}px, 0) scale(${viewport.zoom})`,
        }}
      >
        {[...nodes]
          .sort((a, b) =>
            a.primitiveKind === 'groupContainer' && b.primitiveKind !== 'groupContainer'
              ? -1
              : a.primitiveKind !== 'groupContainer' && b.primitiveKind === 'groupContainer'
                ? 1
                : 0,
          )
          .map((node) => (
            <NodeShellCard
              key={node.nodeId}
              node={node}
              selected={selectedNodeIds.includes(node.nodeId)}
              hovered={hoveredNodeId === node.nodeId}
              pulsing={pulseNodeId === node.nodeId}
              findQuery={activeFindQuery}
              findMatchState={
                activeFindNodeId === node.nodeId
                  ? 'active'
                  : findMatchIdSet.has(node.nodeId)
                    ? 'match'
                    : 'none'
              }
              zoom={viewport.zoom}
              onStartDrag={handleStartNodeDrag}
              onStartConnect={handleStartConnect}
              onCompleteConnect={handleCompleteConnect}
              onRequestBindFile={(nid) => onBindLocalFile(nid)}
              onContextMenu={(e, n) => {
                e.preventDefault();
                e.stopPropagation();
                selectNodes([n.nodeId], false);
                setCtxMenu({ type: 'node', cx: e.clientX, cy: e.clientY, node: n });
              }}
            />
          ))}

        {/* Execution-Only Composer：直接锚定在画布世界层，随画布平移与缩放同步变化 */}
        {!readOnlyMode && activeComposerNode && (
          <div
            style={{
              left: activeComposerNode.x + activeComposerNode.width / 2,
              top: activeComposerNode.y + activeComposerNode.height + 16,
            }}
            className="absolute -translate-x-1/2 z-[420]"
          >
            <ExecutionComposerBar
              node={activeComposerNode}
              allNodes={nodes}
              edges={edges}
              pinned={pinnedExecNodeId === activeComposerNode.nodeId}
              onTogglePin={() =>
                setPinnedExecNodeId((curr) =>
                  curr === activeComposerNode.nodeId ? null : activeComposerNode.nodeId,
                )
              }
              onRunExecution={onRunExecution}
            />
          </div>
        )}
      </div>

      {/* Magnetic Snap Alignment Guide Lines (Visible while dragging when Snap Align is enabled) */}
      {snapAlignEnabled && snapGuides.length > 0 && (
        <svg className="absolute inset-0 w-full h-full pointer-events-none z-[45] overflow-visible">
          {snapGuides.map((g, idx) => {
            if (g.axis === 'x') {
              const p1 = worldToScreen(g.pos, g.start, viewport);
              const p2 = worldToScreen(g.pos, g.end, viewport);
              return (
                <line
                  key={`gx_${idx}`}
                  x1={p1.x}
                  y1={p1.y}
                  x2={p2.x}
                  y2={p2.y}
                  stroke="#38bdf8"
                  strokeWidth={1.25}
                  strokeDasharray="4 3"
                />
              );
            }
            const p1 = worldToScreen(g.start, g.pos, viewport);
            const p2 = worldToScreen(g.end, g.pos, viewport);
            return (
              <line
                key={`gy_${idx}`}
                x1={p1.x}
                y1={p1.y}
                x2={p2.x}
                y2={p2.y}
                stroke="#38bdf8"
                strokeWidth={1.25}
                strokeDasharray="4 3"
              />
            );
          })}
        </svg>
      )}

      {/* Marquee Box */}
      {marquee && (
        <div
          style={{
            left: Math.min(marquee.sx, marquee.cx),
            top: Math.min(marquee.sy, marquee.cy),
            width: Math.abs(marquee.cx - marquee.sx),
            height: Math.abs(marquee.cy - marquee.sy),
          }}
          className="absolute z-[40] border border-brand bg-brand/15 rounded-md pointer-events-none"
        />
      )}

      {/* C-State Floating Toolbar (Updream Sleek Floating Pill above selected node) */}
      {!readOnlyMode && singleSelectedNode && selectedScreenAnchor && (
        <div
          style={{
            left: selectedScreenAnchor.left,
            top: selectedScreenAnchor.top,
          }}
          className="fixed -translate-x-1/2 z-[320]"
        >
          <NodeFloatingBarC
            node={singleSelectedNode}
            onRunExecution={onRunExecution}
            onRunBehavior={onRunBehavior}
            onRequestBindFile={(nid) => onBindLocalFile(nid)}
          />
        </div>
      )}

      {/* Updream-Style Bottom-Center Canvas Control Capsule */}
      <div
        onPointerDown={(e) => e.stopPropagation()}
        className="vd-glass absolute bottom-3.5 left-1/2 -translate-x-1/2 z-[280] h-10 rounded-full px-2 flex items-center gap-1"
      >
        <button
          type="button"
          title="选择模式"
          onClick={() => setToolMode('select')}
          className={`w-7 h-7 rounded-full flex items-center justify-center ${
            toolMode === 'select'
              ? 'bg-brand text-white'
              : 'text-ink-secondary hover:bg-surface-elevated'
          }`}
        >
          <MousePointer2 className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          title="拖动模式 (Space)"
          onClick={() => setToolMode('pan')}
          className={`w-7 h-7 rounded-full flex items-center justify-center ${
            toolMode === 'pan'
              ? 'bg-brand text-white'
              : 'text-ink-secondary hover:bg-surface-elevated'
          }`}
        >
          <Hand className="w-3.5 h-3.5" />
        </button>
        <div className="w-px h-4 bg-line-subtle mx-0.5" />
        <button
          type="button"
          title="缩小"
          onClick={() =>
            setViewport(
              zoomAtPoint(viewport, vpSize.width / 2, vpSize.height / 2, viewport.zoom - 0.15),
            )
          }
          className="w-7 h-7 rounded-full flex items-center justify-center text-ink-secondary hover:bg-surface-elevated"
        >
          <Minus className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          title="点击重置 100%"
          onClick={() => setViewport(zoomAtPoint(viewport, vpSize.width / 2, vpSize.height / 2, 1))}
          className="px-1.5 text-[11px] font-mono text-ink-primary hover:bg-surface-elevated rounded-full h-7"
        >
          {Math.round(viewport.zoom * 100)}%
        </button>
        <button
          type="button"
          title="放大"
          onClick={() =>
            setViewport(
              zoomAtPoint(viewport, vpSize.width / 2, vpSize.height / 2, viewport.zoom + 0.15),
            )
          }
          className="w-7 h-7 rounded-full flex items-center justify-center text-ink-secondary hover:bg-surface-elevated"
        >
          <Plus className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          title="适应屏幕"
          onClick={() => fitViewport(vpSize.width, vpSize.height)}
          className="w-7 h-7 rounded-full flex items-center justify-center text-ink-secondary hover:bg-surface-elevated"
        >
          <Maximize2 className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          title="自动重排布局（防重叠）"
          onClick={() => {
            void autoLayoutCanvas('LR', true).then(() => {
              fitViewport(vpSize.width, vpSize.height);
              pushToast('已完成横向自动重排布局', 'success');
            });
          }}
          className="w-7 h-7 rounded-full flex items-center justify-center text-ink-secondary hover:bg-surface-elevated hover:text-brand"
        >
          <LayoutGrid className="w-3.5 h-3.5" />
        </button>
      </div>

      {/* Updream-Style Collapsible Bottom-Left SVG Minimap */}
      <div
        onPointerDown={(e) => e.stopPropagation()}
        className="absolute bottom-3.5 left-3.5 z-[280]"
      >
        {minimapOpen ? (
          <div className="vd-glass rounded-2xl overflow-hidden w-[204px]">
            <div className="px-2.5 py-1 border-b border-line-subtle flex items-center justify-between text-[11px] text-ink-secondary">
              <span>小地图</span>
              <button
                type="button"
                onClick={() => setMinimapOpen(false)}
                className="hover:text-ink-primary"
              >
                <Minus className="w-3.5 h-3.5" />
              </button>
            </div>
            <div className="p-2 bg-surface-base/45">
              <svg
                width={mini.mapW}
                height={mini.mapH}
                onClick={(e) => {
                  const r = e.currentTarget.getBoundingClientRect();
                  const wx = (e.clientX - r.left) / mini.scale + mini.minX;
                  const wy = (e.clientY - r.top) / mini.scale + mini.minY;
                  setViewport({
                    ...viewport,
                    x: vpSize.width / 2 - wx * viewport.zoom,
                    y: vpSize.height / 2 - wy * viewport.zoom,
                  });
                }}
                className="cursor-crosshair block"
              >
                {nodes.map((n) => {
                  const p = mini.toM(n.x, n.y);
                  return (
                    <rect
                      key={n.nodeId}
                      x={p.x}
                      y={p.y}
                      width={Math.max(4, n.width * mini.scale)}
                      height={Math.max(3, n.height * mini.scale)}
                      rx={2}
                      fill={
                        selectedNodeIds.includes(n.nodeId) ? '#4f8cff' : 'rgba(148,163,184,0.55)'
                      }
                    />
                  );
                })}
                <rect
                  x={mini.vpTL.x}
                  y={mini.vpTL.y}
                  width={Math.max(12, mini.vpW)}
                  height={Math.max(10, mini.vpH)}
                  rx={2}
                  fill="rgba(79,140,255,0.12)"
                  stroke="#4f8cff"
                  strokeWidth={1.2}
                />
              </svg>
            </div>
          </div>
        ) : (
          <button
            type="button"
            onClick={() => setMinimapOpen(true)}
            className="vd-glass h-8 px-3 rounded-full flex items-center gap-1.5 text-xs text-ink-secondary hover:text-ink-primary"
          >
            <MapIcon className="w-3.5 h-3.5 text-brand" />
            小地图
          </button>
        )}
      </div>

      {/* Context Menu (零间隙桥接 + 防抖 2级/3级级联子菜单 + 严格隔离滚轮) */}
      {ctxMenu && (
        <>
          <div
            className="fixed inset-0 z-[900]"
            onPointerDown={(e) => {
              e.stopPropagation();
              closeAllMenus();
            }}
            onWheel={(e) => e.stopPropagation()}
            onContextMenu={(e) => {
              e.preventDefault();
              e.stopPropagation();
              closeAllMenus();
            }}
          />
          {(() => {
            const menuLeft = Math.min(ctxMenu.cx, window.innerWidth - 244);
            const menuTop = Math.min(ctxMenu.cy, window.innerHeight - 380);
            const flipL2Left = menuLeft + 224 + 216 > window.innerWidth;
            const flipL3Left = flipL2Left || menuLeft + 224 + 216 + 220 > window.innerWidth;
            const spawnAtCtx = async (proto: NodePrototypeManifest) => {
              if (ctxMenu.type !== 'blank') return;
              await addNodeFromPrototype(proto.prototypeId, ctxMenu.wx, ctxMenu.wy);
              closeAllMenus();
            };

            return (
              <div
                style={{ left: menuLeft, top: menuTop }}
                onPointerDown={(e) => e.stopPropagation()}
                onWheel={(e) => e.stopPropagation()}
                onMouseEnter={cancelMenuClose}
                onMouseLeave={scheduleMenuClose}
                className="vd-glass-strong vd-ui-scaled fixed z-[910] w-56 rounded-2xl p-1.5 text-ink-primary overflow-visible"
              >
                {ctxMenu.type === 'blank' ? (
                  <div className="space-y-0.5">
                    <div className="px-2.5 py-1 text-[10px] font-bold uppercase text-ink-muted">
                      添加节点
                    </div>

                    {/* 1. 基础直达节点：文字 / 执行 / 模块 */}
                    {catalog.baseDirect.map((proto) => (
                      <button
                        key={proto.prototypeId}
                        type="button"
                        onMouseEnter={() => {
                          cancelMenuClose();
                          setActiveL1(null);
                          setActiveL2(null);
                        }}
                        onClick={() => void spawnAtCtx(proto)}
                        className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 hover:bg-surface-elevated"
                      >
                        <span
                          className="w-2 h-2 rounded-full shrink-0"
                          style={{ backgroundColor: proto.accentColor }}
                        />
                        <span className="truncate">{proto.displayName}</span>
                      </button>
                    ))}

                    {/* 2. 文件节点（二级菜单，零间隙 pl-1.5 / pr-1.5 桥接） */}
                    {catalog.fileProtos.length > 0 && (
                      <div
                        className="relative"
                        onMouseEnter={() => {
                          cancelMenuClose();
                          setActiveL1('file');
                          setActiveL2(null);
                        }}
                      >
                        <button
                          type="button"
                          onClick={() => setActiveL1((v) => (v === 'file' ? null : 'file'))}
                          className={`w-full flex items-center justify-between rounded-xl px-2.5 py-1.5 ${
                            activeL1 === 'file'
                              ? 'bg-surface-elevated'
                              : 'hover:bg-surface-elevated'
                          }`}
                        >
                          <span className="flex items-center gap-2">
                            <FileText className="w-3.5 h-3.5 text-emerald-400 shrink-0" />
                            <span>文件节点</span>
                          </span>
                          <ChevronRight className="w-3.5 h-3.5 text-ink-muted" />
                        </button>

                        {activeL1 === 'file' && (
                          <div
                            onMouseEnter={cancelMenuClose}
                            onWheel={(e) => e.stopPropagation()}
                            className={`absolute top-0 z-[920] ${
                              flipL2Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                            }`}
                          >
                            <div className="vd-glass-strong w-44 rounded-xl p-1.5 space-y-0.5">
                              {catalog.fileProtos.map((proto) => (
                                <button
                                  key={proto.prototypeId}
                                  type="button"
                                  onClick={() => void spawnAtCtx(proto)}
                                  className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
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
                    )}

                    {/* 2.5 编排与协同（二级菜单：人机审批门禁 / 视觉分组框 / 核查清单 / 子画布传送门） */}
                    {catalog.workflowProtos.length > 0 && (
                      <div
                        className="relative"
                        onMouseEnter={() => {
                          cancelMenuClose();
                          setActiveL1('workflow');
                          setActiveL2(null);
                        }}
                      >
                        <button
                          type="button"
                          onClick={() => setActiveL1((v) => (v === 'workflow' ? null : 'workflow'))}
                          className={`w-full flex items-center justify-between rounded-xl px-2.5 py-1.5 ${
                            activeL1 === 'workflow'
                              ? 'bg-surface-elevated'
                              : 'hover:bg-surface-elevated'
                          }`}
                        >
                          <span className="flex items-center gap-2">
                            <Package className="w-3.5 h-3.5 text-amber-400 shrink-0" />
                            <span>编排与协同</span>
                          </span>
                          <ChevronRight className="w-3.5 h-3.5 text-ink-muted" />
                        </button>

                        {activeL1 === 'workflow' && (
                          <div
                            onMouseEnter={cancelMenuClose}
                            onWheel={(e) => e.stopPropagation()}
                            className={`absolute top-0 z-[920] ${
                              flipL2Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                            }`}
                          >
                            <div className="vd-glass-strong w-44 rounded-xl p-1.5 space-y-0.5">
                              {catalog.workflowProtos.map((proto) => (
                                <button
                                  key={proto.prototypeId}
                                  type="button"
                                  title={proto.description}
                                  onClick={() => void spawnAtCtx(proto)}
                                  className="w-full flex items-center gap-2 rounded-lg px-2.5 py-1.5 hover:bg-surface-elevated"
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
                    )}

                    {/* 3. 行为节点（二级：组合/修饰/叶子 → 三级：全部 14 种 Momos 行为树节点） */}
                    {catalog.behaviorGroups.length > 0 && (
                      <div
                        className="relative"
                        onMouseEnter={() => {
                          cancelMenuClose();
                          setActiveL1('behavior');
                        }}
                      >
                        <button
                          type="button"
                          onClick={() => setActiveL1((v) => (v === 'behavior' ? null : 'behavior'))}
                          className={`w-full flex items-center justify-between rounded-xl px-2.5 py-1.5 ${
                            activeL1 === 'behavior'
                              ? 'bg-surface-elevated'
                              : 'hover:bg-surface-elevated'
                          }`}
                        >
                          <span className="flex items-center gap-2">
                            <Bot className="w-3.5 h-3.5 text-sky-400 shrink-0" />
                            <span>行为节点</span>
                          </span>
                          <ChevronRight className="w-3.5 h-3.5 text-ink-muted" />
                        </button>

                        {activeL1 === 'behavior' && (
                          <div
                            onMouseEnter={cancelMenuClose}
                            onWheel={(e) => e.stopPropagation()}
                            className={`absolute top-0 z-[920] ${
                              flipL2Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                            }`}
                          >
                            <div className="vd-glass-strong w-44 rounded-xl p-1.5 space-y-0.5">
                              {catalog.behaviorGroups.map((grp) => (
                                <div
                                  key={grp.id}
                                  className="relative"
                                  onMouseEnter={() => {
                                    cancelMenuClose();
                                    setActiveL2(`bt:${grp.id}`);
                                  }}
                                >
                                  <button
                                    type="button"
                                    onClick={() =>
                                      setActiveL2((v) =>
                                        v === `bt:${grp.id}` ? null : `bt:${grp.id}`,
                                      )
                                    }
                                    className={`w-full flex items-center justify-between rounded-lg px-2.5 py-1.5 ${
                                      activeL2 === `bt:${grp.id}`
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

                                  {activeL2 === `bt:${grp.id}` && (
                                    <div
                                      onMouseEnter={cancelMenuClose}
                                      onWheel={(e) => e.stopPropagation()}
                                      className={`absolute top-0 z-[930] ${
                                        flipL3Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                                      }`}
                                    >
                                      <div className="vd-glass-strong w-52 max-h-[280px] overflow-y-auto rounded-xl p-1.5 space-y-0.5">
                                        {grp.items.map((proto) => (
                                          <button
                                            key={proto.prototypeId}
                                            type="button"
                                            title={proto.description}
                                            onClick={() => void spawnAtCtx(proto)}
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
                              ))}
                            </div>
                          </div>
                        )}
                      </div>
                    )}

                    {/* 4. 模组节点（二级：各已启用模组 → 三级：具体节点原型） */}
                    {catalog.modGroups.length > 0 && (
                      <div
                        className="relative"
                        onMouseEnter={() => {
                          cancelMenuClose();
                          setActiveL1('mod');
                        }}
                      >
                        <button
                          type="button"
                          onClick={() => setActiveL1((v) => (v === 'mod' ? null : 'mod'))}
                          className={`w-full flex items-center justify-between rounded-xl px-2.5 py-1.5 ${
                            activeL1 === 'mod' ? 'bg-surface-elevated' : 'hover:bg-surface-elevated'
                          }`}
                        >
                          <span className="flex items-center gap-2">
                            <Puzzle className="w-3.5 h-3.5 text-violet-400 shrink-0" />
                            <span>模组节点 ({catalog.modGroups.length})</span>
                          </span>
                          <ChevronRight className="w-3.5 h-3.5 text-ink-muted" />
                        </button>

                        {activeL1 === 'mod' && (
                          <div
                            onMouseEnter={cancelMenuClose}
                            onWheel={(e) => e.stopPropagation()}
                            className={`absolute top-0 z-[920] ${
                              flipL2Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                            }`}
                          >
                            <div className="vd-glass-strong w-52 rounded-xl p-1.5 space-y-0.5">
                              {catalog.modGroups.map((mod) => (
                                <div
                                  key={mod.modId}
                                  className="relative"
                                  onMouseEnter={() => {
                                    cancelMenuClose();
                                    setActiveL2(`mod:${mod.modId}`);
                                  }}
                                >
                                  <button
                                    type="button"
                                    onClick={() =>
                                      setActiveL2((v) =>
                                        v === `mod:${mod.modId}` ? null : `mod:${mod.modId}`,
                                      )
                                    }
                                    className={`w-full flex items-center justify-between rounded-lg px-2.5 py-1.5 ${
                                      activeL2 === `mod:${mod.modId}`
                                        ? 'bg-surface-elevated'
                                        : 'hover:bg-surface-elevated'
                                    }`}
                                  >
                                    <span className="truncate">{mod.modName}</span>
                                    <ChevronRight className="w-3.5 h-3.5 text-ink-muted shrink-0" />
                                  </button>

                                  {activeL2 === `mod:${mod.modId}` && (
                                    <div
                                      onMouseEnter={cancelMenuClose}
                                      onWheel={(e) => e.stopPropagation()}
                                      className={`absolute top-0 z-[930] ${
                                        flipL3Left ? 'right-full pr-1.5' : 'left-full pl-1.5'
                                      }`}
                                    >
                                      <div className="vd-glass-strong w-52 max-h-[280px] overflow-y-auto rounded-xl p-1.5 space-y-0.5">
                                        {mod.items.map((proto) => (
                                          <button
                                            key={proto.prototypeId}
                                            type="button"
                                            title={proto.description}
                                            onClick={() => void spawnAtCtx(proto)}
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
                              ))}
                            </div>
                          </div>
                        )}
                      </div>
                    )}

                    <div className="my-1 h-px bg-line-subtle" />
                    <button
                      type="button"
                      onClick={() => {
                        onBindLocalFile(undefined, { x: ctxMenu.wx, y: ctxMenu.wy });
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 text-brand hover:bg-brand/10"
                    >
                      <Upload className="w-3.5 h-3.5" />
                      导入本地文件
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        openModManager('mods');
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 hover:bg-surface-elevated"
                    >
                      <Package className="w-3.5 h-3.5 text-ink-secondary" />
                      管理模组与模板
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        fitViewport(vpSize.width, vpSize.height);
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 hover:bg-surface-elevated"
                    >
                      <Maximize2 className="w-3.5 h-3.5 text-ink-secondary" />
                      适应屏幕
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        void autoLayoutCanvas('LR', true).then(() => {
                          fitViewport(vpSize.width, vpSize.height);
                          pushToast('已完成横向自动重排布局', 'success');
                        });
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 hover:bg-surface-elevated"
                    >
                      <LayoutGrid className="w-3.5 h-3.5 text-sky-400" />
                      自动重排布局 (横向 LR)
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        void autoLayoutCanvas('TB', true).then(() => {
                          fitViewport(vpSize.width, vpSize.height);
                          pushToast('已完成纵向自动重排布局', 'success');
                        });
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 hover:bg-surface-elevated"
                    >
                      <LayoutGrid className="w-3.5 h-3.5 text-emerald-400" />
                      自动重排布局 (纵向 TB)
                    </button>
                  </div>
                ) : (
                  <div className="space-y-0.5">
                    <div className="px-2.5 py-1 font-semibold text-ink-muted truncate">
                      {ctxMenu.node.title}
                    </div>
                    {ctxMenu.node.primitiveKind === 'executionContainer' && (
                      <button
                        type="button"
                        onClick={() => {
                          onRunExecution(ctxMenu.node.nodeId);
                          closeAllMenus();
                        }}
                        className="w-full text-left rounded-xl px-2.5 py-1.5 text-brand hover:bg-brand/10 font-medium"
                      >
                        运行脚本
                      </button>
                    )}
                    <button
                      type="button"
                      onClick={() => {
                        deleteNodeById(ctxMenu.node.nodeId);
                        closeAllMenus();
                      }}
                      className="w-full flex items-center gap-2 rounded-xl px-2.5 py-1.5 text-rose-400 hover:bg-rose-500/10"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                      删除节点
                    </button>
                  </div>
                )}
              </div>
            );
          })()}
        </>
      )}
    </div>
  );
}
