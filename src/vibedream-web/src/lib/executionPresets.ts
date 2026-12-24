import type {
  CanvasNodeIR,
  ModExecutionProfile,
  ModManifest,
  ModParameterSchema,
  NodeSlotIR,
} from '@/bridge/contractTypes';

export interface ExecutionModelPreset {
  id: string;
  modId?: string;
  name: string;
  configFile: string;
  providerId?: string;
  category: string;
  status?: string;
  description: string;
  estimatedRuntimeSec?: number;
  timeoutMs?: number;
  inputLimits?: Record<string, number>;
  parameters: Record<string, string>;
  options?: Record<string, string[]>;
  parameterSchemas?: Record<string, ModParameterSchema>;
  defaultRefMediaCount?: number;
}

const CUSTOM_PRESETS_KEY = 'vibedream_exec_presets_v2';

/**
 * 宿主仅保留通用 default 脚本预设；
 * 所有业务模组（如 video-gen）的执行配置文件统一由模组自身的 profiles/index.json 与 profiles/*.json 声明式下发。
 */
export const DEFAULT_EXECUTION_PRESET: ExecutionModelPreset = {
  id: 'default',
  modId: 'core',
  name: '默认脚本配置',
  configFile: 'configs/default_script.json',
  category: 'general',
  status: 'ready',
  description: '通用本地脚本执行参数配置',
  parameters: { mode: 'standard', format: 'text' },
  parameterSchemas: {
    mode: {
      label: '执行模式',
      controlType: 'chips',
      options: ['standard', 'fast'],
      optionLabels: { standard: '标准模式', fast: '快速模式' },
    },
    format: {
      label: '输出格式',
      controlType: 'chips',
      options: ['text', 'json'],
      optionLabels: { text: '纯文本', json: 'JSON 结构' },
    },
  },
};

/** 推断单个参数的控件定义（优先 parameterSchemas，其次 options / boolean 推断） */
export function resolveParamControl(
  key: string,
  val: string,
  preset?: ExecutionModelPreset,
): ModParameterSchema {
  const explicit = preset?.parameterSchemas?.[key];
  if (explicit) {
    const mergedOptions =
      explicit.options && explicit.options.length > 0 ? explicit.options : preset?.options?.[key];
    return {
      ...explicit,
      label: explicit.label || key,
      options: mergedOptions,
      optionLabels: explicit.optionLabels,
    };
  }
  const opts = preset?.options?.[key];
  if (opts && opts.length > 0) {
    return {
      label: key,
      controlType: opts.length <= 4 ? 'chips' : 'select',
      options: opts,
    };
  }
  if (val === 'true' || val === 'false') {
    return { label: key, controlType: 'boolean' };
  }
  return { label: key, controlType: 'string' };
}

export const BUILTIN_EXECUTION_PRESETS: ExecutionModelPreset[] = [DEFAULT_EXECUTION_PRESET];

export function loadCustomExecutionPresets(): ExecutionModelPreset[] {
  if (typeof window === 'undefined') return [];
  try {
    const raw = window.localStorage.getItem(CUSTOM_PRESETS_KEY);
    if (!raw) return [];
    const custom = JSON.parse(raw) as ExecutionModelPreset[];
    return (Array.isArray(custom) ? custom : []).map((p) => ({
      ...p,
      category: 'custom',
      configFile: p.configFile || `configs/custom_${p.id}.json`,
    }));
  } catch {
    return [];
  }
}

export function loadAllExecutionPresets(
  enabledProfiles: ModExecutionProfile[] = [],
): ExecutionModelPreset[] {
  const fromMods: ExecutionModelPreset[] = enabledProfiles.map((p) => ({
    id: p.id,
    modId: p.modId,
    name: p.name,
    configFile: p.configFile || `profiles/${p.id}.json`,
    providerId: p.providerId,
    category: p.category || 'general',
    status: p.status || 'ready',
    description: p.description || '',
    estimatedRuntimeSec: p.estimatedRuntimeSec,
    timeoutMs: p.timeoutMs,
    inputLimits: p.inputLimits ? { ...p.inputLimits } : undefined,
    parameters: { ...(p.parameters ?? {}) },
    options: p.options ? { ...p.options } : undefined,
    parameterSchemas: p.parameterSchemas ? { ...p.parameterSchemas } : undefined,
    defaultRefMediaCount: p.defaultRefMediaCount,
  }));
  const custom = loadCustomExecutionPresets();
  return [...fromMods, ...custom, DEFAULT_EXECUTION_PRESET];
}

/** 按当前节点所属模组解析真实可用执行配置文件（本模组 profiles 优先 → 自定义克隆配置 → 通用 default） */
export function resolveExecutionProfilesForNode(
  nodeModId: string,
  enabledProfiles: ModExecutionProfile[] = [],
): ExecutionModelPreset[] {
  const modSpecific = enabledProfiles
    .filter((p) => p.modId.toLowerCase() === nodeModId.toLowerCase())
    .map<ExecutionModelPreset>((p) => ({
      id: p.id,
      modId: p.modId,
      name: p.name,
      configFile: p.configFile || `profiles/${p.id}.json`,
      providerId: p.providerId,
      category: p.category || 'general',
      status: p.status || 'ready',
      description: p.description || '',
      estimatedRuntimeSec: p.estimatedRuntimeSec,
      timeoutMs: p.timeoutMs,
      inputLimits: p.inputLimits ? { ...p.inputLimits } : undefined,
      parameters: { ...(p.parameters ?? {}) },
      options: p.options ? { ...p.options } : undefined,
      parameterSchemas: p.parameterSchemas ? { ...p.parameterSchemas } : undefined,
      defaultRefMediaCount: p.defaultRefMediaCount,
    }));

  const custom = loadCustomExecutionPresets().filter(
    (p) => !p.modId || p.modId === 'core' || p.modId.toLowerCase() === nodeModId.toLowerCase(),
  );

  // 若该模组声明了自己的真实配置文件，将其排在最前，同时保留自定义克隆与 default 回退
  return [...modSpecific, ...custom, DEFAULT_EXECUTION_PRESET];
}

/** 解析执行节点当前应选中的配置文件 ID（无硬编码假模型） */
export function resolveDefaultProfileIdForNode(
  node: CanvasNodeIR,
  resolvedProfiles: ExecutionModelPreset[],
  allMods: ModManifest[] = [],
): string {
  const existing = node.execution?.modelPresetId;
  if (existing && resolvedProfiles.some((p) => p.id === existing)) {
    // 若当前仍为 default 但所属模组声明了真实 profiles，优先引导到模组默认配置
    if (existing !== 'default') return existing;
  }

  const ownerMod = allMods.find((m) => m.modId.toLowerCase() === node.modId.toLowerCase());
  if (
    ownerMod?.defaultProfileId &&
    resolvedProfiles.some((p) => p.id === ownerMod.defaultProfileId)
  ) {
    return ownerMod.defaultProfileId;
  }

  const firstModProfile = resolvedProfiles.find(
    (p) => p.modId && p.modId.toLowerCase() === node.modId.toLowerCase() && p.id !== 'default',
  );
  if (firstModProfile) return firstModProfile.id;

  return existing && resolvedProfiles.some((p) => p.id === existing) ? existing : 'default';
}

/** 依据模组配置文件的 timeoutMs 或预计耗时推荐合理的超时上限（ms；0 表示不限时） */
export function computeRecommendedTimeoutMs(
  profile: ExecutionModelPreset | undefined,
  fallbackTimeoutMs = 30000,
): number {
  if (!profile) return fallbackTimeoutMs;
  if (typeof profile.timeoutMs === 'number' && profile.timeoutMs >= 0) {
    return profile.timeoutMs;
  }
  if (typeof profile.estimatedRuntimeSec === 'number' && profile.estimatedRuntimeSec > 0) {
    return Math.min(7_200_000, Math.max(60_000, profile.estimatedRuntimeSec * 2000));
  }
  return fallbackTimeoutMs;
}

export function saveCustomExecutionPreset(
  preset: ExecutionModelPreset,
  enabledProfiles: ModExecutionProfile[] = [],
): ExecutionModelPreset[] {
  const existing = loadCustomExecutionPresets();
  const nextCustom = [
    ...existing.filter((p) => p.id !== preset.id),
    {
      ...preset,
      category: 'custom',
      configFile: preset.configFile || `configs/custom_${preset.id}.json`,
    },
  ];
  try {
    if (typeof window !== 'undefined') {
      window.localStorage.setItem(CUSTOM_PRESETS_KEY, JSON.stringify(nextCustom));
    }
  } catch {
    // ignore
  }
  return resolveExecutionProfilesForNode(preset.modId ?? 'core', enabledProfiles);
}

/** 根据所选配置文件生成自由用途的参考媒体槽位（不强行限定每张图的用途） */
export function buildFlexibleMediaSlots(count: number): NodeSlotIR[] {
  const safeCount = Math.max(1, Math.min(6, count));
  const slots: NodeSlotIR[] = [];
  for (let i = 1; i <= safeCount; i++) {
    slots.push({
      slotId: `ref_media_${i}`,
      name: `参考媒体 ${i}`,
      dataType: 'Image',
      allowInput: true,
      allowOutput: false,
      acceptTypes: ['image', 'video'],
      preferredEdgeSemantic: 'normal',
    });
  }
  slots.push({
    slotId: 'prompt_text',
    name: '提示词',
    dataType: 'String',
    allowInput: true,
    allowOutput: false,
    acceptTypes: ['text'],
    preferredEdgeSemantic: 'normal',
  });
  return slots;
}
