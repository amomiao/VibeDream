import type { CanvasEdgeIR, CanvasNodeIR } from '@/bridge/contractTypes';
import { invokeHost, resolveLocalAssetUrl } from '@/bridge/ipcBridge';
import {
  type AssetMediaKind,
  type EdgeUsageInfo,
  evaluateCanvasEdgeUsage,
  resolveExecutionInputLimits,
} from '@/lib/edgeUsage';
import {
  type ExecutionModelPreset,
  buildFlexibleMediaSlots,
  computeRecommendedTimeoutMs,
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
  resolveParamControl,
  saveCustomExecutionPreset,
} from '@/lib/executionPresets';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  ArrowUp,
  ChevronDown,
  CopyPlus,
  FileCode2,
  FileText,
  Image as ImageIcon,
  ListFilter,
  Music,
  Pin,
  PinOff,
  Play,
  Plus,
  RefreshCw,
  Settings2,
  SlidersHorizontal,
  Square,
  Terminal,
  X,
} from 'lucide-react';
import { Fragment, useCallback, useEffect, useMemo, useRef, useState } from 'react';

interface ExecutionComposerBarProps {
  node: CanvasNodeIR;
  allNodes: CanvasNodeIR[];
  edges: CanvasEdgeIR[];
  pinned: boolean;
  onTogglePin: () => void;
  onRunExecution: (nodeId: string) => void;
}

interface UpstreamEntry {
  edge: CanvasEdgeIR;
  node: CanvasNodeIR;
  usage: EdgeUsageInfo;
}

interface MentionMatch {
  start: number;
  end: number;
  query: string;
}

const KIND_ORDER: AssetMediaKind[] = ['image', 'video', 'audio', 'text', 'file'];
const KIND_LABEL: Record<AssetMediaKind, string> = {
  image: '图',
  video: '视',
  audio: '音',
  text: '文',
  file: '件',
};

const VIDEO_EXT_RE = /\.(mp4|webm|mov|mkv)$/i;
const IMAGE_EXT_RE = /\.(png|jpg|jpeg|webp|gif|bmp)$/i;
const MENTION_TRIGGER_RE = /(?:^|[\s,，。;；(（])@([^\s@]*)$/;

function clampNumber(val: number, min?: number, max?: number): number {
  let out = val;
  if (typeof min === 'number' && Number.isFinite(min)) out = Math.max(min, out);
  if (typeof max === 'number' && Number.isFinite(max)) out = Math.min(max, out);
  return out;
}

/** 上游视频节点缩略图（加载元数据后自动定位首帧并显示时长角标） */
function UpstreamVideoThumb({ src }: { src: string }) {
  const [durLabel, setDurLabel] = useState('');
  return (
    <div className="relative w-full h-full bg-black">
      <video
        src={src}
        muted
        playsInline
        preload="metadata"
        onLoadedMetadata={(e) => {
          const v = e.currentTarget;
          if (Number.isFinite(v.duration) && v.duration > 0) {
            setDurLabel(`${v.duration.toFixed(1)}s`);
            try {
              v.currentTime = Math.min(0.1, v.duration * 0.05);
            } catch {
              // ignore
            }
          }
        }}
        className="w-full h-full object-cover pointer-events-none"
      />
      <span className="absolute inset-0 flex items-center justify-center pointer-events-none">
        <span className="w-5 h-5 rounded-full bg-black/65 text-white flex items-center justify-center">
          <Play className="w-3 h-3 fill-current ml-0.5" />
        </span>
      </span>
      {durLabel && (
        <span className="absolute left-1 bottom-1 px-1 rounded bg-black/75 text-[9.5px] leading-tight text-white font-mono">
          {durLabel}
        </span>
      )}
    </div>
  );
}

/**
 * 执行节点专属下方悬浮 Composer（作为画布世界层元素锚定在执行节点正下方，随画布同步缩放）：
 * - 支持「常驻」按钮；
 * - 启用素材点击在光标处精确插入 `@xxx`，未启用素材不触发插入仅保留右上 × 断连；
 * - 提示词框实时监听 `@` 文本输入，弹出已启用上游素材联想列表（键盘 ↑↓ Enter/Tab 选中）；
 * - 参数面板严格遵循预设参数与控件类型（下拉框 / 布尔开关 / 选框 / Range 滑条+钳制数字框），移除自由增删行。
 */
export function ExecutionComposerBar({
  node,
  allNodes,
  edges,
  pinned,
  onTogglePin,
  onRunExecution,
}: ExecutionComposerBarProps) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const removeEdge = useGraphCanvasStore((s) => s.removeEdge);
  const cancelSingleNode = useGraphCanvasStore((s) => s.cancelSingleNode);
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const enabledProfiles = useGraphCanvasStore((s) => s.enabledProfiles);
  const allMods = useGraphCanvasStore((s) => s.allMods);
  const setExecConfigNodeId = useWorkspaceUiStore((s) => s.setExecConfigNodeId);
  const setExecLogNodeId = useWorkspaceUiStore((s) => s.setExecLogNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const [customVersion, setCustomVersion] = useState(0);
  const [profileMenuOpen, setProfileMenuOpen] = useState(false);
  const [paramPopoverOpen, setParamPopoverOpen] = useState(false);
  const [detailPopoverOpen, setDetailPopoverOpen] = useState(false);
  const [mentionMatch, setMentionMatch] = useState<MentionMatch | null>(null);
  const [mentionIndex, setMentionIndex] = useState(0);

  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const cursorRef = useRef<{ start: number; end: number }>({ start: 0, end: 0 });

  const presets = useMemo(() => {
    void customVersion;
    return resolveExecutionProfilesForNode(node.modId, enabledProfiles);
  }, [node.modId, enabledProfiles, customVersion]);

  const activePresetId = resolveDefaultProfileIdForNode(node, presets, allMods);
  const activePreset = presets.find((p) => p.id === activePresetId) ?? presets[0];
  const execParams =
    node.execution?.parameters && Object.keys(node.execution.parameters).length > 0
      ? node.execution.parameters
      : (activePreset?.parameters ?? {});
  const promptText = node.execution?.promptText ?? '';
  const isRunning = node.executionState === 'running';

  // 文本输入框随内容自适应高度：最小约 3 行 (68px)，最大 10 行 (232px)
  useEffect(() => {
    const el = textareaRef.current;
    if (!el || !node.nodeId) return;
    el.style.height = 'auto';
    const nextH = promptText.length === 0 ? 68 : Math.max(68, Math.min(232, el.scrollHeight));
    el.style.height = `${nextH}px`;
  }, [promptText, node.nodeId]);

  const inputLimits = useMemo(
    () => resolveExecutionInputLimits(node, enabledProfiles, allMods),
    [node, enabledProfiles, allMods],
  );

  // 按媒体类型分组收集上游连线与使用状态（生效 vs 超限/未使用）
  const { groupedInputs, activeEntries, totalConnected, hasOverflowOrUnused } = useMemo(() => {
    const nodeMap = new Map(allNodes.map((n) => [n.nodeId, n]));
    const usageMap = evaluateCanvasEdgeUsage(allNodes, edges, enabledProfiles, allMods);
    const byKind = new Map<AssetMediaKind, UpstreamEntry[]>();
    const activeList: UpstreamEntry[] = [];

    let total = 0;
    let overflowOrUnused = false;
    for (const edge of edges) {
      if (edge.targetNodeId !== node.nodeId) continue;
      const src = nodeMap.get(edge.sourceNodeId);
      if (!src) continue;
      const usage = usageMap.get(edge.edgeId) ?? {
        used: true,
        kind: 'text' as AssetMediaKind,
        indexInKind: 0,
      };
      if (!usage.used) overflowOrUnused = true;
      const entry: UpstreamEntry = { edge, node: src, usage };
      if (usage.used) activeList.push(entry);
      const list = byKind.get(usage.kind) ?? [];
      list.push(entry);
      byKind.set(usage.kind, list);
      total++;
    }

    const groups = KIND_ORDER.filter((k) => (byKind.get(k)?.length ?? 0) > 0).map((kind) => ({
      kind,
      label: KIND_LABEL[kind],
      limit: inputLimits[kind],
      items: byKind.get(kind) ?? [],
    }));
    if (total > 4) overflowOrUnused = true;

    return {
      groupedInputs: groups,
      activeEntries: activeList,
      totalConnected: total,
      hasOverflowOrUnused: overflowOrUnused,
    };
  }, [allNodes, edges, node.nodeId, enabledProfiles, allMods, inputLimits]);

  const filteredMentions = useMemo(() => {
    if (!mentionMatch) return [];
    const q = mentionMatch.query.trim().toLowerCase();
    if (!q) return activeEntries;
    return activeEntries.filter((item) => {
      const kindLabel = KIND_LABEL[item.usage.kind];
      return (
        item.node.title.toLowerCase().includes(q) ||
        kindLabel.includes(q) ||
        item.usage.kind.includes(q)
      );
    });
  }, [mentionMatch, activeEntries]);

  const mentionQuery = mentionMatch?.query ?? '';
  useEffect(() => {
    void mentionQuery;
    setMentionIndex(0);
  }, [mentionQuery]);

  const patchExecution = useCallback(
    (
      patch: Partial<NonNullable<CanvasNodeIR['execution']>>,
      extraNodePatch?: Partial<CanvasNodeIR>,
      recordUndo = false,
    ) => {
      updateNode(
        node.nodeId,
        {
          ...extraNodePatch,
          execution: {
            scriptKind: node.execution?.scriptKind ?? 'powerShell',
            scriptContent: node.execution?.scriptContent ?? '',
            scriptFilePath: node.execution?.scriptFilePath,
            modelPresetId: node.execution?.modelPresetId ?? activePresetId,
            configProfileName:
              node.execution?.configProfileName ?? activePreset?.name ?? '默认脚本配置',
            promptText: node.execution?.promptText ?? '',
            parameters: node.execution?.parameters ?? execParams,
            timeoutMs: node.execution?.timeoutMs ?? 30000,
            lastStdout: node.execution?.lastStdout ?? '',
            lastStderr: node.execution?.lastStderr ?? '',
            lastExitCode: node.execution?.lastExitCode ?? 0,
            ...patch,
          },
        },
        recordUndo,
      );
    },
    [updateNode, node, activePresetId, activePreset, execParams],
  );

  /** 在光标当前位置精确插入文本（并恢复光标到插入内容之后） */
  const insertSnippetAtCursor = useCallback(
    (rawSnippet: string, replaceRange?: { start: number; end: number }) => {
      const el = textareaRef.current;
      const start =
        replaceRange?.start ??
        (el && document.activeElement === el
          ? el.selectionStart
          : Math.min(cursorRef.current.start, promptText.length));
      const end =
        replaceRange?.end ??
        (el && document.activeElement === el
          ? el.selectionEnd
          : Math.min(cursorRef.current.end, promptText.length));

      const before = promptText.slice(0, start);
      const after = promptText.slice(end);
      const needsLeadingSpace = !replaceRange && before.length > 0 && !/[\s(（[【]$/.test(before);
      const inserted = `${needsLeadingSpace ? ' ' : ''}${rawSnippet} `;
      const nextText = `${before}${inserted}${after}`;
      const nextPos = before.length + inserted.length;

      cursorRef.current = { start: nextPos, end: nextPos };
      setMentionMatch(null);
      patchExecution({ promptText: nextText });

      requestAnimationFrame(() => {
        const target = textareaRef.current;
        if (!target) return;
        target.focus();
        target.setSelectionRange(nextPos, nextPos);
      });
    },
    [promptText, patchExecution],
  );

  const syncCursorAndMention = (value: string, selStart: number, selEnd: number) => {
    cursorRef.current = { start: selStart, end: selEnd };
    if (selStart !== selEnd) {
      setMentionMatch(null);
      return;
    }
    const prefix = value.slice(0, selStart);
    const m = MENTION_TRIGGER_RE.exec(prefix);
    if (m) {
      const query = m[1] ?? '';
      const atStart = selStart - query.length - 1;
      setMentionMatch({ start: atStart, end: selStart, query });
    } else {
      setMentionMatch(null);
    }
  };

  const handleSelectProfile = (preset: ExecutionModelPreset) => {
    const nextSlots = preset.defaultRefMediaCount
      ? buildFlexibleMediaSlots(preset.defaultRefMediaCount)
      : node.slots;
    const nextTimeout = computeRecommendedTimeoutMs(preset, node.execution?.timeoutMs ?? 30000);
    patchExecution(
      {
        modelPresetId: preset.id,
        configProfileName: preset.name,
        parameters: { ...preset.parameters },
        timeoutMs: nextTimeout,
      },
      { slots: nextSlots },
      true,
    );
    setProfileMenuOpen(false);
    pushToast(`已切换配置文件「${preset.name}」`, 'info');
  };

  const handleCloneAsConfigProfile = () => {
    const customName = `${node.title} · 配置 ${new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`;
    const id = `custom_${Date.now().toString(36)}`;
    saveCustomExecutionPreset(
      {
        id,
        modId: node.modId,
        name: customName,
        configFile: `configs/${id}.json`,
        category: 'custom',
        description: `复制自节点「${node.title}」的配置文件`,
        parameters: { ...execParams },
        options: activePreset?.options,
        parameterSchemas: activePreset?.parameterSchemas,
        inputLimits: activePreset?.inputLimits,
        timeoutMs: node.execution?.timeoutMs,
        defaultRefMediaCount: activePreset?.defaultRefMediaCount,
      },
      enabledProfiles,
    );
    setCustomVersion((v) => v + 1);
    patchExecution({ modelPresetId: id, configProfileName: customName });
    pushToast(`已复制为新配置文件「${customName}」`, 'success');
  };

  const paramSummary = useMemo(() => {
    const preferredKeys = [
      'enhanceMode',
      'model',
      'modelPth',
      'resolution',
      'aspectRatio',
      'duration',
      'mode',
      'dispatchMode',
    ];
    const formatVal = (k: string, raw: string) =>
      activePreset?.parameterSchemas?.[k]?.optionLabels?.[raw] ?? raw;
    const picked: string[] = [];
    for (const k of preferredKeys) {
      if (execParams[k]) picked.push(formatVal(k, String(execParams[k])));
      if (picked.length >= 2) break;
    }
    if (picked.length === 0) {
      const vals = Object.entries(execParams)
        .filter(([, v]) => String(v).trim().length > 0)
        .map(([k, v]) => formatVal(k, String(v)));
      return vals.length > 0 ? vals.slice(0, 2).join(' · ') : '参数配置';
    }
    return picked.join(' · ');
  }, [execParams, activePreset]);

  const isNotesOnlyTextarea = inputLimits.text === 0;

  return (
    <div
      onPointerDown={(e) => e.stopPropagation()}
      className="vd-updream-composer w-[640px] px-4 pt-3 pb-3 flex flex-col gap-2.5 text-ink-primary select-none relative"
    >
      {/* 顶部栏：按类型 | 分割的 1.5x (72x72px) 素材小窗 + 更多详情按钮 + 常驻按钮 */}
      <div className="flex items-start justify-between gap-2">
        <div
          onWheel={(e) => {
            if (e.currentTarget.scrollWidth > e.currentTarget.clientWidth) e.stopPropagation();
          }}
          className="flex items-center gap-2 overflow-x-auto py-0.5 min-w-0 flex-1"
        >
          {groupedInputs.length > 0 ? (
            groupedInputs.map((group, gIdx) => {
              const visibleItems = group.items.slice(0, 3);
              const hiddenCount = group.items.length - visibleItems.length;
              return (
                <Fragment key={group.kind}>
                  {gIdx > 0 && (
                    <span
                      aria-hidden="true"
                      className="w-px h-14 bg-line-strong/70 shrink-0 mx-0.5"
                    />
                  )}
                  <div className="flex items-center gap-1.5 shrink-0">
                    {visibleItems.map(({ edge, node: refNode, usage }) => {
                      const tailFile = refNode.tailAttachment?.fileRelativePath ?? '';
                      const filePath = refNode.filePath ?? '';
                      const isImg =
                        (refNode.primitiveKind === 'fileContainer' &&
                          refNode.fileSubKind === 'image') ||
                        IMAGE_EXT_RE.test(filePath) ||
                        IMAGE_EXT_RE.test(tailFile);
                      const isVid =
                        (refNode.primitiveKind === 'fileContainer' &&
                          refNode.fileSubKind === 'video') ||
                        VIDEO_EXT_RE.test(filePath) ||
                        VIDEO_EXT_RE.test(tailFile);
                      const mediaPath = filePath || tailFile;
                      const mediaUrl = mediaPath
                        ? resolveLocalAssetUrl(mediaPath, isImg ? 200 : undefined)
                        : '';

                      const thumbContent =
                        isImg && mediaUrl ? (
                          <img
                            src={mediaUrl}
                            alt={refNode.title}
                            decoding="async"
                            loading="lazy"
                            className="w-full h-full object-cover pointer-events-none"
                          />
                        ) : isVid && mediaUrl ? (
                          <UpstreamVideoThumb src={mediaUrl} />
                        ) : (
                          <div className="flex flex-col items-center justify-center px-1.5 text-[10.5px] text-ink-secondary">
                            {refNode.fileSubKind === 'audio' ? (
                              <Music className="w-4 h-4 mb-1" />
                            ) : refNode.primitiveKind === 'fileContainer' ? (
                              <ImageIcon className="w-4 h-4 mb-1" />
                            ) : (
                              <FileText className="w-4 h-4 mb-1" />
                            )}
                            <span className="truncate max-w-[60px]">{refNode.title}</span>
                          </div>
                        );

                      return (
                        <div
                          key={edge.edgeId}
                          title={
                            usage.used
                              ? `点击在光标处插入 @${refNode.title}`
                              : `${refNode.title}（${usage.reason ?? '未启用，不可 @ 引用'}）`
                          }
                          className={`group/tile relative w-[72px] h-[72px] rounded-xl overflow-hidden shrink-0 transition-colors ${
                            usage.used
                              ? 'border border-line-strong bg-surface-elevated hover:border-ink-primary'
                              : 'border border-dashed border-amber-600/70 bg-surface-elevated/60 opacity-65'
                          }`}
                        >
                          {usage.used ? (
                            <button
                              type="button"
                              onMouseDown={(e) => e.preventDefault()}
                              onClick={() => insertSnippetAtCursor(`@${refNode.title}`)}
                              className="w-full h-full flex items-center justify-center cursor-pointer"
                            >
                              {thumbContent}
                            </button>
                          ) : (
                            <div className="w-full h-full flex items-center justify-center cursor-not-allowed">
                              {thumbContent}
                            </div>
                          )}

                          {/* 右上角便捷删除素材按钮 (断开连线) */}
                          <button
                            type="button"
                            title="移除此素材连线"
                            onClick={(e) => {
                              e.stopPropagation();
                              removeEdge(edge.edgeId);
                            }}
                            className="absolute top-1 right-1 z-10 w-5 h-5 rounded-full bg-black/75 hover:bg-rose-600 text-white flex items-center justify-center opacity-85 group-hover/tile:opacity-100 transition-colors"
                          >
                            <X className="w-3 h-3" />
                          </button>

                          {/* 左上角高对比度类型微标 / 未用标记 */}
                          <span
                            className={`absolute top-1 left-1 px-1 rounded text-[9px] leading-[15px] font-mono font-semibold ${
                              usage.used ? 'bg-black/75 text-white' : 'bg-amber-700 text-white'
                            }`}
                          >
                            {usage.used ? group.label : '未用'}
                          </span>
                        </div>
                      );
                    })}

                    {hiddenCount > 0 && (
                      <button
                        type="button"
                        onClick={() => setDetailPopoverOpen((v) => !v)}
                        className="w-10 h-[72px] rounded-xl border border-dashed border-line-strong hover:border-brand bg-surface-elevated/60 text-[11px] font-mono text-ink-secondary hover:text-brand flex flex-col items-center justify-center shrink-0"
                        title="查看该类型全部素材详情"
                      >
                        <span>+{hiddenCount}</span>
                        <span className="text-[9px]">{group.label}</span>
                      </button>
                    )}
                  </div>
                </Fragment>
              );
            })
          ) : (
            <div className="h-12 px-3.5 rounded-xl border border-dashed border-line-strong text-[11.5px] text-ink-muted flex items-center gap-1.5">
              <Plus className="w-3.5 h-3.5" />
              <span>
                可自由连入任意图片 / 视频 / 音频 / 文本节点（超限或未使用将自动显示点虚线）
              </span>
            </div>
          )}
        </div>

        {/* 右上工具区：详情按钮 + 常驻按钮 */}
        <div className="flex items-center gap-1 shrink-0 pt-0.5 relative">
          {(hasOverflowOrUnused || totalConnected > 0) && (
            <button
              type="button"
              title="查看全部输入素材与上限详情"
              onClick={() => {
                setDetailPopoverOpen((v) => !v);
                setProfileMenuOpen(false);
                setParamPopoverOpen(false);
              }}
              className={`h-7 px-2 rounded-lg border text-[11px] inline-flex items-center gap-1 transition-colors ${
                detailPopoverOpen
                  ? 'border-brand bg-brand/15 text-brand font-semibold'
                  : 'border-line-subtle bg-surface-elevated/70 text-ink-secondary hover:text-ink-primary'
              }`}
            >
              <ListFilter className="w-3 h-3" />
              <span>详情 ({totalConnected})</span>
            </button>
          )}

          <button
            type="button"
            title={pinned ? '取消常驻（切换回选中时弹出）' : '常驻此执行窗口'}
            onClick={onTogglePin}
            className={`h-7 px-2 rounded-lg border text-[11px] inline-flex items-center gap-1 transition-colors ${
              pinned
                ? 'border-brand bg-brand text-white font-semibold'
                : 'border-line-subtle bg-surface-elevated/70 text-ink-secondary hover:text-ink-primary'
            }`}
          >
            {pinned ? <PinOff className="w-3 h-3" /> : <Pin className="w-3 h-3" />}
            <span>{pinned ? '已常驻' : '常驻'}</span>
          </button>

          {/* 输入素材与限额详情弹窗 */}
          {detailPopoverOpen && (
            <div
              onWheel={(e) => e.stopPropagation()}
              className="vd-glass-strong absolute right-0 top-9 z-[520] w-80 max-h-80 overflow-y-auto rounded-xl p-3 space-y-2.5 shadow-2xl"
            >
              <div className="flex items-center justify-between border-b border-line-subtle pb-1.5">
                <span className="text-xs font-semibold text-ink-primary">
                  输入素材与限额详情 ({totalConnected})
                </span>
                <button
                  type="button"
                  onClick={() => setDetailPopoverOpen(false)}
                  className="p-0.5 text-ink-muted hover:text-ink-primary"
                >
                  <X className="w-3.5 h-3.5" />
                </button>
              </div>
              {groupedInputs.length === 0 ? (
                <div className="text-[11px] text-ink-muted py-2 text-center">暂未连入素材</div>
              ) : (
                groupedInputs.map((g) => (
                  <div key={g.kind} className="space-y-1">
                    <div className="flex items-center justify-between text-[10.5px] font-semibold text-ink-secondary">
                      <span>
                        {g.label}类输入 ({g.items.length}
                        {g.limit !== undefined ? ` / 上限 ${g.limit}` : ' / 不限'})
                      </span>
                      {g.limit === 0 && (
                        <span className="px-1.5 py-0.2 rounded bg-amber-700 text-white text-[9.5px] font-semibold">
                          当前配置不使用
                        </span>
                      )}
                    </div>
                    <div className="space-y-1">
                      {g.items.map(({ edge, node: refNode, usage }) => (
                        <div
                          key={edge.edgeId}
                          className={`flex items-center justify-between gap-2 rounded-lg px-2 py-1 text-[11px] border ${
                            usage.used
                              ? 'border-line-subtle bg-surface-elevated text-ink-primary'
                              : 'border-dashed border-amber-600/60 bg-surface-elevated/60 text-ink-secondary'
                          }`}
                        >
                          <div className="min-w-0 flex-1">
                            <div className="flex items-center gap-1.5">
                              <span className="truncate font-medium text-ink-primary">
                                {refNode.title}
                              </span>
                              {!usage.used && (
                                <span className="px-1 rounded bg-amber-700 text-white text-[9px] font-semibold shrink-0">
                                  未用
                                </span>
                              )}
                            </div>
                            {!usage.used && usage.reason && (
                              <div className="text-[10px] text-ink-muted truncate">
                                {usage.reason}
                              </div>
                            )}
                          </div>
                          <button
                            type="button"
                            title="移除连线"
                            onClick={() => removeEdge(edge.edgeId)}
                            className="p-1 rounded hover:bg-rose-600/20 text-ink-muted hover:text-rose-500 shrink-0"
                          >
                            <X className="w-3 h-3" />
                          </button>
                        </div>
                      ))}
                    </div>
                  </div>
                ))
              )}
            </div>
          )}
        </div>
      </div>

      {/* 最大可自动延展至 10 行的指令/提示词（或纯笔记）变长输入区 + @ 实时素材匹配浮窗 */}
      <div className="relative space-y-1">
        {isNotesOnlyTextarea && (
          <div className="inline-flex items-center gap-1.5 px-2 py-0.5 rounded-md bg-surface-elevated border border-line-subtle text-[10.5px] text-ink-secondary">
            <span>当前配置无需文本参数，此文本框仅作为节点笔记使用（不影响执行）</span>
          </div>
        )}
        {mentionMatch && activeEntries.length > 0 && (
          <div
            onWheel={(e) => e.stopPropagation()}
            className="vd-glass-strong absolute left-0 bottom-full mb-1.5 z-[530] w-72 max-h-56 overflow-y-auto rounded-xl p-1.5 shadow-2xl space-y-0.5"
          >
            <div className="px-2 py-1 text-[10px] font-semibold text-ink-muted flex items-center justify-between">
              <span>匹配已启用上游素材</span>
              <span className="font-mono">↑↓ Enter</span>
            </div>
            {filteredMentions.length === 0 ? (
              <div className="px-2 py-2 text-[11px] text-ink-muted text-center">
                无匹配素材「@{mentionMatch.query}」
              </div>
            ) : (
              filteredMentions.map((item, idx) => {
                const selected = idx === mentionIndex;
                return (
                  <button
                    key={item.edge.edgeId}
                    type="button"
                    onMouseDown={(e) => e.preventDefault()}
                    onMouseEnter={() => setMentionIndex(idx)}
                    onClick={() =>
                      insertSnippetAtCursor(`@${item.node.title}`, {
                        start: mentionMatch.start,
                        end: mentionMatch.end,
                      })
                    }
                    className={`w-full flex items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-left text-xs transition-colors ${
                      selected
                        ? 'bg-brand text-white font-semibold'
                        : 'hover:bg-surface-elevated text-ink-primary'
                    }`}
                  >
                    <span className="truncate">@{item.node.title}</span>
                    <span
                      className={`px-1.5 py-0.2 rounded text-[9.5px] font-mono shrink-0 ${
                        selected
                          ? 'bg-white/20 text-white'
                          : 'bg-surface-elevated border border-line-subtle text-ink-secondary'
                      }`}
                    >
                      {KIND_LABEL[item.usage.kind]}
                    </span>
                  </button>
                );
              })
            )}
          </div>
        )}

        <textarea
          ref={textareaRef}
          value={promptText}
          rows={3}
          onWheel={(e) => {
            if (e.currentTarget.scrollHeight > e.currentTarget.clientHeight) {
              e.stopPropagation();
            }
          }}
          onSelect={(e) =>
            syncCursorAndMention(
              e.currentTarget.value,
              e.currentTarget.selectionStart,
              e.currentTarget.selectionEnd,
            )
          }
          onClick={(e) =>
            syncCursorAndMention(
              e.currentTarget.value,
              e.currentTarget.selectionStart,
              e.currentTarget.selectionEnd,
            )
          }
          onKeyUp={(e) =>
            syncCursorAndMention(
              e.currentTarget.value,
              e.currentTarget.selectionStart,
              e.currentTarget.selectionEnd,
            )
          }
          onKeyDown={(e) => {
            if (mentionMatch && filteredMentions.length > 0) {
              if (e.key === 'ArrowDown') {
                e.preventDefault();
                setMentionIndex((i) => (i + 1) % filteredMentions.length);
                return;
              }
              if (e.key === 'ArrowUp') {
                e.preventDefault();
                setMentionIndex((i) => (i - 1 + filteredMentions.length) % filteredMentions.length);
                return;
              }
              if (e.key === 'Enter' || e.key === 'Tab') {
                e.preventDefault();
                const picked = filteredMentions[mentionIndex] ?? filteredMentions[0];
                if (picked) {
                  insertSnippetAtCursor(`@${picked.node.title}`, {
                    start: mentionMatch.start,
                    end: mentionMatch.end,
                  });
                }
                return;
              }
              if (e.key === 'Escape') {
                e.preventDefault();
                setMentionMatch(null);
              }
            }
          }}
          onChange={(e) => {
            const val = e.target.value;
            patchExecution({ promptText: val });
            syncCursorAndMention(val, e.target.selectionStart, e.target.selectionEnd);
          }}
          placeholder={
            isNotesOnlyTextarea
              ? '当前配置不消费文本提示词，可在此记录节点笔记、参数备忘...'
              : '输入执行指令、提示词，键入 @ 匹配已启用素材（最多 10 行）...'
          }
          className="w-full min-h-[68px] max-h-[232px] overflow-y-auto resize-none bg-transparent border-0 outline-none text-[13.5px] leading-[1.65] text-ink-primary placeholder:text-ink-muted select-text"
        />
      </div>

      {/* 底部无边框透明控制条（模组声明式配置文件下拉 + 控件化预设参数弹窗 + 详细参数配置圆角按钮 + 运行/停止按钮） */}
      <div className="flex items-center justify-between gap-2 pt-1.5 border-t border-line-subtle">
        <div className="flex items-center gap-1 flex-nowrap min-w-0 flex-1 relative">
          <div className="relative min-w-0">
            <button
              type="button"
              title={activePreset?.description || activePreset?.name || '切换执行配置文件预设'}
              onClick={() => {
                setProfileMenuOpen((v) => !v);
                setParamPopoverOpen(false);
                setDetailPopoverOpen(false);
              }}
              className="h-8 px-2 rounded-lg hover:bg-surface-elevated text-[12.5px] font-medium text-ink-primary inline-flex items-center gap-1 transition-colors max-w-[185px]"
            >
              <FileCode2 className="w-3.5 h-3.5 text-ink-secondary shrink-0" />
              <span className="truncate">
                {activePreset?.name || node.execution?.configProfileName || '默认脚本配置'}
              </span>
              <ChevronDown className="w-3.5 h-3.5 text-ink-muted shrink-0" />
            </button>

            {profileMenuOpen && (
              <div
                onWheel={(e) => e.stopPropagation()}
                className="vd-glass-strong absolute left-0 bottom-10 z-[500] w-96 max-h-80 overflow-y-auto rounded-xl p-1.5 space-y-1 shadow-2xl"
              >
                <div className="px-2.5 py-1 text-[10.5px] font-semibold text-ink-muted flex items-center justify-between">
                  <span>选择执行配置文件预设</span>
                  <span className="font-mono text-[10px]">{presets.length} 个预设</span>
                </div>
                {presets.map((preset) => {
                  const active = preset.id === activePresetId;
                  return (
                    <button
                      key={preset.id}
                      type="button"
                      onClick={() => handleSelectProfile(preset)}
                      className={`w-full text-left rounded-lg px-2.5 py-2 transition-colors space-y-0.5 ${
                        active
                          ? 'bg-brand/15 text-brand font-semibold'
                          : 'hover:bg-surface-elevated text-ink-primary'
                      }`}
                    >
                      <div className="flex items-center justify-between gap-1.5 text-xs">
                        <span className="truncate">{preset.name}</span>
                        <div className="flex items-center gap-1 shrink-0">
                          {preset.estimatedRuntimeSec && preset.estimatedRuntimeSec >= 60 ? (
                            <span className="text-[9.5px] px-1.5 py-0.5 rounded bg-surface-elevated text-ink-secondary font-normal">
                              约 {Math.round(preset.estimatedRuntimeSec / 60)} 分钟
                            </span>
                          ) : null}
                          {preset.status === 'requires_env' && (
                            <span className="text-[9.5px] px-1.5 py-0.5 rounded bg-amber-700 text-white font-semibold">
                              需配环境
                            </span>
                          )}
                        </div>
                      </div>
                      {preset.description && (
                        <div className="text-[10.5px] font-normal text-ink-secondary leading-snug line-clamp-2">
                          {preset.description}
                        </div>
                      )}
                    </button>
                  );
                })}
              </div>
            )}
          </div>

          <div className="relative min-w-0">
            <button
              type="button"
              title="配置文件预设参数"
              onClick={() => {
                setParamPopoverOpen((v) => !v);
                setProfileMenuOpen(false);
                setDetailPopoverOpen(false);
              }}
              className="h-8 px-2 rounded-lg hover:bg-surface-elevated text-[12.5px] text-ink-primary inline-flex items-center gap-1 transition-colors max-w-[140px]"
            >
              <SlidersHorizontal className="w-3.5 h-3.5 text-ink-secondary shrink-0" />
              <span className="truncate text-[11.5px]">{paramSummary}</span>
              <ChevronDown className="w-3.5 h-3.5 text-ink-muted shrink-0" />
            </button>

            {paramPopoverOpen && (
              <div
                onWheel={(e) => e.stopPropagation()}
                className="vd-glass-strong absolute left-0 bottom-10 z-[500] w-[420px] rounded-xl p-3 space-y-2.5 shadow-2xl"
              >
                <div className="space-y-1.5 border-b border-line-subtle pb-2">
                  <div className="flex items-center justify-between gap-2 text-[11px] font-semibold text-ink-secondary">
                    <span>配置文件预设参数</span>
                    <span className="font-mono text-[10px] text-ink-muted">
                      {Object.keys(execParams).length} 项
                    </span>
                  </div>
                  {presets.length > 1 && (
                    <select
                      value={activePresetId}
                      onChange={(e) => {
                        const found = presets.find((p) => p.id === e.target.value);
                        if (found) handleSelectProfile(found);
                      }}
                      className="w-full rounded-md bg-surface-elevated border border-line-subtle px-2 py-1 text-[11.5px] text-ink-primary outline-none focus:border-brand"
                    >
                      {presets.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name}
                        </option>
                      ))}
                    </select>
                  )}
                  {activePreset?.description && (
                    <p className="text-[10.5px] text-ink-muted leading-snug">
                      {activePreset.description}
                    </p>
                  )}
                </div>

                <div className="space-y-2.5 max-h-72 overflow-y-auto pr-1">
                  {Object.entries(execParams).map(([k, v]) => {
                    const ctrl = resolveParamControl(k, v, activePreset);
                    const updateVal = (nextVal: string) =>
                      patchExecution({ parameters: { ...execParams, [k]: nextVal } });

                    if (ctrl.controlType === 'boolean') {
                      const checked = v.toLowerCase() === 'true';
                      return (
                        <div
                          key={k}
                          className="flex items-center justify-between gap-2 text-[11.5px]"
                          title={ctrl.description || ctrl.label}
                        >
                          <div className="min-w-0">
                            <div className="font-medium text-ink-primary truncate">
                              {ctrl.label}
                            </div>
                            {ctrl.description && (
                              <div className="text-[10px] text-ink-muted truncate">
                                {ctrl.description}
                              </div>
                            )}
                          </div>
                          <button
                            type="button"
                            role="switch"
                            aria-checked={checked}
                            onClick={() => updateVal(checked ? 'false' : 'true')}
                            className={`h-6 px-2.5 rounded-full text-[11px] font-semibold border transition-colors shrink-0 ${
                              checked
                                ? 'border-brand bg-brand text-white'
                                : 'border-line-strong bg-surface-elevated text-ink-secondary'
                            }`}
                          >
                            {checked ? '已开启' : '已关闭'}
                          </button>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'chips' && ctrl.options && ctrl.options.length > 0) {
                      return (
                        <div key={k} className="space-y-1" title={ctrl.description || ctrl.label}>
                          <div className="flex items-center justify-between text-[11px]">
                            <span className="font-medium text-ink-primary">{ctrl.label}</span>
                            {ctrl.description && (
                              <span className="text-[10px] text-ink-muted truncate max-w-[200px]">
                                {ctrl.description}
                              </span>
                            )}
                          </div>
                          <div className="flex gap-1 flex-wrap">
                            {ctrl.options.map((opt) => (
                              <button
                                key={opt}
                                type="button"
                                onClick={() => updateVal(opt)}
                                className={`px-2.5 py-1 rounded-md text-[11px] border transition-colors ${
                                  v === opt
                                    ? 'border-brand bg-brand text-white font-semibold'
                                    : 'border-line-subtle bg-surface-elevated text-ink-secondary hover:text-ink-primary'
                                }`}
                              >
                                {ctrl.optionLabels?.[opt] ?? opt}
                              </button>
                            ))}
                          </div>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'select' && ctrl.options && ctrl.options.length > 0) {
                      return (
                        <div
                          key={k}
                          className="flex items-center justify-between gap-2 text-[11.5px]"
                          title={ctrl.description || ctrl.label}
                        >
                          <span className="w-28 shrink-0 font-medium text-ink-primary truncate">
                            {ctrl.label}
                          </span>
                          <select
                            value={ctrl.options.includes(v) ? v : ctrl.options[0]}
                            onChange={(e) => updateVal(e.target.value)}
                            className="flex-1 min-w-0 rounded-md bg-surface-elevated border border-line-subtle px-2 py-1 text-[11.5px] text-ink-primary outline-none focus:border-brand"
                          >
                            {ctrl.options.map((opt) => (
                              <option key={opt} value={opt}>
                                {ctrl.optionLabels?.[opt] ?? opt}
                              </option>
                            ))}
                          </select>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'range') {
                      const min = ctrl.min ?? 0;
                      const max = ctrl.max ?? 100;
                      const step = ctrl.step ?? 1;
                      const numeric = Number.isFinite(Number(v)) ? Number(v) : min;
                      const clamped = clampNumber(numeric, min, max);
                      return (
                        <div key={k} className="space-y-1" title={ctrl.description || ctrl.label}>
                          <div className="flex items-center justify-between text-[11px]">
                            <span className="font-medium text-ink-primary">
                              {ctrl.label}
                              {ctrl.unit ? ` (${ctrl.unit})` : ''}
                            </span>
                            <span className="text-[9.5px] font-mono text-ink-muted">
                              {min} ~ {max}
                            </span>
                          </div>
                          <div className="flex items-center gap-2">
                            <input
                              type="range"
                              min={min}
                              max={max}
                              step={step}
                              value={clamped}
                              onChange={(e) => updateVal(e.target.value)}
                              className="flex-1 accent-brand cursor-pointer"
                            />
                            <input
                              type="number"
                              min={min}
                              max={max}
                              step={step}
                              value={v}
                              onChange={(e) => {
                                const raw = e.target.value;
                                if (raw === '' || raw === '-') {
                                  updateVal(raw);
                                  return;
                                }
                                const parsed = Number(raw);
                                if (Number.isFinite(parsed)) {
                                  updateVal(String(clampNumber(parsed, min, max)));
                                }
                              }}
                              onBlur={() => {
                                const parsed = Number(v);
                                const safe = Number.isFinite(parsed)
                                  ? clampNumber(parsed, min, max)
                                  : min;
                                updateVal(String(safe));
                              }}
                              className="w-20 shrink-0 rounded-md bg-surface-elevated border border-line-subtle px-2 py-0.5 font-mono text-[11px] text-ink-primary text-right outline-none focus:border-brand"
                            />
                          </div>
                        </div>
                      );
                    }

                    if (ctrl.controlType === 'number') {
                      return (
                        <div
                          key={k}
                          className="flex items-center justify-between gap-2 text-[11.5px]"
                          title={ctrl.description || ctrl.label}
                        >
                          <span className="w-28 shrink-0 font-medium text-ink-primary truncate">
                            {ctrl.label}
                          </span>
                          <input
                            type="number"
                            value={v}
                            onChange={(e) => updateVal(e.target.value)}
                            className="flex-1 min-w-0 rounded-md bg-surface-elevated border border-line-subtle px-2 py-1 font-mono text-[11.5px] text-ink-primary outline-none focus:border-brand"
                          />
                        </div>
                      );
                    }

                    return (
                      <div
                        key={k}
                        className="flex items-center justify-between gap-2 text-[11.5px]"
                        title={`${ctrl.description || ctrl.label}（预设只读参数，请通过上方预设切换）`}
                      >
                        <span className="w-28 shrink-0 font-medium text-ink-primary truncate">
                          {ctrl.label}
                        </span>
                        <div className="flex-1 min-w-0 flex items-center gap-1.5 rounded-md bg-surface-panel/70 border border-line-subtle px-2 py-1 text-[11px] text-ink-secondary">
                          <span className="truncate flex-1 font-mono">
                            {ctrl.optionLabels?.[v] ?? v}
                          </span>
                          <span className="text-[9.5px] px-1 rounded bg-surface-elevated text-ink-muted shrink-0">
                            只读
                          </span>
                        </div>
                      </div>
                    );
                  })}
                </div>
              </div>
            )}
          </div>
          {/* 详细参数配置圆角按钮（紧凑单行放在「配置文件预设参数」右侧） */}
          <button
            type="button"
            title="打开完整脚本、超时上限与输入槽位详细配置"
            onClick={() => setExecConfigNodeId(node.nodeId)}
            className="h-7 px-2.5 rounded-lg bg-surface-elevated/90 hover:bg-brand/15 border border-line-strong/80 hover:border-brand/60 text-[11.5px] font-medium text-ink-primary inline-flex items-center gap-1 transition-colors shrink-0 whitespace-nowrap"
          >
            <Settings2 className="w-3.5 h-3.5 text-brand shrink-0" />
            <span>详细参数配置</span>
          </button>
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          <button
            type="button"
            title="打开运行日志、显存占用与耗时预测中窗口"
            onClick={() => setExecLogNodeId(node.nodeId)}
            className="w-7 h-7 rounded-lg hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary flex items-center justify-center transition-colors"
          >
            <Terminal className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            title="从最新模组清单同步此节点的执行脚本与配置文件"
            onClick={async () => {
              try {
                const updated = await invokeHost<CanvasNodeIR>('node.syncPrototype', {
                  nodeId: node.nodeId,
                });
                if (updated?.nodeId) {
                  upsertNode(updated);
                  pushToast(`已同步最新模组脚本「${updated.title}」`, 'success');
                }
              } catch (err) {
                pushToast(err instanceof Error ? err.message : '同步模组脚本失败', 'error');
              }
            }}
            className="w-7 h-7 rounded-lg hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary flex items-center justify-center transition-colors"
          >
            <RefreshCw className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            title="复制当前参数为新配置文件"
            onClick={handleCloneAsConfigProfile}
            className="w-7 h-7 rounded-lg hover:bg-surface-elevated text-ink-secondary hover:text-ink-primary flex items-center justify-center transition-colors"
          >
            <CopyPlus className="w-3.5 h-3.5" />
          </button>
          {isRunning ? (
            <button
              type="button"
              title="停止当前执行"
              onClick={() => {
                void cancelSingleNode(node.nodeId);
                pushToast('已发送停止执行信号', 'info');
              }}
              className="w-8 h-8 rounded-full bg-rose-600 hover:bg-rose-500 text-white flex items-center justify-center active:scale-95 transition-all shadow"
            >
              <Square className="w-3.5 h-3.5 fill-current" />
            </button>
          ) : (
            <button
              type="button"
              title="执行此节点"
              onClick={() => onRunExecution(node.nodeId)}
              style={{ backgroundColor: 'var(--vd-cta-bg)', color: 'var(--vd-cta-fg)' }}
              className="w-8 h-8 rounded-full flex items-center justify-center hover:opacity-90 active:scale-95 transition-all shadow"
            >
              <ArrowUp className="w-4 h-4 stroke-[2.2]" />
            </button>
          )}
        </div>
      </div>
    </div>
  );
}
