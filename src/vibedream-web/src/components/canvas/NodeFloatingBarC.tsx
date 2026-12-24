import type { CanvasNodeIR } from '@/bridge/contractTypes';
import { invokeHost } from '@/bridge/ipcBridge';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import {
  Ban,
  Code2,
  Download,
  FolderOpen,
  Maximize2,
  Minimize2,
  Pencil,
  Play,
  RefreshCw,
  Settings2,
  Trash2,
} from 'lucide-react';
import { useState } from 'react';

interface NodeFloatingBarCProps {
  node: CanvasNodeIR;
  onRunExecution: (nodeId: string) => void;
  onRunBehavior: (nodeId: string) => void;
  onRequestBindFile: (nodeId: string) => void;
}

const BORDER_PALETTE = ['', '#4f8cff', '#10b981', '#f59e0b', '#ec4899', '#8b5cf6', '#ef4444'];

/**
 * 节点 C 态（选中态）上方悬浮编辑栏（1:1 复刻 Updream .-u-node-bar）：
 * - 36px 磨砂圆胶囊，悬浮按钮反色（实底高对比）
 * - 按节点职责提供最恰当的快捷动作，杜绝多余杂项
 */
export function NodeFloatingBarC({
  node,
  onRunExecution,
  onRunBehavior,
  onRequestBindFile,
}: NodeFloatingBarCProps) {
  const [colorMenuOpen, setColorMenuOpen] = useState(false);

  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const deleteNodeById = useGraphCanvasStore((s) => s.deleteNodeById);
  const setDetailTextNodeId = useWorkspaceUiStore((s) => s.setDetailTextNodeId);
  const setExecConfigNodeId = useWorkspaceUiStore((s) => s.setExecConfigNodeId);
  const setModuleIrNodeId = useWorkspaceUiStore((s) => s.setModuleIrNodeId);
  const pushToast = useWorkspaceUiStore((s) => s.pushToast);

  const isTextLike =
    node.primitiveKind === 'textContainer' ||
    (node.primitiveKind === 'fileContainer' &&
      (node.fileSubKind === 'text' || node.fileSubKind === 'code'));

  const handleDownloadText = () => {
    const content = node.textContent || node.summary || '';
    const blob = new Blob([content], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${node.title}.txt`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    pushToast(`已导出「${node.title}.txt」`, 'success');
  };

  return (
    <div
      onPointerDown={(e) => e.stopPropagation()}
      onWheel={(e) => e.stopPropagation()}
      className="vd-updream-bar flex items-center gap-0.5 text-xs text-ink-primary whitespace-nowrap"
    >
      {/* 最小交集：边框标色 */}
      <div className="relative">
        <button
          type="button"
          title="边框换色"
          onClick={() => setColorMenuOpen((v) => !v)}
          className="w-7 h-7 rounded-full flex items-center justify-center hover:bg-white/10"
        >
          <span
            className="w-4 h-4 rounded-full border border-dashed border-line-strong flex items-center justify-center"
            style={{ backgroundColor: node.borderColor || 'transparent' }}
          >
            {!node.borderColor && <Ban className="w-2.5 h-2.5 text-ink-muted" />}
          </span>
        </button>

        {colorMenuOpen && (
          <div className="vd-glass-strong absolute left-0 top-9 z-50 rounded-xl p-2 flex items-center gap-1.5">
            {BORDER_PALETTE.map((c, idx) => (
              <button
                key={idx}
                type="button"
                title={c ? `边框色 ${c}` : '恢复默认边框'}
                onClick={() => {
                  updateNode(node.nodeId, { borderColor: c }, true);
                  setColorMenuOpen(false);
                }}
                className="w-5 h-5 rounded-full border border-white/25 flex items-center justify-center"
                style={{ backgroundColor: c || 'transparent' }}
              >
                {!c && <Ban className="w-3 h-3 text-ink-muted" />}
              </button>
            ))}
          </div>
        )}
      </div>

      {/* 文字节点：A- / A+ / 编辑大窗 / 下载 */}
      {isTextLike && (
        <>
          <button
            type="button"
            title="减小字号"
            onClick={() =>
              updateNode(node.nodeId, { fontSize: Math.max(10, (node.fontSize || 13) - 2) })
            }
            className="vd-updream-bar-btn"
          >
            A-
          </button>
          <button
            type="button"
            title="增大字号"
            onClick={() =>
              updateNode(node.nodeId, { fontSize: Math.min(28, (node.fontSize || 13) + 2) })
            }
            className="vd-updream-bar-btn"
          >
            A+
          </button>
          <button
            type="button"
            onClick={() => setDetailTextNodeId(node.nodeId)}
            className="vd-updream-bar-btn"
          >
            <Pencil className="w-3 h-3" />
            编辑
          </button>
          <button type="button" onClick={handleDownloadText} className="vd-updream-bar-btn">
            <Download className="w-3 h-3" />
            下载
          </button>
        </>
      )}

      {/* 媒体文件节点：替换文件 / 打开所在目录 */}
      {node.primitiveKind === 'fileContainer' && !isTextLike && (
        <>
          <button
            type="button"
            onClick={() => onRequestBindFile(node.nodeId)}
            className="vd-updream-bar-btn"
          >
            <RefreshCw className="w-3 h-3" />
            替换文件
          </button>
          {node.filePath && (
            <button
              type="button"
              onClick={() => void invokeHost('file.reveal', { relativePath: node.filePath })}
              className="vd-updream-bar-btn"
            >
              <FolderOpen className="w-3 h-3" />
              定位文件
            </button>
          )}
        </>
      )}

      {/* 执行节点：运行 / 完整脚本配置 */}
      {node.primitiveKind === 'executionContainer' && (
        <>
          <button
            type="button"
            onClick={() => onRunExecution(node.nodeId)}
            className="vd-updream-bar-btn"
          >
            <Play className="w-3 h-3 fill-current" />
            执行
          </button>
          <button
            type="button"
            onClick={() => setExecConfigNodeId(node.nodeId)}
            className="vd-updream-bar-btn"
          >
            <Settings2 className="w-3 h-3" />
            脚本配置
          </button>
        </>
      )}

      {/* 模块节点：折叠↔展开 / 编辑成员 */}
      {node.primitiveKind === 'moduleContainer' && (
        <>
          <button
            type="button"
            onClick={() => updateNode(node.nodeId, { isExpanded: !node.isExpanded }, true)}
            className="vd-updream-bar-btn"
          >
            {node.isExpanded ? (
              <>
                <Minimize2 className="w-3 h-3" />
                折叠
              </>
            ) : (
              <>
                <Maximize2 className="w-3 h-3" />
                展开
              </>
            )}
          </button>
          <button
            type="button"
            onClick={() => setModuleIrNodeId(node.nodeId)}
            className="vd-updream-bar-btn"
          >
            <Code2 className="w-3 h-3" />
            编辑成员
          </button>
        </>
      )}

      {/* 行为树节点：运行子树 */}
      {node.primitiveKind === 'behaviorContainer' && (
        <button
          type="button"
          onClick={() => onRunBehavior(node.nodeId)}
          className="vd-updream-bar-btn"
        >
          <Play className="w-3 h-3 fill-current" />
          运行行为树
        </button>
      )}

      {/* 通用删除按钮 */}
      <button
        type="button"
        title="删除节点"
        onClick={() => deleteNodeById(node.nodeId)}
        className="vd-updream-bar-btn hover:!bg-rose-600 hover:!text-white"
      >
        <Trash2 className="w-3 h-3" />
      </button>
    </div>
  );
}
