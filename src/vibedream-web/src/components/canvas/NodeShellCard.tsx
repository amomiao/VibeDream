import type { CanvasNodeIR, EdgeSemanticKind, NodeSlotIR } from '@/bridge/contractTypes';
import { invokeHost, resolveLocalAssetUrl } from '@/bridge/ipcBridge';
import { TailAttachmentCard } from '@/components/canvas/TailAttachmentCard';
import { BehaviorNodeBody } from '@/components/canvas/bodies/BehaviorNodeBody';
import {
  CanvasPortalNodeBody,
  ChecklistNodeBody,
  FolderNodeBody,
  HumanGateNodeBody,
} from '@/components/canvas/bodies/CoreUtilityNodeBodies';
import { MediaFileNodeBody } from '@/components/canvas/bodies/MediaFileNodeBody';
import { ModuleNodeBody } from '@/components/canvas/bodies/ModuleNodeBody';
import { MarkdownRenderer } from '@/components/common/MarkdownRenderer';
import {
  resolveDefaultProfileIdForNode,
  resolveExecutionProfilesForNode,
} from '@/lib/executionPresets';
import { HighlightText } from '@/lib/textHighlight';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Blocks,
  Bot,
  ExternalLink,
  Eye,
  FileCode2,
  FileText,
  FolderOpen,
  Frame,
  Image as ImageIcon,
  ListChecks,
  Music,
  Pencil,
  Plus,
  RefreshCw,
  ShieldCheck,
  Square,
  Terminal,
  Type,
  Video,
} from 'lucide-react';
import type React from 'react';
import { useState } from 'react';

interface NodeShellCardProps {
  node: CanvasNodeIR;
  selected: boolean;
  hovered: boolean;
  pulsing: boolean;
  findQuery?: string;
  findMatchState?: 'none' | 'match' | 'active';
  zoom: number;
  onStartDrag: (e: React.PointerEvent, node: CanvasNodeIR) => void;
  onStartConnect: (
    e: React.PointerEvent,
    node: CanvasNodeIR,
    opts?: {
      sourceSlotId?: string;
      branch?: 'default' | 'trueBranch' | 'falseBranch';
      semantic?: EdgeSemanticKind;
    },
  ) => void;
  onCompleteConnect: (targetNodeId: string, targetSlotId?: string) => void;
  onRequestBindFile: (nodeId: string) => void;
  onContextMenu: (e: React.MouseEvent, node: CanvasNodeIR) => void;
}

const EXEC_STATUS_MAP: Record<string, { label: string; dot: string }> = {
  inactive: { label: '待执行', dot: '#a3a3a3' },
  running: { label: '运行中', dot: '#fbbf24' },
  success: { label: '已执行', dot: '#34d399' },
  failure: { label: '失败', dot: '#f87171' },
  aborted: { label: '已中止', dot: '#737373' },
};

export function NodeShellCard({
  node,
  selected,
  hovered,
  pulsing,
  findQuery = '',
  findMatchState = 'none',
  zoom,
  onStartDrag,
  onStartConnect,
  onCompleteConnect,
  onRequestBindFile,
  onContextMenu,
}: NodeShellCardProps) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const upsertNode = useGraphCanvasStore((s) => s.upsertNode);
  const resizeNode = useGraphCanvasStore((s) => s.resizeNode);
  const commitUndoPoint = useGraphCanvasStore((s) => s.commitUndoPoint);
  const setHoveredNode = useGraphCanvasStore((s) => s.setHoveredNode);
  const enabledProfiles = useGraphCanvasStore((s) => s.enabledProfiles);
  const allMods = useGraphCanvasStore((s) => s.allMods);
  const cancelSingleNode = useGraphCanvasStore((s) => s.cancelSingleNode);
  const liveProgress = useGraphCanvasStore((s) => s.execProgressMap[node.nodeId]);

  const setExecConfigNodeId = useWorkspaceUiStore((s) => s.setExecConfigNodeId);
  const setExecLogNodeId = useWorkspaceUiStore((s) => s.setExecLogNodeId);
  const setModuleIrNodeId = useWorkspaceUiStore((s) => s.setModuleIrNodeId);
  const readOnlyMode = useWorkspaceUiStore((s) => s.readOnlyMode);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);
  const allGraphNodes = useGraphCanvasStore((s) => s.graph?.nodes ?? []);

  const [renaming, setRenaming] = useState(false);
  const [titleDraft, setTitleDraft] = useState(node.title);
  // 文字节点交互：单击任意位置即可自由拖拽，双击才进入画布内联编辑
  const [editingText, setEditingText] = useState(false);
  const [showRawText, setShowRawText] = useState(false);

  const showStateB = !readOnlyMode && (hovered || selected);
  const isConditionBranchBehavior =
    node.primitiveKind === 'behaviorContainer' &&
    (node.behavior?.controlKind ?? 'condition') === 'condition';

  const allowLeftInput =
    node.primitiveKind !== 'fileContainer' &&
    (node.portDirection === 'inputOnly' || node.portDirection === 'inputOutput');
  const allowRightOutput =
    !isConditionBranchBehavior &&
    node.primitiveKind !== 'moduleContainer' &&
    (node.portDirection === 'outputOnly' || node.portDirection === 'inputOutput');

  const commitRename = () => {
    setRenaming(false);
    const trimmed = titleDraft.trim();
    if (trimmed && trimmed !== node.title) {
      updateNode(node.nodeId, { title: trimmed }, true);
    } else {
      setTitleDraft(node.title);
    }
  };

  const handleResizeDown = (e: React.PointerEvent) => {
    e.stopPropagation();
    e.preventDefault();
    const target = e.currentTarget as HTMLElement;
    target.setPointerCapture(e.pointerId);
    commitUndoPoint();
    const sx = e.clientX;
    const sy = e.clientY;
    const sw = node.width;
    const sh = node.height;
    const lockAspect =
      node.primitiveKind === 'fileContainer' &&
      (node.fileSubKind === 'image' || node.fileSubKind === 'video');
    const ratio = sw / Math.max(1, sh);
    const onMove = (ev: PointerEvent) => {
      const dw = (ev.clientX - sx) / zoom;
      const dh = (ev.clientY - sy) / zoom;
      if (lockAspect) {
        const nextW = Math.max(
          120,
          Math.abs(dw) >= Math.abs(dh * ratio) ? sw + dw : (sh + dh) * ratio,
        );
        const nextH = Math.max(110, nextW / ratio);
        resizeNode(node.nodeId, nextW, nextH);
      } else {
        resizeNode(node.nodeId, sw + dw, sh + dh);
      }
    };
    const cleanup = () => {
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

  const LogoIcon = (() => {
    if (node.primitiveKind === 'fileContainer') {
      if (node.fileSubKind === 'image') return ImageIcon;
      if (node.fileSubKind === 'video') return Video;
      if (node.fileSubKind === 'audio') return Music;
      if (node.fileSubKind === 'folder') return FolderOpen;
      return FileText;
    }
    if (node.primitiveKind === 'executionContainer') return Terminal;
    if (node.primitiveKind === 'moduleContainer') return Blocks;
    if (node.primitiveKind === 'behaviorContainer') return Bot;
    if (node.primitiveKind === 'humanGateContainer') return ShieldCheck;
    if (node.primitiveKind === 'groupContainer') return Frame;
    if (node.primitiveKind === 'checklistContainer') return ListChecks;
    if (node.primitiveKind === 'canvasPortalContainer') return ExternalLink;
    return Type;
  })();

  const isFileTextNode =
    node.primitiveKind === 'fileContainer' &&
    (node.fileSubKind === 'text' || node.fileSubKind === 'code');
  const isPureTextNode = node.primitiveKind === 'textContainer';
  const isTextLike = isPureTextNode || isFileTextNode;
  const isModule = node.primitiveKind === 'moduleContainer';
  const isGroup = node.primitiveKind === 'groupContainer';

  const handleRefreshFileContent = async () => {
    try {
      const updated = await invokeHost<CanvasNodeIR>('file.refreshNode', { nodeId: node.nodeId });
      if (updated?.nodeId) {
        upsertNode(updated);
        pushToast(`已从磁盘刷新「${updated.title}」内容`, 'success');
      }
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '刷新文件内容失败', 'error');
    }
  };

  const handleOpenExternal = async () => {
    try {
      await invokeHost('file.openExternal', { nodeId: node.nodeId });
    } catch (err) {
      pushToast(err instanceof Error ? err.message : '外部程序打开失败', 'error');
    }
  };

  const execStatus = EXEC_STATUS_MAP[node.executionState] ?? EXEC_STATUS_MAP.inactive;
  const presets =
    node.primitiveKind === 'executionContainer'
      ? resolveExecutionProfilesForNode(node.modId, enabledProfiles)
      : [];
  const activePresetId =
    node.primitiveKind === 'executionContainer'
      ? resolveDefaultProfileIdForNode(node, presets, allMods)
      : 'default';
  const activePreset = presets.find((p) => p.id === activePresetId);
  const execParams =
    node.execution?.parameters && Object.keys(node.execution.parameters).length > 0
      ? node.execution.parameters
      : (activePreset?.parameters ?? {});
  const tailFilePath = node.tailAttachment?.fileRelativePath ?? '';
  const execTailImage =
    tailFilePath &&
    (node.tailAttachment?.outputKind === 'image' ||
      /\.(png|jpg|jpeg|webp|gif|bmp)$/i.test(tailFilePath))
      ? resolveLocalAssetUrl(tailFilePath, 640)
      : '';
  const execTailVideo =
    tailFilePath &&
    (node.tailAttachment?.outputKind === 'video' || /\.(mp4|webm|mov|mkv)$/i.test(tailFilePath))
      ? resolveLocalAssetUrl(tailFilePath, 640)
      : '';

  const findRingClass =
    findMatchState === 'active'
      ? 'vd-node-find-active'
      : findMatchState === 'match'
        ? 'vd-node-find-match'
        : '';

  const zClass = isGroup
    ? selected
      ? 'z-[6]'
      : 'z-[4]'
    : hovered
      ? 'z-[40]'
      : selected
        ? 'z-[30]'
        : 'z-[10]';

  if (isGroup) {
    const collapsed = Boolean(node.group?.collapsed);
    const fillColor = node.group?.fillColor || 'rgba(56, 189, 248, 0.08)';
    const groupMembers = allGraphNodes.filter((other) => {
      if (other.nodeId === node.nodeId || other.primitiveKind === 'groupContainer') return false;
      const cx = other.x + other.width / 2;
      const cy = other.y + other.height / 2;
      return (
        cx >= node.x && cx <= node.x + node.width && cy >= node.y && cy <= node.y + node.height
      );
    });
    return (
      <div
        data-node-id={node.nodeId}
        style={{
          left: node.x,
          top: node.y,
          width: node.width,
          height: collapsed ? (groupMembers.length > 0 ? 86 : 44) : node.height,
          backgroundColor: fillColor,
          borderColor:
            node.borderColor || (selected ? 'var(--vd-accent)' : 'rgba(148,163,184,0.45)'),
        }}
        onMouseEnter={() => setHoveredNode(node.nodeId)}
        onMouseLeave={() => setHoveredNode(null)}
        onPointerDown={(e) => onStartDrag(e, node)}
        onContextMenu={(e) => onContextMenu(e, node)}
        className={`absolute rounded-xl border-2 border-dashed flex flex-col select-none transition-colors ${zClass} ${pulsing ? 'vd-pulse-jump' : ''} ${findRingClass}`}
      >
        <div className="h-9 px-3 flex items-center justify-between gap-2 border-b border-line-subtle/50 bg-surface-panel/75 rounded-t-[10px]">
          <div className="flex items-center gap-2 min-w-0">
            <Frame className="w-3.5 h-3.5 text-sky-400 shrink-0" />
            {node.group?.stageTag && (
              <span className="px-1.5 py-0.5 rounded bg-sky-600/25 text-sky-300 text-[10px] font-semibold shrink-0">
                {node.group.stageTag}
              </span>
            )}
            {renaming && !readOnlyMode ? (
              <input
                value={titleDraft}
                autoFocus
                onPointerDown={(e) => e.stopPropagation()}
                onChange={(e) => setTitleDraft(e.target.value)}
                onBlur={commitRename}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') commitRename();
                  if (e.key === 'Escape') {
                    setTitleDraft(node.title);
                    setRenaming(false);
                  }
                }}
                className="bg-surface-elevated border border-brand rounded px-1.5 py-0.5 text-xs text-ink-primary outline-none w-48"
              />
            ) : (
              <span
                onDoubleClick={(e) => {
                  if (readOnlyMode) return;
                  e.stopPropagation();
                  setTitleDraft(node.title);
                  setRenaming(true);
                }}
                className="text-xs font-bold text-ink-primary truncate"
              >
                <HighlightText
                  text={node.title}
                  query={findQuery}
                  activeNode={findMatchState === 'active'}
                />
              </span>
            )}
            {collapsed && (
              <span className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-[10px] text-ink-muted shrink-0">
                {groupMembers.length} 个成员
              </span>
            )}
          </div>
          <div className="flex items-center gap-1 shrink-0">
            {!readOnlyMode && (
              <button
                type="button"
                title="重命名分组"
                onPointerDown={(e) => e.stopPropagation()}
                onClick={(e) => {
                  e.stopPropagation();
                  setTitleDraft(node.title);
                  setRenaming(true);
                }}
                className="p-1 rounded text-ink-muted hover:text-ink-primary"
              >
                <Pencil className="w-3 h-3" />
              </button>
            )}
            <button
              type="button"
              onPointerDown={(e) => e.stopPropagation()}
              onClick={(e) => {
                e.stopPropagation();
                updateNode(
                  node.nodeId,
                  {
                    group: {
                      fillColor,
                      stageTag: node.group?.stageTag ?? '',
                      collapsed: !collapsed,
                    },
                  },
                  true,
                );
              }}
              className="px-1.5 py-0.5 rounded bg-surface-elevated border border-line-subtle text-[10px] text-ink-secondary hover:text-ink-primary"
            >
              {collapsed ? '展开' : '折叠'}
            </button>
          </div>
        </div>

        {collapsed && groupMembers.length > 0 && (
          <div className="px-3 py-2 flex items-center gap-1.5 overflow-hidden text-[10.5px] text-ink-secondary">
            {groupMembers.slice(0, 4).map((m) => (
              <span
                key={m.nodeId}
                className="px-2 py-0.5 rounded-md bg-surface-elevated/90 border border-line-subtle truncate max-w-[140px]"
              >
                {m.title}
              </span>
            ))}
            {groupMembers.length > 4 && (
              <span className="text-ink-muted shrink-0">+{groupMembers.length - 4}</span>
            )}
          </div>
        )}

        {!collapsed && showStateB && (
          <div
            title="拖拽调整分组框大小"
            onPointerDown={handleResizeDown}
            className="absolute right-0.5 bottom-0.5 z-30 w-5 h-5 cursor-nwse-resize flex items-end justify-end p-1"
          >
            <span className="w-2.5 h-2.5 border-r-2 border-b-2 border-sky-400 rounded-br-[2px]" />
          </div>
        )}
      </div>
    );
  }

  return (
    <div
      data-node-id={node.nodeId}
      style={{
        left: node.x,
        top: node.y,
        width: node.width,
        height: isModule ? 'auto' : node.height,
        outlineColor: !isModule && node.borderColor ? node.borderColor : undefined,
      }}
      onMouseEnter={() => setHoveredNode(node.nodeId)}
      onMouseLeave={() => setHoveredNode(null)}
      onPointerDown={(e) => onStartDrag(e, node)}
      onContextMenu={(e) => onContextMenu(e, node)}
      className={
        isModule
          ? `absolute flex flex-col ${zClass} ${pulsing ? 'vd-pulse-jump' : ''} ${findRingClass}`
          : `vd-node-shell bg-surface-panel flex flex-col ${
              selected ? 'state-c' : hovered ? 'state-b' : ''
            } ${zClass} ${pulsing ? 'vd-pulse-jump' : ''} ${findRingClass}`
      }
    >
      {/* Top Floating Label (Updream _typeLabel: top -26px, 13.5px semibold, no bg pill) */}
      <div className="absolute -top-[26px] left-[1px] right-0 flex items-center gap-1.5 h-5">
        <LogoIcon className="w-3.5 h-3.5 shrink-0 text-ink-primary opacity-75" />
        {renaming ? (
          <input
            value={titleDraft}
            autoFocus
            onPointerDown={(e) => e.stopPropagation()}
            onChange={(e) => setTitleDraft(e.target.value)}
            onBlur={commitRename}
            onKeyDown={(e) => {
              if (e.key === 'Enter') commitRename();
              if (e.key === 'Escape') {
                setTitleDraft(node.title);
                setRenaming(false);
              }
            }}
            className="bg-surface-elevated border border-brand rounded px-1.5 py-0.5 text-xs text-ink-primary outline-none w-44"
          />
        ) : (
          <span className="text-[13px] font-semibold text-ink-primary truncate">
            <HighlightText
              text={node.title}
              query={findQuery}
              activeNode={findMatchState === 'active'}
            />
          </span>
        )}

        {showStateB && !renaming && (
          <button
            type="button"
            title="重命名"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={(e) => {
              e.stopPropagation();
              setTitleDraft(node.title);
              setRenaming(true);
            }}
            className="p-0.5 rounded text-ink-muted hover:text-ink-primary shrink-0"
          >
            <Pencil className="w-3 h-3" />
          </button>
        )}
      </div>

      {/* State B: Replace / Refresh Local File Corner Icons (for FileContainer non-folder) */}
      {showStateB && node.primitiveKind === 'fileContainer' && node.fileSubKind !== 'folder' && (
        <div className="absolute top-2 left-2 z-30 flex items-center gap-1">
          <button
            type="button"
            title="替换本地文件"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={(e) => {
              e.stopPropagation();
              onRequestBindFile(node.nodeId);
            }}
            className="h-6 px-1.5 rounded-md bg-black/75 hover:bg-brand text-white text-[10px] flex items-center gap-1 backdrop-blur"
          >
            <FileCode2 className="w-3 h-3" />
            <span>替换</span>
          </button>
          {node.filePath && (
            <button
              type="button"
              title="手动从磁盘刷新文件内容"
              onPointerDown={(e) => e.stopPropagation()}
              onClick={(e) => {
                e.stopPropagation();
                void handleRefreshFileContent();
              }}
              className="h-6 px-1.5 rounded-md bg-black/75 hover:bg-emerald-600 text-white text-[10px] flex items-center gap-1 backdrop-blur"
            >
              <RefreshCw className="w-3 h-3" />
              <span>刷新</span>
            </button>
          )}
        </div>
      )}

      {/* State B: Oversized Zero-Gap Hit Zone (64x96px, z-70 above all edges) wrapping '+' Port */}
      {showStateB && allowLeftInput && !isModule && (
        <button
          type="button"
          title="接收上游连线"
          onPointerDown={(e) => e.stopPropagation()}
          onPointerUp={(e) => {
            e.stopPropagation();
            onCompleteConnect(node.nodeId);
          }}
          className="group absolute -left-[60px] top-1/2 -translate-y-1/2 z-[70] w-[64px] h-[96px] flex items-center justify-start pl-[10px] cursor-crosshair bg-transparent"
        >
          <span className="vd-updream-port shadow">
            <Plus className="w-3.5 h-3.5" />
          </span>
        </button>
      )}

      {showStateB && allowRightOutput && (
        <button
          type="button"
          title="拖出连线"
          onPointerDown={(e) => onStartConnect(e, node)}
          className="group absolute -right-[60px] top-1/2 -translate-y-1/2 z-[70] w-[64px] h-[96px] flex items-center justify-end pr-[10px] cursor-crosshair bg-transparent"
        >
          <span className="vd-updream-port shadow">
            <Plus className="w-3.5 h-3.5" />
          </span>
        </button>
      )}

      {/* Main Card Body per Primitive Kind */}
      <div
        className={
          isModule
            ? 'w-full flex flex-col overflow-visible'
            : 'flex-1 min-h-0 w-full rounded-[8px] overflow-hidden flex flex-col'
        }
      >
        {isTextLike ? (
          /* 文件/文本节点：原生 Markdown + Mermaid 渲染，文件型文本只读并支持切片锚点/外部打开 */
          <div
            onDoubleClick={(e) => {
              if (readOnlyMode || isFileTextNode) return;
              e.stopPropagation();
              setEditingText(true);
            }}
            className="flex-1 min-h-0 flex flex-col p-3.5 relative"
          >
            {isFileTextNode ? (
              <div className="flex items-center justify-between gap-1.5 pb-1.5 mb-1.5 border-b border-line-subtle text-[10px] text-ink-muted shrink-0">
                <div className="flex items-center gap-1 min-w-0">
                  <span
                    className="truncate font-mono"
                    title={node.sourceRef || node.filePath || '本地文本文件'}
                  >
                    {node.filePath || '本地文本文件'}
                  </span>
                  {node.contentSliceAnchor && (
                    <span className="px-1 py-0.2 rounded bg-sky-500/15 border border-sky-500/40 text-sky-300 font-mono shrink-0">
                      {node.contentSliceAnchor}
                    </span>
                  )}
                </div>
                <div className="flex items-center gap-1 shrink-0">
                  <button
                    type="button"
                    title={showRawText ? '切换为 Markdown 渲染视图' : '切换为原文视图'}
                    onPointerDown={(e) => e.stopPropagation()}
                    onClick={(e) => {
                      e.stopPropagation();
                      setShowRawText((v) => !v);
                    }}
                    className="px-1 py-0.5 rounded bg-surface-elevated border border-line-subtle hover:text-ink-primary inline-flex items-center gap-0.5"
                  >
                    <Eye className="w-2.5 h-2.5" />
                    <span>{showRawText ? '渲染' : '原文'}</span>
                  </button>
                  {node.filePath && (
                    <button
                      type="button"
                      title="使用默认关联程序 / VS Code 打开"
                      onPointerDown={(e) => e.stopPropagation()}
                      onClick={(e) => {
                        e.stopPropagation();
                        void handleOpenExternal();
                      }}
                      className="px-1 py-0.5 rounded bg-surface-elevated border border-line-subtle hover:text-brand inline-flex items-center gap-0.5"
                    >
                      <ExternalLink className="w-2.5 h-2.5" />
                      <span>外部</span>
                    </button>
                  )}
                </div>
              </div>
            ) : (
              showStateB &&
              !editingText && (
                <button
                  type="button"
                  title={showRawText ? '切换为 Markdown 渲染' : '查看源码'}
                  onPointerDown={(e) => e.stopPropagation()}
                  onClick={(e) => {
                    e.stopPropagation();
                    setShowRawText((v) => !v);
                  }}
                  className="absolute top-2 right-2 z-20 px-1.5 py-0.5 rounded bg-surface-elevated/90 border border-line-subtle text-[10px] text-ink-muted hover:text-ink-primary inline-flex items-center gap-0.5"
                >
                  <Eye className="w-2.5 h-2.5" />
                  <span>{showRawText ? '渲染' : '原文'}</span>
                </button>
              )
            )}
            {editingText && !isFileTextNode && !readOnlyMode ? (
              <textarea
                value={node.textContent === '双击编辑文本...' ? '' : node.textContent}
                autoFocus
                onPointerDown={(e) => e.stopPropagation()}
                onWheel={(e) => e.stopPropagation()}
                onChange={(e) => updateNode(node.nodeId, { textContent: e.target.value })}
                onBlur={() => setEditingText(false)}
                onKeyDown={(e) => {
                  if (e.key === 'Escape') setEditingText(false);
                }}
                style={{
                  fontSize: `calc(var(--vd-editor-font) + ${(node.fontSize || 13) - 13}px)`,
                }}
                className="flex-1 min-h-0 w-full resize-none bg-transparent text-ink-primary leading-relaxed outline-none select-text"
              />
            ) : (
              <div
                onWheel={(e) => {
                  if (e.currentTarget.scrollHeight > e.currentTarget.clientHeight) {
                    e.stopPropagation();
                  }
                }}
                style={{
                  fontSize: `calc(var(--vd-editor-font) + ${(node.fontSize || 13) - 13}px)`,
                }}
                className={`flex-1 min-h-0 w-full leading-relaxed text-ink-primary overflow-y-auto ${
                  showRawText
                    ? 'whitespace-pre-wrap break-words font-mono text-[11.5px] select-text'
                    : isFileTextNode
                      ? 'select-text'
                      : 'select-none'
                }`}
              >
                {(() => {
                  const displayText =
                    node.textContent === '双击编辑文本...' ? '' : node.textContent;
                  if (!displayText) return null;
                  if (showRawText) {
                    return (
                      <HighlightText
                        text={displayText}
                        query={findQuery}
                        activeNode={findMatchState === 'active'}
                      />
                    );
                  }
                  return <MarkdownRenderer content={displayText} />;
                })()}
              </div>
            )}
          </div>
        ) : node.primitiveKind === 'fileContainer' && node.fileSubKind === 'folder' ? (
          <FolderNodeBody node={node} />
        ) : node.primitiveKind === 'fileContainer' ? (
          <MediaFileNodeBody node={node} zoom={zoom} onRequestBindFile={onRequestBindFile} />
        ) : node.primitiveKind === 'humanGateContainer' ? (
          <HumanGateNodeBody node={node} />
        ) : node.primitiveKind === 'checklistContainer' ? (
          <ChecklistNodeBody node={node} />
        ) : node.primitiveKind === 'canvasPortalContainer' ? (
          <CanvasPortalNodeBody node={node} />
        ) : isModule ? (
          <ModuleNodeBody
            node={node}
            selected={selected}
            hovered={hovered}
            showPorts={showStateB}
            onStartHeaderConnect={(e, n) => onStartConnect(e, n, { semantic: 'normal' })}
            onCompleteHeaderConnect={(nid) => onCompleteConnect(nid)}
            onStartSlotConnect={(e, n, slot: NodeSlotIR) =>
              onStartConnect(e, n, {
                sourceSlotId: slot.slotId,
                semantic: slot.preferredEdgeSemantic,
              })
            }
            onCompleteSlotConnect={(nid, slotId) => onCompleteConnect(nid, slotId)}
            onOpenConfigIr={(nid) => setModuleIrNodeId(nid)}
          />
        ) : node.primitiveKind === 'behaviorContainer' ? (
          <BehaviorNodeBody
            node={node}
            showPorts={showStateB}
            onStartBranchConnect={(e, n, branch) =>
              onStartConnect(e, n, {
                sourceSlotId: branch === 'trueBranch' ? 'true' : 'false',
                branch,
                semantic: 'stateTransition',
              })
            }
          />
        ) : (
          /* ExecutionContainer Minimal Updream Card: Clean preview + status badge (Config lives in Bottom Composer!) */
          <div
            onDoubleClick={(e) => {
              e.stopPropagation();
              setExecConfigNodeId(node.nodeId);
            }}
            className="flex-1 min-h-0 relative flex flex-col justify-between p-3.5"
          >
            {execTailImage ? (
              <img
                src={execTailImage}
                alt={node.title}
                draggable={false}
                decoding="async"
                loading="lazy"
                className="absolute inset-0 w-full h-full object-contain bg-black/35 pointer-events-none"
              />
            ) : execTailVideo ? (
              <video
                key={execTailVideo}
                src={execTailVideo}
                muted
                playsInline
                preload="metadata"
                onLoadedMetadata={(e) => {
                  const v = e.currentTarget;
                  if (v.paused && v.currentTime === 0 && v.duration > 0.1) {
                    try {
                      v.currentTime = Math.min(0.1, v.duration * 0.05);
                    } catch {
                      // ignore
                    }
                  }
                }}
                className="absolute inset-0 w-full h-full object-contain bg-black/60 pointer-events-none opacity-90"
              />
            ) : null}

            {/* Top-right opaque status pill */}
            <div className="relative z-10 flex items-center justify-between gap-2">
              <span className="inline-flex items-center gap-1.5 rounded-md bg-black/75 px-2 py-0.5 text-[11px] font-medium text-[#e5e5e5] max-w-[200px] truncate">
                <FileCode2 className="w-3 h-3 shrink-0 opacity-80" />
                <span className="truncate">
                  {activePreset?.name || node.execution?.configProfileName || '默认脚本配置'}
                </span>
              </span>

              <span className="inline-flex items-center gap-1.5 rounded-full bg-black/75 border border-white/15 px-2.5 py-0.5 text-[10.5px] font-medium text-[#e5e5e5] shrink-0">
                <span
                  className="w-1.5 h-1.5 rounded-full"
                  style={{ backgroundColor: execStatus.dot }}
                />
                {execStatus.label}
              </span>
            </div>

            {/* Live Structured Progress Overlay (VIBEDREAM_PROGRESS:{...} + WDDM Spill Alert) */}
            {node.executionState === 'running' ? (
              <div
                className={`relative z-10 flex-1 min-h-0 my-2 flex flex-col justify-center gap-1.5 rounded-lg backdrop-blur-sm border p-2.5 ${
                  liveProgress?.spillWarning
                    ? 'bg-rose-950/90 border-rose-500'
                    : 'bg-black/65 border-white/10'
                }`}
              >
                <div className="flex items-center justify-between gap-2 text-[11px] text-[#e5e5e5]">
                  <span className="font-medium truncate">
                    {liveProgress?.spillWarning
                      ? '⚠ 疑似爆显存回落内存'
                      : liveProgress?.stage
                        ? `[${liveProgress.stage}] ${liveProgress.message || '执行中'}`
                        : liveProgress?.message || '正在执行脚本...'}
                  </span>
                  <span className="font-mono text-sky-300 shrink-0">
                    {`${Math.round(liveProgress?.percent ?? 0)}%`}
                  </span>
                </div>
                <div className="w-full h-1.5 rounded-full bg-white/15 overflow-hidden">
                  <div
                    className={`h-full rounded-full transition-all duration-300 ${
                      liveProgress?.spillWarning ? 'bg-rose-500' : 'bg-sky-400'
                    } ${liveProgress ? '' : 'animate-pulse'}`}
                    style={{
                      width: `${Math.max(liveProgress ? 4 : 3, Math.min(100, liveProgress?.percent ?? 0))}%`,
                    }}
                  />
                </div>
                {(liveProgress?.vramUsedMb || liveProgress?.spillReason) && (
                  <div className="text-[9.5px] font-mono text-white/80 truncate">
                    {liveProgress.spillReason
                      ? liveProgress.spillReason
                      : `VRAM ${((liveProgress.vramUsedMb ?? 0) / 1024).toFixed(1)}${liveProgress.vramTotalMb ? `/${(liveProgress.vramTotalMb / 1024).toFixed(1)}` : ''}G${liveProgress.tempC ? ` · ${Math.round(liveProgress.tempC)}°C` : ''}${liveProgress.powerW ? ` · ${Math.round(liveProgress.powerW)}W` : ''}`}
                  </div>
                )}
                <div className="flex items-center justify-between gap-2 text-[10px] text-white/65">
                  <span className="font-mono truncate">
                    {liveProgress?.step !== undefined && liveProgress?.totalSteps
                      ? `步数 ${liveProgress.step}/${liveProgress.totalSteps}`
                      : liveProgress?.jobId
                        ? `任务 ${liveProgress.jobId}`
                        : '运行中'}
                  </span>
                  <div className="flex items-center gap-1 shrink-0">
                    <button
                      type="button"
                      onPointerDown={(e) => e.stopPropagation()}
                      onClick={(e) => {
                        e.stopPropagation();
                        setExecLogNodeId(node.nodeId);
                      }}
                      className="inline-flex items-center gap-1 rounded-full bg-white/15 hover:bg-white/25 text-white px-2 py-0.5 font-semibold shrink-0"
                    >
                      日志
                    </button>
                    <button
                      type="button"
                      onPointerDown={(e) => e.stopPropagation()}
                      onClick={(e) => {
                        e.stopPropagation();
                        void cancelSingleNode(node.nodeId);
                      }}
                      className="inline-flex items-center gap-1 rounded-full bg-rose-600/90 hover:bg-rose-500 text-white px-2 py-0.5 font-semibold shrink-0"
                    >
                      <Square className="w-2.5 h-2.5 fill-current" />
                      停止
                    </button>
                  </div>
                </div>
              </div>
            ) : !execTailImage && !execTailVideo ? (
              <div className="relative z-10 flex-1 min-h-0 my-2 flex flex-col justify-center gap-1.5">
                {node.tailAttachment?.textPreview ? (
                  <div className="text-[12px] text-ink-primary line-clamp-4 whitespace-pre-wrap leading-relaxed">
                    {node.tailAttachment.textPreview}
                  </div>
                ) : node.execution?.promptText ? (
                  <div className="text-[12px] text-ink-secondary line-clamp-3 whitespace-pre-wrap leading-relaxed">
                    {node.execution.promptText}
                  </div>
                ) : (
                  <div className="text-[11.5px] text-ink-muted text-center">
                    选中节点在下方悬浮框选择配置文件并执行
                  </div>
                )}
              </div>
            ) : null}

            {/* Bottom concise parameter summary + quick Log Monitor button */}
            <div className="relative z-10 flex items-center justify-between gap-2 text-[10.5px] text-ink-muted">
              <span className="font-mono truncate">
                {Object.entries(execParams)
                  .slice(0, 3)
                  .map(([, v]) => v)
                  .join(' · ') || '默认参数'}
              </span>
              <div className="flex items-center gap-1 shrink-0">
                <button
                  type="button"
                  title="打开运行日志与显存/ETA监控中窗口"
                  onPointerDown={(e) => e.stopPropagation()}
                  onClick={(e) => {
                    e.stopPropagation();
                    setExecLogNodeId(node.nodeId);
                  }}
                  className="px-1.5 py-0.5 rounded bg-black/65 hover:bg-brand text-[#e5e5e5] hover:text-white font-medium transition-colors"
                >
                  日志监控
                </button>
                {node.tailHistory && node.tailHistory.length > 1 && (
                  <span className="px-1.5 py-0.5 rounded bg-black/60 text-[#e5e5e5] font-mono shrink-0">
                    {node.tailHistory.length} 份结果
                  </span>
                )}
              </div>
            </div>
          </div>
        )}
      </div>

      {/* Execution Node Right "Little Tail" Attachment (with multi-result popup switcher & per-output tabs) */}
      {node.primitiveKind === 'executionContainer' && node.tailAttachment && (
        <TailAttachmentCard
          parentNode={node}
          showPort={showStateB}
          onStartConnectFromTail={(e, n, sourceSlotId) =>
            onStartConnect(e, n, { sourceSlotId: sourceSlotId || '__tail__', semantic: 'normal' })
          }
        />
      )}

      {/* SE Resize Handle */}
      {showStateB && !isModule && (
        <div
          title="调整大小"
          onPointerDown={handleResizeDown}
          className="absolute right-0.5 bottom-0.5 z-30 w-4 h-4 cursor-nwse-resize flex items-end justify-end p-0.5"
        >
          <span className="w-2 h-2 border-r-2 border-b-2 border-ink-muted rounded-br-[2px]" />
        </div>
      )}
    </div>
  );
}
