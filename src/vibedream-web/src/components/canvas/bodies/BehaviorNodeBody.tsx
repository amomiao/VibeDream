import type { BTControlKind, BTParallelPolicy, CanvasNodeIR } from '@/bridge/contractTypes';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { CheckCircle2, Plus, XCircle } from 'lucide-react';
import type React from 'react';

interface BehaviorNodeBodyProps {
  node: CanvasNodeIR;
  showPorts: boolean;
  onStartBranchConnect: (
    e: React.PointerEvent,
    node: CanvasNodeIR,
    branch: 'trueBranch' | 'falseBranch',
  ) => void;
}

interface BtMeta {
  group: '组合' | '修饰' | '叶子';
  label: string;
  accent: string;
  badgeBg: string;
  badgeFg: string;
  hint: string;
}

const BT_META: Record<BTControlKind, BtMeta> = {
  sequence: {
    group: '组合',
    label: '顺序 Sequence',
    accent: '#38bdf8',
    badgeBg: 'rgba(56, 189, 248, 0.18)',
    badgeFg: '#38bdf8',
    hint: '按序执行子节点，全成则成',
  },
  selector: {
    group: '组合',
    label: '选择 Selector',
    accent: '#34d399',
    badgeBg: 'rgba(52, 211, 153, 0.18)',
    badgeFg: '#34d399',
    hint: '依次尝试子节点，首胜即止',
  },
  reactiveSequence: {
    group: '组合',
    label: '响应顺序',
    accent: '#38bdf8',
    badgeBg: 'rgba(56, 189, 248, 0.18)',
    badgeFg: '#38bdf8',
    hint: '每帧重检前序，失效即中止',
  },
  reactiveSelector: {
    group: '组合',
    label: '响应选择',
    accent: '#34d399',
    badgeBg: 'rgba(52, 211, 153, 0.18)',
    badgeFg: '#34d399',
    hint: '高优分支可随时打断低优',
  },
  parallel: {
    group: '组合',
    label: '并行 Parallel',
    accent: '#a78bfa',
    badgeBg: 'rgba(167, 139, 250, 0.20)',
    badgeFg: '#a78bfa',
    hint: '并行评估全部子节点',
  },
  inverter: {
    group: '修饰',
    label: '取反 Inverter',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: 'Success ↔ Failure 反转',
  },
  succeeder: {
    group: '修饰',
    label: '恒成功',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: '始终返回 Success',
  },
  failer: {
    group: '修饰',
    label: '恒失败',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: '始终返回 Failure',
  },
  repeater: {
    group: '修饰',
    label: '重复 Repeater',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: '按次数循环执行子节点',
  },
  cooldown: {
    group: '修饰',
    label: '冷却 Cooldown',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: '冷却期内拦截再次触发',
  },
  timeout: {
    group: '修饰',
    label: '超时 Timeout',
    accent: '#fb923c',
    badgeBg: 'rgba(251, 146, 60, 0.20)',
    badgeFg: '#fb923c',
    hint: '限定子节点最长执行时限',
  },
  condition: {
    group: '叶子',
    label: '条件 Condition',
    accent: '#facc15',
    badgeBg: 'rgba(250, 204, 21, 0.18)',
    badgeFg: '#eab308',
    hint: '判定黑板并路由 True/False',
  },
  action: {
    group: '叶子',
    label: '动作 Action',
    accent: '#2dd4bf',
    badgeBg: 'rgba(45, 212, 191, 0.18)',
    badgeFg: '#14b8a6',
    hint: '执行操作或写入黑板键值',
  },
  subTree: {
    group: '叶子',
    label: '子树 SubTree',
    accent: '#f472b6',
    badgeBg: 'rgba(244, 114, 182, 0.20)',
    badgeFg: '#ec4899',
    hint: '引用同工作区子画布行为树',
  },
  state: {
    group: '叶子',
    label: '状态 State',
    accent: '#2dd4bf',
    badgeBg: 'rgba(45, 212, 191, 0.18)',
    badgeFg: '#14b8a6',
    hint: '状态执行节点',
  },
};

const STATE_DOT: Record<string, { label: string; dot: string }> = {
  inactive: { label: '待执行', dot: '#737373' },
  running: { label: 'Running', dot: '#38bdf8' },
  success: { label: 'Success', dot: '#34d399' },
  failure: { label: 'Failure', dot: '#f87171' },
  aborted: { label: 'Aborted', dot: '#fb923c' },
};

/**
 * 完整 Momos.BehaviorTree 14 类行为树节点体（Updream 极简哑光风格 + 3px 语义色顶条）：
 * - 根据具体节点作用展示专属参数（Parallel 策略 / Repeater 次数 / Cooldown&Timeout 时长 / Condition 黑板判定 / Action 写入 / SubTree 画布选择）
 */
export function BehaviorNodeBody({ node, showPorts, onStartBranchConnect }: BehaviorNodeBodyProps) {
  const updateNode = useGraphCanvasStore((s) => s.updateNode);
  const canvases = useGraphCanvasStore((s) => s.manifest?.canvases);

  const spec = node.behavior ?? {
    controlKind: 'condition' as const,
    intentExpression: '',
    blackboardKey: 'ready',
    compareOp: 'eq',
    compareValue: 'true',
  };

  const kind = spec.controlKind ?? 'condition';
  const meta = BT_META[kind] ?? BT_META.condition;
  const stateInfo = STATE_DOT[node.executionState] ?? STATE_DOT.inactive;

  const patchBehavior = (patch: Partial<typeof spec>) => {
    updateNode(node.nodeId, { behavior: { ...spec, ...patch } });
  };

  return (
    <div className="flex-1 min-h-0 flex flex-col relative">
      {/* 3px Momos 语义色顶条 */}
      <div className="h-[3px] w-full shrink-0" style={{ backgroundColor: meta.accent }} />

      <div className="flex-1 min-h-0 px-3 py-2.5 flex flex-col justify-between gap-2 text-xs">
        <div className="flex items-center justify-between gap-2">
          <span
            className="text-[10.5px] font-semibold px-2 py-0.5 rounded"
            style={{ backgroundColor: meta.badgeBg, color: meta.badgeFg }}
          >
            {meta.group} · {meta.label}
          </span>
          <span className="inline-flex items-center gap-1.5 text-[10.5px] text-ink-secondary shrink-0">
            <span className="w-1.5 h-1.5 rounded-full" style={{ backgroundColor: stateInfo.dot }} />
            {stateInfo.label}
          </span>
        </div>

        {/* 按节点类型展示专属参数 */}
        {kind === 'parallel' ? (
          <div className="grid grid-cols-2 gap-1.5 text-[10.5px]">
            <label
              onPointerDown={(e) => e.stopPropagation()}
              className="flex flex-col gap-0.5 text-ink-muted"
            >
              <span>成功策略</span>
              <select
                value={spec.parallelSuccessPolicy ?? 'requireAll'}
                onChange={(e) =>
                  patchBehavior({ parallelSuccessPolicy: e.target.value as BTParallelPolicy })
                }
                className="rounded bg-surface-elevated border border-line-subtle px-1.5 py-0.5 text-ink-primary font-mono outline-none"
              >
                <option value="requireAll">RequireAll</option>
                <option value="requireOne">RequireOne</option>
              </select>
            </label>
            <label
              onPointerDown={(e) => e.stopPropagation()}
              className="flex flex-col gap-0.5 text-ink-muted"
            >
              <span>失败策略</span>
              <select
                value={spec.parallelFailPolicy ?? 'requireOne'}
                onChange={(e) =>
                  patchBehavior({ parallelFailPolicy: e.target.value as BTParallelPolicy })
                }
                className="rounded bg-surface-elevated border border-line-subtle px-1.5 py-0.5 text-ink-primary font-mono outline-none"
              >
                <option value="requireOne">RequireOne</option>
                <option value="requireAll">RequireAll</option>
              </select>
            </label>
          </div>
        ) : kind === 'repeater' ? (
          <div className="grid grid-cols-2 gap-1.5 text-[10.5px]">
            <label
              onPointerDown={(e) => e.stopPropagation()}
              className="flex items-center justify-between gap-1 rounded bg-surface-elevated border border-line-subtle px-2 py-1"
            >
              <span className="text-ink-muted">次数</span>
              <input
                type="number"
                min={1}
                max={64}
                value={spec.repeatCount ?? 3}
                onChange={(e) =>
                  patchBehavior({ repeatCount: Math.max(1, Number(e.target.value)) })
                }
                className="w-12 bg-transparent text-right font-mono text-ink-primary outline-none"
              />
            </label>
            <label
              onPointerDown={(e) => e.stopPropagation()}
              className="flex items-center justify-between gap-1 rounded bg-surface-elevated border border-line-subtle px-2 py-1"
            >
              <span className="text-ink-muted">步限</span>
              <input
                type="number"
                min={1}
                max={256}
                value={spec.maxStepsPerTick ?? 64}
                onChange={(e) =>
                  patchBehavior({ maxStepsPerTick: Math.max(1, Number(e.target.value)) })
                }
                className="w-12 bg-transparent text-right font-mono text-ink-primary outline-none"
              />
            </label>
          </div>
        ) : kind === 'cooldown' || kind === 'timeout' ? (
          <label
            onPointerDown={(e) => e.stopPropagation()}
            className="flex items-center justify-between gap-2 rounded bg-surface-elevated border border-line-subtle px-2.5 py-1 text-[11px]"
          >
            <span className="text-ink-muted">
              {kind === 'cooldown' ? '冷却时长 (秒)' : '超时时限 (秒)'}
            </span>
            <input
              type="number"
              min={0.1}
              step={0.5}
              value={spec.durationSec ?? (kind === 'cooldown' ? 5 : 10)}
              onChange={(e) => patchBehavior({ durationSec: Math.max(0, Number(e.target.value)) })}
              className="w-16 bg-transparent text-right font-mono text-ink-primary outline-none"
            />
          </label>
        ) : kind === 'condition' ? (
          <div className="grid grid-cols-3 gap-1 text-[10.5px] font-mono">
            <input
              value={spec.blackboardKey}
              onPointerDown={(e) => e.stopPropagation()}
              onChange={(e) => patchBehavior({ blackboardKey: e.target.value })}
              title="判定键"
              className="rounded bg-surface-elevated border border-line-subtle px-1.5 py-1 text-brand outline-none"
            />
            <select
              value={spec.compareOp}
              onPointerDown={(e) => e.stopPropagation()}
              onChange={(e) => patchBehavior({ compareOp: e.target.value })}
              className="rounded bg-surface-elevated border border-line-subtle px-1 py-1 text-ink-primary outline-none"
            >
              <option value="eq">==</option>
              <option value="ne">!=</option>
              <option value="gt">&gt;</option>
              <option value="ge">&gt;=</option>
              <option value="lt">&lt;</option>
              <option value="le">&lt;=</option>
              <option value="contains">含</option>
              <option value="truthy">真值</option>
            </select>
            <input
              value={spec.compareValue}
              onPointerDown={(e) => e.stopPropagation()}
              onChange={(e) => patchBehavior({ compareValue: e.target.value })}
              title="目标值"
              className="rounded bg-surface-elevated border border-line-subtle px-1.5 py-1 text-ink-primary outline-none"
            />
          </div>
        ) : kind === 'action' || kind === 'state' ? (
          <div className="grid grid-cols-2 gap-1.5 text-[10.5px] font-mono">
            <input
              value={spec.writeBlackboardKey ?? ''}
              onPointerDown={(e) => e.stopPropagation()}
              onChange={(e) => patchBehavior({ writeBlackboardKey: e.target.value })}
              placeholder="写入键 (如 done)"
              className="rounded bg-surface-elevated border border-line-subtle px-2 py-1 text-brand outline-none"
            />
            <input
              value={spec.writeBlackboardValue ?? ''}
              onPointerDown={(e) => e.stopPropagation()}
              onChange={(e) => patchBehavior({ writeBlackboardValue: e.target.value })}
              placeholder="写入值 (如 true)"
              className="rounded bg-surface-elevated border border-line-subtle px-2 py-1 text-ink-primary outline-none"
            />
          </div>
        ) : kind === 'subTree' ? (
          <select
            value={spec.subTreeId ?? ''}
            onPointerDown={(e) => e.stopPropagation()}
            onChange={(e) => patchBehavior({ subTreeId: e.target.value })}
            className="w-full rounded bg-surface-elevated border border-line-subtle px-2 py-1 text-[11px] font-mono text-ink-primary outline-none"
          >
            <option value="">选择目标子画布...</option>
            {(canvases ?? []).map((c) => (
              <option key={c.canvasId} value={c.canvasId}>
                {c.title} ({c.canvasId})
              </option>
            ))}
          </select>
        ) : (
          <div className="rounded bg-surface-elevated border border-line-subtle px-2 py-1 text-[11px] text-ink-secondary truncate">
            {spec.intentExpression || meta.hint}
          </div>
        )}

        {/* Condition 节点保留显式 True / False 双出口端口（加大零间隙热区） */}
        {kind === 'condition' && (
          <>
            <button
              type="button"
              title="True 分支出线"
              onPointerDown={(e) => onStartBranchConnect(e, node, 'trueBranch')}
              className={`absolute -right-[38px] top-[32%] -translate-y-1/2 w-[42px] h-[34px] flex items-center justify-end pr-0.5 cursor-crosshair bg-transparent transition-opacity ${
                showPorts ? 'opacity-100' : 'opacity-85'
              }`}
            >
              <span className="h-6 px-2 rounded-full bg-emerald-600 hover:bg-emerald-500 text-white text-[10px] font-bold flex items-center gap-0.5 shadow">
                <CheckCircle2 className="w-3 h-3" />
                <Plus className="w-3 h-3" />
              </span>
            </button>

            <button
              type="button"
              title="False 分支出线"
              onPointerDown={(e) => onStartBranchConnect(e, node, 'falseBranch')}
              className={`absolute -right-[38px] top-[72%] -translate-y-1/2 w-[42px] h-[34px] flex items-center justify-end pr-0.5 cursor-crosshair bg-transparent transition-opacity ${
                showPorts ? 'opacity-100' : 'opacity-85'
              }`}
            >
              <span className="h-6 px-2 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold flex items-center gap-0.5 shadow">
                <XCircle className="w-3 h-3" />
                <Plus className="w-3 h-3" />
              </span>
            </button>
          </>
        )}
      </div>
    </div>
  );
}
