import type { ModManifest, NodePrototypeManifest } from '@/bridge/contractTypes';

export interface BehaviorSubGroup {
  id: 'composite' | 'decorator' | 'leaf';
  label: string;
  accent: string;
  items: NodePrototypeManifest[];
}

export interface ModCategorySubGroup {
  category: string;
  items: NodePrototypeManifest[];
}

export interface ModMenuGroup {
  modId: string;
  modName: string;
  items: NodePrototypeManifest[];
  categories: ModCategorySubGroup[];
}

export interface NodeCatalogTree {
  baseDirect: NodePrototypeManifest[];
  fileProtos: NodePrototypeManifest[];
  workflowProtos: NodePrototypeManifest[];
  behaviorGroups: BehaviorSubGroup[];
  modGroups: ModMenuGroup[];
}

const WORKFLOW_UTILITY_EXTENDS = new Set([
  'humanGateContainer',
  'groupContainer',
  'checklistContainer',
  'canvasPortalContainer',
]);

const COMPOSITE_KINDS = new Set([
  'sequence',
  'selector',
  'reactiveSequence',
  'reactiveSelector',
  'parallel',
]);
const DECORATOR_KINDS = new Set([
  'inverter',
  'succeeder',
  'failer',
  'repeater',
  'cooldown',
  'timeout',
]);

/**
 * 统一的二/三级节点目录树构建器：
 * 同时驱动「画布右键添加菜单」与「顶部 Ribbon 节点页签」的二/三级级联选择。
 */
export function buildNodeCatalogTree(
  enabledPrototypes: NodePrototypeManifest[],
  allMods: ModManifest[] = [],
): NodeCatalogTree {
  const modNameMap = new Map(allMods.map((m) => [m.modId, m.name]));

  const baseDirect: NodePrototypeManifest[] = [];
  const fileProtos: NodePrototypeManifest[] = [];
  const workflowProtos: NodePrototypeManifest[] = [];
  const composites: NodePrototypeManifest[] = [];
  const decorators: NodePrototypeManifest[] = [];
  const leaves: NodePrototypeManifest[] = [];
  const modMap = new Map<string, NodePrototypeManifest[]>();

  const hasExplicitBtCondition = enabledPrototypes.some(
    (p) => p.prototypeId === 'core.bt.condition',
  );

  for (const proto of enabledPrototypes) {
    // 隐藏仅作旧存档兼容的 core.behavior，避免菜单重复出现两个条件节点
    if (proto.prototypeId === 'core.behavior' && hasExplicitBtCondition) {
      continue;
    }

    if (proto.modId !== 'core') {
      const list = modMap.get(proto.modId) ?? [];
      list.push(proto);
      modMap.set(proto.modId, list);
      continue;
    }

    if (proto.extends === 'fileContainer') {
      fileProtos.push(proto);
      continue;
    }

    if (WORKFLOW_UTILITY_EXTENDS.has(proto.extends)) {
      workflowProtos.push(proto);
      continue;
    }

    if (proto.extends === 'behaviorContainer') {
      const kind = proto.defaultBehaviorKind ?? 'condition';
      if (COMPOSITE_KINDS.has(kind) || proto.category.includes('组合')) {
        composites.push(proto);
      } else if (DECORATOR_KINDS.has(kind) || proto.category.includes('修饰')) {
        decorators.push(proto);
      } else {
        leaves.push(proto);
      }
      continue;
    }

    baseDirect.push(proto);
  }

  const allBehaviorGroups: BehaviorSubGroup[] = [
    { id: 'composite', label: '组合节点', accent: '#38BDF8', items: composites },
    { id: 'decorator', label: '修饰节点', accent: '#FB923C', items: decorators },
    { id: 'leaf', label: '叶子节点', accent: '#FACC15', items: leaves },
  ];
  const behaviorGroups = allBehaviorGroups.filter((g) => g.items.length > 0);

  const modGroups: ModMenuGroup[] = Array.from(modMap.entries()).map(([modId, items]) => {
    const catMap = new Map<string, NodePrototypeManifest[]>();
    for (const item of items) {
      const cat = item.category?.trim() || '默认节点';
      const bucket = catMap.get(cat) ?? [];
      bucket.push(item);
      catMap.set(cat, bucket);
    }
    const categories: ModCategorySubGroup[] = Array.from(catMap.entries()).map(
      ([category, catItems]) => ({
        category,
        items: catItems,
      }),
    );
    return {
      modId,
      modName: modNameMap.get(modId) ?? modId,
      items,
      categories,
    };
  });

  return {
    baseDirect,
    fileProtos,
    workflowProtos,
    behaviorGroups,
    modGroups,
  };
}
