import type {
  CanvasEdgeIR,
  CanvasNodeIR,
  ModExecutionProfile,
  ModManifest,
} from '@/bridge/contractTypes';
import {
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
} from '@/lib/executionPresets';

export type AssetMediaKind = 'image' | 'video' | 'audio' | 'text' | 'file';

export interface EdgeUsageInfo {
  used: boolean;
  reason?: string;
  kind: AssetMediaKind;
  indexInKind: number;
  limit?: number;
}

const IMAGE_EXT_RE = /\.(png|jpg|jpeg|webp|gif|bmp)$/i;
const VIDEO_EXT_RE = /\.(mp4|webm|mov|mkv)$/i;
const AUDIO_EXT_RE = /\.(mp3|wav|ogg|flac|m4a)$/i;

/** 推断任意源节点对外输出的有效媒体类别（支持多产物小尾巴按 sourceSlotId 精确识别对应输出页签类型） */
export function classifyNodeMediaKind(node: CanvasNodeIR, sourceSlotId?: string): AssetMediaKind {
  if (node.primitiveKind === 'textContainer') return 'text';

  if (node.primitiveKind === 'fileContainer') {
    if (node.fileSubKind === 'image') return 'image';
    if (node.fileSubKind === 'video') return 'video';
    if (node.fileSubKind === 'audio') return 'audio';
    if (node.fileSubKind === 'text' || node.fileSubKind === 'code') return 'text';
    const fp = node.filePath ?? '';
    if (IMAGE_EXT_RE.test(fp)) return 'image';
    if (VIDEO_EXT_RE.test(fp)) return 'video';
    if (AUDIO_EXT_RE.test(fp)) return 'audio';
    return 'file';
  }

  if (node.primitiveKind === 'executionContainer' && node.tailAttachment) {
    let outKind = node.tailAttachment.outputKind?.toLowerCase() ?? '';
    let rel = node.tailAttachment.fileRelativePath ?? '';
    const outs = node.tailAttachment.outputs;
    if (outs && outs.length > 0) {
      const matched =
        sourceSlotId && sourceSlotId !== '__tail__'
          ? outs.find((o) => o.outputId.toLowerCase() === sourceSlotId.toLowerCase())
          : undefined;
      const picked =
        matched ??
        outs[Math.max(0, Math.min(outs.length - 1, node.tailAttachment.activeOutputIndex ?? 0))];
      if (picked) {
        outKind = picked.outputKind?.toLowerCase() ?? outKind;
        rel = picked.fileRelativePath ?? rel;
      }
    }
    if (outKind === 'image' || IMAGE_EXT_RE.test(rel)) return 'image';
    if (outKind === 'video' || VIDEO_EXT_RE.test(rel)) return 'video';
    if (outKind === 'audio' || AUDIO_EXT_RE.test(rel)) return 'audio';
    if (outKind === 'text') return 'text';
    return 'file';
  }

  if (node.primitiveKind === 'moduleContainer') return 'file';
  return 'text';
}

/** 解析执行节点当前激活配置文件声明的各类型输入上限（未声明某类型则不限制） */
export function resolveExecutionInputLimits(
  targetNode: CanvasNodeIR,
  enabledProfiles: ModExecutionProfile[],
  allMods: ModManifest[],
): Partial<Record<AssetMediaKind, number>> {
  const presets = resolveExecutionProfilesForNode(targetNode.modId, enabledProfiles);
  const activeId = resolveDefaultProfileIdForNode(targetNode, presets, allMods);
  const active = presets.find((p) => p.id === activeId);

  const limits: Partial<Record<AssetMediaKind, number>> = {};
  if (active?.inputLimits) {
    for (const [k, v] of Object.entries(active.inputLimits)) {
      const lower = k.toLowerCase() as AssetMediaKind;
      if (typeof v === 'number' && v >= 0) {
        limits[lower] = v;
      }
    }
  }

  // 兼容：若配置参数中存在 maxRefImages（且用户可能实时改过该参数），动态同步到 image 上限
  const paramMaxRef = targetNode.execution?.parameters?.maxRefImages;
  if (paramMaxRef !== undefined && paramMaxRef.trim() !== '') {
    const parsed = Number.parseInt(paramMaxRef, 10);
    if (!Number.isNaN(parsed) && parsed >= 0) {
      limits.image = parsed;
    }
  } else if (limits.image === undefined && typeof active?.defaultRefMediaCount === 'number') {
    limits.image = active.defaultRefMediaCount;
  }

  return limits;
}

/**
 * 评估整张画布所有连线是否会被目标执行节点实际使用：
 * - 节点间连线不阻止连接，连接后据此判定：类型不支持 (limit === 0) 或超出该类型数量上限时标记 used=false（前端绘点虚线）。
 */
export function evaluateCanvasEdgeUsage(
  nodes: CanvasNodeIR[],
  edges: CanvasEdgeIR[],
  enabledProfiles: ModExecutionProfile[],
  allMods: ModManifest[],
): Map<string, EdgeUsageInfo> {
  const result = new Map<string, EdgeUsageInfo>();
  const nodeMap = new Map(nodes.map((n) => [n.nodeId, n]));

  // 按目标执行节点分组评估
  const incomingByTarget = new Map<string, CanvasEdgeIR[]>();
  for (const edge of edges) {
    const list = incomingByTarget.get(edge.targetNodeId) ?? [];
    list.push(edge);
    incomingByTarget.set(edge.targetNodeId, list);
  }

  for (const [targetId, incoming] of incomingByTarget.entries()) {
    const target = nodeMap.get(targetId);
    if (!target || target.primitiveKind !== 'executionContainer') {
      for (const edge of incoming) {
        const src = nodeMap.get(edge.sourceNodeId);
        result.set(edge.edgeId, {
          used: true,
          kind: src ? classifyNodeMediaKind(src, edge.sourceSlotId) : 'text',
          indexInKind: 0,
        });
      }
      continue;
    }

    const limits = resolveExecutionInputLimits(target, enabledProfiles, allMods);
    const counters: Record<AssetMediaKind, number> = {
      image: 0,
      video: 0,
      audio: 0,
      text: 0,
      file: 0,
    };

    for (const edge of incoming) {
      const src = nodeMap.get(edge.sourceNodeId);
      const kind: AssetMediaKind = src ? classifyNodeMediaKind(src, edge.sourceSlotId) : 'text';
      const idx = counters[kind];
      counters[kind] = idx + 1;

      // 模块节点（配置覆写类，如 video-gen.profile_config）通过 TypeAssociation 接入时始终视为生效
      if (src?.primitiveKind === 'moduleContainer' || edge.semanticKind === 'typeAssociation') {
        result.set(edge.edgeId, { used: true, kind, indexInKind: idx });
        continue;
      }

      const limit = limits[kind];
      if (limit === undefined) {
        result.set(edge.edgeId, { used: true, kind, indexInKind: idx });
      } else if (limit === 0) {
        result.set(edge.edgeId, {
          used: false,
          reason: `当前执行配置未使用 ${kind} 类型输入`,
          kind,
          indexInKind: idx,
          limit,
        });
      } else if (idx >= limit) {
        result.set(edge.edgeId, {
          used: false,
          reason: `超出 ${kind} 类型上限 (${limit})，此连线暂不生效`,
          kind,
          indexInKind: idx,
          limit,
        });
      } else {
        result.set(edge.edgeId, { used: true, kind, indexInKind: idx, limit });
      }
    }
  }

  return result;
}
