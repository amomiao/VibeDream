import type { CanvasEdgeIR, CanvasNodeIR, GraphViewportIR } from '@/bridge/contractTypes';
import { buildBezierPath, worldToScreen } from '@/lib/canvasMath';
import { evaluateCanvasEdgeUsage } from '@/lib/edgeUsage';
import { type DraftEdgeState, useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useMemo } from 'react';

interface SemanticEdgeLayerProps {
  nodes: CanvasNodeIR[];
  edges: CanvasEdgeIR[];
  viewport: GraphViewportIR;
  selectedNodeIds: string[];
  selectedEdgeId: string | null;
  draftEdge: DraftEdgeState | null;
  onSelectEdge: (edgeId: string) => void;
  onDeleteEdge: (edgeId: string) => void;
}

function getSourceAnchor(node: CanvasNodeIR, sourceSlotId?: string, branch?: string) {
  if (node.primitiveKind === 'executionContainer' && node.tailAttachment) {
    const tailLeft = node.x + node.width + 52;
    const tailWidth = 220;
    const outs = node.tailAttachment.outputs;
    if (outs && outs.length > 0) {
      let tabIdx = outs.findIndex(
        (o) => sourceSlotId && o.outputId.toLowerCase() === sourceSlotId.toLowerCase(),
      );
      if (tabIdx < 0) {
        tabIdx = Math.max(0, Math.min(outs.length - 1, node.tailAttachment.activeOutputIndex ?? 0));
      }
      // 每个右侧垂直页签高度约 28px + 4px 间距，起始 top=6px，精确从对应页签 '+' 端口中心拉出，杜绝连线重合
      return {
        x: tailLeft + tailWidth + 64,
        y: node.y + 20 + tabIdx * 32,
      };
    }
    return {
      x: tailLeft + tailWidth,
      y: node.y + 84,
    };
  }
  if (
    node.primitiveKind === 'behaviorContainer' &&
    (node.behavior?.controlKind ?? 'condition') === 'condition'
  ) {
    const ratio = branch === 'falseBranch' || sourceSlotId === 'false' ? 0.72 : 0.34;
    return { x: node.x + node.width, y: node.y + node.height * ratio };
  }
  if (node.primitiveKind === 'moduleContainer') {
    const hasSummary = Boolean(
      node.summary?.trim() &&
        !node.summary.includes('文本大头') &&
        !node.summary.includes('ConfigIR 结构条目'),
    );
    const headerH = hasSummary ? 62 : 42;
    if (sourceSlotId) {
      const idx = node.slots.findIndex((s) => s.slotId === sourceSlotId);
      if (idx >= 0) {
        // 小条目位于居中窄竖矩形内部（左/右缩进 18px + px-2.5 10px = 28px）
        return { x: node.x + node.width - 28, y: node.y + headerH + 23 + idx * 34 };
      }
    }
    // 大头自身发端（仅指向，居中于大头右边界）
    return { x: node.x + node.width, y: node.y + headerH / 2 };
  }
  return { x: node.x + node.width, y: node.y + node.height / 2 };
}

function getTargetAnchor(node: CanvasNodeIR, targetSlotId?: string) {
  if (node.primitiveKind === 'moduleContainer') {
    const hasSummary = Boolean(
      node.summary?.trim() &&
        !node.summary.includes('文本大头') &&
        !node.summary.includes('ConfigIR 结构条目'),
    );
    const headerH = hasSummary ? 62 : 42;
    if (targetSlotId) {
      const idx = node.slots.findIndex((s) => s.slotId === targetSlotId);
      if (idx >= 0) {
        // 收点线头精确进入小条目方块左边界内（node.x + 28）
        return { x: node.x + 28, y: node.y + headerH + 23 + idx * 34 };
      }
    }
    // 大头自身收端（居中于大头左边界）
    return { x: node.x, y: node.y + headerH / 2 };
  }
  return { x: node.x, y: node.y + node.height / 2 };
}

export function SemanticEdgeLayer({
  nodes,
  edges,
  viewport,
  selectedNodeIds,
  selectedEdgeId,
  draftEdge,
  onSelectEdge,
  onDeleteEdge,
}: SemanticEdgeLayerProps) {
  const enabledProfiles = useGraphCanvasStore((s) => s.enabledProfiles);
  const allMods = useGraphCanvasStore((s) => s.allMods);

  const nodeMap = useMemo(() => new Map(nodes.map((n) => [n.nodeId, n])), [nodes]);
  const selectedSet = useMemo(() => new Set(selectedNodeIds), [selectedNodeIds]);
  const edgeUsageMap = useMemo(
    () => evaluateCanvasEdgeUsage(nodes, edges, enabledProfiles, allMods),
    [nodes, edges, enabledProfiles, allMods],
  );

  return (
    <svg className="absolute inset-0 w-full h-full pointer-events-none z-[15] overflow-visible">
      {edges.map((edge) => {
        const src = nodeMap.get(edge.sourceNodeId);
        const tgt = nodeMap.get(edge.targetNodeId);
        if (!src || !tgt) return null;

        const p1w = getSourceAnchor(src, edge.sourceSlotId, edge.branchKind);
        const p2w = getTargetAnchor(tgt, edge.targetSlotId);
        const p1 = worldToScreen(p1w.x, p1w.y, viewport);
        const p2 = worldToScreen(p2w.x, p2w.y, viewport);
        const d = buildBezierPath(p1.x, p1.y, p2.x, p2.y);

        const isSel = selectedEdgeId === edge.edgeId;
        const touchesSelectedNode =
          selectedSet.has(edge.sourceNodeId) || selectedSet.has(edge.targetNodeId);
        const usage = edgeUsageMap.get(edge.edgeId);
        const isUnused = usage ? !usage.used : false;

        let strokeColor = touchesSelectedNode ? 'var(--vd-edge-selected)' : 'var(--vd-edge-normal)';
        if (edge.semanticKind === 'typeAssociation') {
          strokeColor = 'var(--vd-edge-type)';
        } else if (edge.semanticKind === 'stateTransition') {
          strokeColor =
            edge.branchKind === 'falseBranch' ? 'var(--vd-edge-false)' : 'var(--vd-edge-true)';
        }
        if (isSel) {
          strokeColor = 'var(--vd-edge-selected)';
        }

        const midX = (p1.x + p2.x) / 2;
        const midY = (p1.y + p2.y) / 2;

        return (
          <g key={edge.edgeId} className="pointer-events-auto cursor-pointer">
            {isUnused && usage?.reason && <title>{usage.reason}</title>}
            {/* Wide invisible hit target: stop pointerdown so canvas marquee doesn't steal edge selection */}
            <path
              d={d}
              fill="none"
              stroke="transparent"
              strokeWidth={18}
              onPointerDown={(e) => {
                e.stopPropagation();
                onSelectEdge(edge.edgeId);
              }}
              onContextMenu={(e) => {
                e.preventDefault();
                e.stopPropagation();
                onSelectEdge(edge.edgeId);
              }}
            />
            <path
              d={d}
              fill="none"
              stroke={strokeColor}
              strokeWidth={isSel ? 3.2 : touchesSelectedNode ? 2.6 : 2.1}
              strokeDasharray={isUnused ? '3 6' : undefined}
              strokeLinecap="round"
              opacity={isUnused ? (isSel ? 0.85 : 0.52) : isSel || touchesSelectedNode ? 1 : 0.85}
              style={{ pointerEvents: 'none' }}
            />
            {isSel && (
              <path
                d={d}
                fill="none"
                stroke={strokeColor}
                strokeWidth={3}
                strokeLinecap="round"
                className="vd-edge-glow-flow"
                style={{ pointerEvents: 'none' }}
              />
            )}

            {(edge.label || edge.branchKind !== 'default') && (
              <g transform={`translate(${midX}, ${midY - (isSel ? 24 : 10)})`}>
                <rect
                  x={-40}
                  y={-10}
                  width={80}
                  height={20}
                  rx={10}
                  fill="var(--vd-bg-panel)"
                  stroke={strokeColor}
                  strokeWidth={1.5}
                />
                <text
                  textAnchor="middle"
                  dominantBaseline="central"
                  fill="var(--vd-text-primary)"
                  fontSize={10}
                  fontWeight={600}
                >
                  {edge.label || (edge.branchKind === 'falseBranch' ? 'False' : 'True')}
                </text>
              </g>
            )}

            {/* Selected Edge Action Pill: Click to Delete */}
            {isSel && (
              <g
                transform={`translate(${midX}, ${midY})`}
                onPointerDown={(e) => {
                  e.stopPropagation();
                  onDeleteEdge(edge.edgeId);
                }}
                className="cursor-pointer"
              >
                <title>删除此连线 (Delete)</title>
                <rect
                  x={-34}
                  y={-12}
                  width={68}
                  height={24}
                  rx={12}
                  fill="#dc2626"
                  stroke="#ffffff"
                  strokeWidth={1.5}
                />
                <text
                  textAnchor="middle"
                  dominantBaseline="central"
                  fill="#ffffff"
                  fontSize={11}
                  fontWeight={700}
                >
                  × 删除
                </text>
              </g>
            )}
          </g>
        );
      })}

      {/* Live Draft Rubber-Band Edge */}
      {draftEdge &&
        (() => {
          const src = nodeMap.get(draftEdge.sourceNodeId);
          if (!src) return null;
          const p1w = getSourceAnchor(src, draftEdge.sourceSlotId, draftEdge.sourceBranch);
          const p1 = worldToScreen(p1w.x, p1w.y, viewport);
          const p2 = worldToScreen(draftEdge.cursorWorldX, draftEdge.cursorWorldY, viewport);
          const d = buildBezierPath(p1.x, p1.y, p2.x, p2.y);
          const stroke =
            draftEdge.semanticKind === 'typeAssociation'
              ? 'var(--vd-edge-type)'
              : draftEdge.sourceBranch === 'falseBranch'
                ? 'var(--vd-edge-false)'
                : draftEdge.sourceBranch === 'trueBranch'
                  ? 'var(--vd-edge-true)'
                  : 'var(--vd-accent)';
          return <path d={d} fill="none" stroke={stroke} strokeWidth={2.5} strokeDasharray="6 4" />;
        })()}
    </svg>
  );
}
