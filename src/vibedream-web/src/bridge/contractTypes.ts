export type NodePrimitiveKind =
  | 'textContainer'
  | 'fileContainer'
  | 'executionContainer'
  | 'moduleContainer'
  | 'behaviorContainer'
  | 'humanGateContainer'
  | 'groupContainer'
  | 'checklistContainer'
  | 'canvasPortalContainer';

export type FileMediaSubKind = 'generic' | 'text' | 'image' | 'video' | 'audio' | 'code' | 'folder';
export type PortDirection = 'none' | 'inputOnly' | 'outputOnly' | 'inputOutput';
export type EdgeSemanticKind =
  | 'normal'
  | 'typeAssociation'
  | 'stateTransition'
  | 'reference'
  | 'bidirectional';
export type EdgeBranchKind = 'default' | 'trueBranch' | 'falseBranch';
export type ModuleViewMode = 'asClassShowMembers' | 'asModuleShowClasses';
export type BTControlKind =
  | 'sequence'
  | 'selector'
  | 'reactiveSequence'
  | 'reactiveSelector'
  | 'parallel'
  | 'inverter'
  | 'succeeder'
  | 'failer'
  | 'repeater'
  | 'cooldown'
  | 'timeout'
  | 'condition'
  | 'action'
  | 'subTree'
  | 'state';
export type BTParallelPolicy = 'requireAll' | 'requireOne';
export type BTExecutionState = 'inactive' | 'running' | 'success' | 'failure' | 'aborted';
export type ExecutionScriptKind = 'powerShell' | 'batch' | 'python' | 'dotNet' | 'modDriver';
export type FlowParadigmKind = 'none' | 'pipelineDag' | 'behaviorTree';

export interface NodeSlotIR {
  slotId: string;
  name: string;
  dataType: string;
  valuePreview?: string;
  configIrPath?: string;
  widget?: string;
  displayLabel?: string;
  description?: string;
  tags?: Record<string, string>;
  allowInput: boolean;
  allowOutput: boolean;
  acceptTypes: string[];
  preferredEdgeSemantic: EdgeSemanticKind;
}

export interface TailReceiptIR {
  elapsedSec?: number;
  resolution?: string;
  frames?: number;
  peakVramMb?: number;
  wddmSharedMb?: number;
  peakTempC?: number;
  vramCleaned?: boolean;
  providerId?: string;
  jobId?: string;
  cloudCost?: number;
  remainingQuota?: number;
  quotaCurrency?: string;
  quotaNote?: string;
}

export interface TailOutputItemIR {
  outputId: string;
  label: string;
  outputKind: string;
  fileRelativePath?: string;
  mimeType?: string;
  textPreview?: string;
  compareLeftPath?: string;
  compareRightPath?: string;
  heatmapPath?: string;
  sheetMetaPath?: string;
}

export interface TailAttachmentIR {
  tailId: string;
  title: string;
  outputKind: string;
  textPreview?: string;
  fileRelativePath?: string;
  mimeType?: string;
  compareLeftPath?: string;
  compareRightPath?: string;
  heatmapPath?: string;
  sheetMetaPath?: string;
  exitCode: number;
  updatedAtMs: number;
  receipt?: TailReceiptIR;
  outputs?: TailOutputItemIR[];
  activeOutputIndex?: number;
}

export interface ExecutionSpecIR {
  scriptKind: ExecutionScriptKind;
  scriptContent: string;
  scriptFilePath?: string;
  modelPresetId?: string;
  configProfileName?: string;
  promptText?: string;
  parameters?: Record<string, string>;
  timeoutMs: number;
  lastStdout: string;
  lastStderr: string;
  lastExitCode: number;
}

export interface BehaviorSpecIR {
  controlKind: BTControlKind;
  intentExpression: string;
  blackboardKey: string;
  compareOp: string;
  compareValue: string;
  writeBlackboardKey?: string;
  writeBlackboardValue?: string;
  opName?: string;
  subTreeId?: string;
  parallelSuccessPolicy?: BTParallelPolicy;
  parallelFailPolicy?: BTParallelPolicy;
  repeatCount?: number;
  maxStepsPerTick?: number;
  durationSec?: number;
  aiCompletedGuardCode?: string;
}

export interface HumanGateSpecIR {
  gateMode: 'pause_for_human' | 'auto_pass' | 'checklist_only' | string;
  approvalStatus: 'pending' | 'approved' | 'rejected' | string;
  humanFeedback: string;
  writeBlackboardKey: string;
  promptSummary: string;
}

export interface GroupSpecIR {
  fillColor: string;
  stageTag: string;
  collapsed: boolean;
}

export interface ChecklistItemIR {
  id: string;
  text: string;
  status: 'todo' | 'verified_live' | 'simulated_only' | 'unverified' | 'failed' | string;
  note: string;
}

export interface CanvasNodeIR {
  nodeId: string;
  modId: string;
  prototypeId: string;
  primitiveKind: NodePrimitiveKind;
  fileSubKind: FileMediaSubKind;
  flowMode: FlowParadigmKind;
  portDirection: PortDirection;
  title: string;
  summary: string;
  textContent: string;
  x: number;
  y: number;
  width: number;
  height: number;
  borderColor: string;
  accentColor: string;
  fontSize: number;
  filePath?: string;
  sourceFileHash?: string;
  isFileDirty: boolean;
  folderFileCount?: number;
  folderEntriesPreview?: string[];
  contentSliceAnchor?: string;
  sourceRef?: string;
  isExpanded: boolean;
  moduleViewMode: ModuleViewMode;
  configIrFilePath?: string;
  slots: NodeSlotIR[];
  execution?: ExecutionSpecIR;
  tailAttachment?: TailAttachmentIR;
  tailHistory?: TailAttachmentIR[];
  activeTailIndex?: number;
  behavior?: BehaviorSpecIR;
  humanGate?: HumanGateSpecIR;
  group?: GroupSpecIR;
  checklist?: ChecklistItemIR[];
  targetCanvasId?: string;
  executionState: BTExecutionState;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface CanvasEdgeIR {
  edgeId: string;
  sourceNodeId: string;
  sourceSlotId?: string;
  targetNodeId: string;
  targetSlotId?: string;
  semanticKind: EdgeSemanticKind;
  branchKind: EdgeBranchKind;
  label: string;
}

export interface GraphViewportIR {
  x: number;
  y: number;
  zoom: number;
}

export interface CanvasGraphIR {
  schemaVersion: number;
  graphId: string;
  viewport: GraphViewportIR;
  nodes: CanvasNodeIR[];
  edges: CanvasEdgeIR[];
  blackboard: Record<string, string>;
}

export interface ModSlotPrototype {
  slotId: string;
  name: string;
  direction: string;
  dataType: string;
  acceptTypes: string[];
  edgeSemantic: EdgeSemanticKind;
  defaultValue?: string;
  widget?: string;
  tags?: Record<string, string>;
}

export interface NodePrototypeManifest {
  prototypeId: string;
  modId: string;
  displayName: string;
  description: string;
  category: string;
  extends: NodePrimitiveKind;
  flowMode: FlowParadigmKind;
  portDirection: PortDirection;
  accentColor: string;
  allowTailAttachment: boolean;
  expandable: boolean;
  autoMatchExtensions: string[];
  slots: ModSlotPrototype[];
  scriptKind: ExecutionScriptKind;
  scriptRelativePath?: string;
  inlineScript?: string;
  timeoutMs?: number;
  defaultProfileId?: string;
  defaultBehaviorKind?: BTControlKind;
}

export interface ModSettingField {
  key: string;
  label: string;
  fieldType: 'string' | 'file' | 'dir' | 'url' | 'secret' | 'number' | 'boolean' | string;
  defaultValue: string;
  description: string;
  envVar?: string;
  placeholder?: string;
}

export interface ModParameterSchema {
  label: string;
  controlType: 'select' | 'boolean' | 'range' | 'chips' | 'number' | 'string' | string;
  options?: string[];
  optionLabels?: Record<string, string>;
  min?: number;
  max?: number;
  step?: number;
  unit?: string;
  description?: string;
}

export interface ModExecutionProfile {
  id: string;
  modId: string;
  name: string;
  configFile: string;
  providerId?: string;
  category: string;
  status?: string;
  description: string;
  estimatedRuntimeSec?: number;
  defaultRefMediaCount?: number;
  timeoutMs?: number;
  inputLimits?: Record<string, number>;
  parameters: Record<string, string>;
  options?: Record<string, string[]>;
  parameterSchemas?: Record<string, ModParameterSchema>;
}

export interface ExecutionProgressEvent {
  nodeId: string;
  percent: number;
  stage: string;
  step?: number;
  totalSteps?: number;
  message: string;
  jobId?: string;
  vramUsedMb?: number;
  vramTotalMb?: number;
  wddmSharedMb?: number;
  powerW?: number;
  tempC?: number;
  spillWarning?: boolean;
  spillReason?: string;
  updatedAtMs: number;
}

export interface ModLoadIssue {
  path: string;
  kind: string;
  message: string;
  timestampMs: number;
}

export interface ModManifest {
  modId: string;
  name: string;
  version: string;
  author: string;
  description: string;
  isCore: boolean;
  sourceScope?: 'core' | 'builtin' | 'user' | string;
  rootDirectory: string;
  fileSizeBytes?: number;
  lastModifiedAtMs?: number;
  tags: string[];
  dependencies?: string[];
  conflictsWith?: string[];
  defaultProfileId?: string;
  settingsSchema?: ModSettingField[];
  profiles?: ModExecutionProfile[];
  nodes: NodePrototypeManifest[];
}

export interface TemplatePackManifest {
  templateId: string;
  name: string;
  description: string;
  category: string;
  ownerModId?: string;
  ownerModName?: string;
  tags?: string[];
  requiredMods: string[];
  seedNodes: Array<{
    refKey: string;
    prototypeId: string;
    title: string;
    x: number;
    y: number;
    textContent?: string;
  }>;
  seedEdges: Array<{
    sourceRefKey: string;
    targetRefKey: string;
    semanticKind: EdgeSemanticKind;
    branchKind: EdgeBranchKind;
    label?: string;
  }>;
}

export interface CanvasPageEntry {
  canvasId: string;
  title: string;
  relativePath: string;
  createdAtMs: number;
  updatedAtMs: number;
  children?: CanvasPageEntry[];
}

export interface VibeProjectManifest {
  schemaVersion: number;
  projectId: string;
  title: string;
  description: string;
  templateId: string;
  enabledMods: string[];
  allowedReadOnlyRoots?: string[];
  activeCanvasId?: string;
  canvases?: CanvasPageEntry[];
  createdAtMs: number;
  updatedAtMs: number;
}

export interface RecentProjectEntry {
  projectId: string;
  title: string;
  rootDir: string;
  projectFilePath?: string;
  templateId: string;
  pinned: boolean;
  nodeCount: number;
  canvasCount?: number;
  enabledModCount: number;
  lastOpenedAtMs: number;
}

export interface WorkspacePayload {
  rootDir: string;
  projectFilePath?: string;
  activeCanvasId?: string;
  manifest: VibeProjectManifest;
  graph: CanvasGraphIR;
  enabledPrototypes: NodePrototypeManifest[];
  enabledProfiles?: ModExecutionProfile[];
  recentProjects: RecentProjectEntry[];
}

export type ThemeAppearance = 'dark' | 'light' | 'sepia' | 'eyecare';

export interface DesktopSettingsModel {
  closeToTray: boolean;
  theme: ThemeAppearance;
  ribbonMode: 'classic' | 'compact';
  lastOpenedWorkspaceDir?: string;
  recentProjects: RecentProjectEntry[];
}

export interface AppInitPayload {
  dataRootDir: string;
  defaultDataRootDir?: string;
  defaultWorkspacesDir?: string;
  settings: DesktopSettingsModel;
  mods: ModManifest[];
  templates: TemplatePackManifest[];
  modLoadIssues?: ModLoadIssue[];
  workspace: WorkspacePayload | null;
}

export interface BehaviorTraceStep {
  nodeId: string;
  title: string;
  controlKind: BTControlKind;
  resultState: BTExecutionState;
  takenBranch: EdgeBranchKind;
  detail: string;
}
