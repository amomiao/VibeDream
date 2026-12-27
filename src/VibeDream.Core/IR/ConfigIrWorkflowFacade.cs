using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ConfigIR.Core;
using ConfigIR.Helpr;
using VibeDream.Core.Helpers;
using VibeDream.Core.Workspace;

namespace VibeDream.Core.IR;

/// <summary>
/// 原生 ConfigIR 工作流一级门面：将 ConfigTool 的扫描、聚合(Giant IR)、模板提炼(.irt/Example)、
/// 取值规则校验(value-rules)、显式默认值实例化、候选重解析安全回写与模块节点物化统一封装。
/// 严格遵循「事实 / 观察 / 默认值 / 约束」分层原则，绝不自动将观察样例升级为封闭白名单。
/// </summary>
public static class ConfigIrWorkflowFacade {
    private static readonly Regex HexColorRegex = new(@"^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase) {
        ".git", ".vs", "bin", "obj", "node_modules", ".runtime", "__pycache__"
    };

    private static readonly HashSet<string> SupportedExts = new(StringComparer.OrdinalIgnoreCase) {
        ".toml", ".json", ".ini", ".cfg", ".ir", ".irt"
    };

    public sealed class ScanFileEntry {
        public string RelativePath { get; set; } = string.Empty;
        public string AbsolutePath { get; set; } = string.Empty;
        public string SchemaGroup { get; set; } = string.Empty;
        public string PathPatternGroup { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public bool ParseOk { get; set; }
        public string Error { get; set; } = string.Empty;
        public int TopLevelFieldCount { get; set; }
        public int ExpandableItemCount { get; set; }
        public string ExpandArrayKey { get; set; } = string.Empty;
    }

    public sealed class ScanResult {
        public string RootDir { get; set; } = string.Empty;
        public int TotalFiles { get; set; }
        public int ValidFiles { get; set; }
        public int FailedFiles { get; set; }
        public long ElapsedMs { get; set; }
        public List<ScanFileEntry> Files { get; set; } = new();
        public Dictionary<string, int> GroupCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> PathPatternCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class AggregateGroupReport {
        public string GroupName { get; set; } = string.Empty;
        public int SourceDocumentCount { get; set; }
        public int ExpandedInstanceCount { get; set; }
        public int SampledInstanceCount { get; set; }
        public int TotalFieldCount { get; set; }
        public int TypeConflictCount { get; set; }
        public long ElapsedMs { get; set; }
        public bool Materialized { get; set; }
        public string GiantIrPath { get; set; } = string.Empty;
        public string PatchPath { get; set; } = string.Empty;
        public List<string> ConflictFields { get; set; } = new();
        public List<string> SourceFiles { get; set; } = new();
        public List<FieldSummaryItem> Fields { get; set; } = new();
    }

    public sealed class FieldSummaryItem {
        public string FieldKey { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public int PresenceCount { get; set; }
        public int MissingCount { get; set; }
        public bool HasTypeConflict { get; set; }
        public List<string> ObservedTypes { get; set; } = new();
        public List<string> SampleValues { get; set; } = new();
    }

    public sealed class AggregateResult {
        public string BaseDir { get; set; } = string.Empty;
        public string ArrayPolicy { get; set; } = "auto_expand_items";
        public string ScopeMode { get; set; } = "group_by_schema";
        public int MaxInstancesPerGroup { get; set; }
        public int MaxMaterializeGroups { get; set; } = 12;
        public long ElapsedMs { get; set; }
        public bool HasAnyTypeConflict { get; set; }
        public int TotalConflictCount { get; set; }
        public string CombinedPatchPath { get; set; } = string.Empty;
        public List<AggregateGroupReport> Groups { get; set; } = new();
        public List<string> SkippedFiles { get; set; } = new();
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class ExtractTemplateResult {
        public string ClassName { get; set; } = string.Empty;
        public string TemplateIrtPath { get; set; } = string.Empty;
        public string ExampleIrPath { get; set; } = string.Empty;
        public string PatchPath { get; set; } = string.Empty;
        public bool RefreshedExisting { get; set; }
        public int RemovedLineCount { get; set; }
        public bool HasLineWarning { get; set; }
        public int FieldCount { get; set; }
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class ValidateResult {
        public string IrPath { get; set; } = string.Empty;
        public bool IsValid { get; set; }
        public int CheckedCount { get; set; }
        public int ViolationCount { get; set; }
        public List<string> Violations { get; set; } = new();
        public string UpdatedIrPath { get; set; } = string.Empty;
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class InstantiateResult {
        public string TemplatePath { get; set; } = string.Empty;
        public string InstanceIrPath { get; set; } = string.Empty;
        public string PatchPath { get; set; } = string.Empty;
        public int IncludedTopFields { get; set; }
        public int OmittedUnsetFields { get; set; }
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class WriteBackResult {
        public string IrPath { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public string OutputPath { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
        public bool PreviewOnly { get; set; }
        public int ByteCount { get; set; }
        public string Error { get; set; } = string.Empty;
        public string TextPreview { get; set; } = string.Empty;
        public string MarkdownReport { get; set; } = string.Empty;
    }

    public sealed class GlossaryEntry {
        public string Label { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    public sealed class I18nCatalogItem {
        public string NodeId { get; set; } = string.Empty;
        public string ModuleTitle { get; set; } = string.Empty;
        public string FieldKey { get; set; } = string.Empty;
        public string DataType { get; set; } = string.Empty;
        public string DisplayLabel { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Status { get; set; } = "untranslated";
    }

    public sealed class AnchorDiffResult {
        public string TemplatePath { get; set; } = string.Empty;
        public string GiantIrPath { get; set; } = string.Empty;
        public List<string> SharedKeys { get; set; } = new();
        public List<string> TemplateOnlyKeys { get; set; } = new();
        public List<string> RealOnlyKeys { get; set; } = new();
        public List<string> ConflictKeys { get; set; } = new();
        public string MarkdownReport { get; set; } = string.Empty;
    }

    private static readonly Dictionary<string, string> BuiltInStemZh = new(StringComparer.OrdinalIgnoreCase) {
        ["id"] = "标识", ["name"] = "名称", ["display"] = "显示", ["native"] = "原生",
        ["title"] = "标题", ["desc"] = "说明", ["description"] = "描述", ["comment"] = "注释",
        ["type"] = "类型", ["kind"] = "种类", ["category"] = "分类", ["tag"] = "标签", ["tags"] = "标签集",
        ["max"] = "最大", ["min"] = "最小", ["count"] = "数量", ["limit"] = "上限", ["size"] = "尺寸",
        ["width"] = "宽", ["height"] = "高", ["depth"] = "深", ["length"] = "长",
        ["distance"] = "距离", ["range"] = "射程/范围", ["radius"] = "半径", ["speed"] = "速度",
        ["hp"] = "生命", ["mp"] = "法力", ["atk"] = "攻击", ["def"] = "防御", ["dmg"] = "伤害",
        ["cost"] = "消耗", ["costs"] = "消耗", ["price"] = "价格", ["value"] = "数值", ["weight"] = "权重",
        ["priority"] = "优先级", ["level"] = "等级", ["tier"] = "阶位", ["slot"] = "槽位",
        ["is"] = "是否", ["can"] = "允许", ["has"] = "包含", ["enable"] = "启用", ["enabled"] = "启用",
        ["default"] = "默认", ["initial"] = "初始", ["required"] = "所需", ["starting"] = "起始",
        ["building"] = "建筑", ["buildings"] = "建筑群", ["village"] = "村庄", ["villager"] = "村民",
        ["culture"] = "文化", ["faction"] = "阵营", ["reputation"] = "声望", ["shop"] = "商店",
        ["male"] = "男性", ["female"] = "女性", ["model"] = "模型", ["icon"] = "图标",
        ["texture"] = "贴图", ["color"] = "颜色", ["colours"] = "配色", ["orientation"] = "朝向",
        ["fixed"] = "固定", ["parent"] = "父级", ["sub"] = "子级", ["border"] = "边界",
        ["town"] = "城镇", ["hall"] = "市政厅", ["wall"] = "城墙", ["segment"] = "墙段",
        ["gift"] = "赠礼", ["area"] = "区域", ["clear"] = "清理", ["before"] = "前", ["after"] = "后",
        ["close"] = "靠近", ["far"] = "远离", ["to"] = "", ["from"] = "", ["move"] = "移动",
        ["in"] = "入住", ["out"] = "迁出", ["goods"] = "货物", ["items"] = "物品", ["held"] = "手持",
        ["target"] = "目标", ["goal"] = "目标", ["goals"] = "目标集", ["pos"] = "位置", ["position"] = "坐标",
        ["cooldown"] = "冷却", ["duration"] = "时长", ["delay"] = "延迟", ["rate"] = "速率",
        ["stock"] = "库存", ["inventory"] = "背包", ["merchant"] = "商人", ["foreign"] = "外来",
        ["selling"] = "出售", ["buying"] = "收购", ["overrides"] = "覆写", ["variant"] = "变体",
        ["variants"] = "变体集", ["ground"] = "地面", ["footprint"] = "占地", ["build"] = "建造",
        ["work"] = "工作", ["amount"] = "总量", ["random"] = "随机", ["brick"] = "砖块",
        ["skip"] = "跳过", ["converter"] = "转换器", ["schema"] = "结构", ["version"] = "版本",
        ["abstract"] = "抽象", ["extends"] = "继承", ["food"] = "食物", ["growth"] = "成长",
        ["conception"] = "生育", ["quest"] = "任务", ["quests"] = "任务集", ["lang"] = "语言",
        ["sound"] = "音效", ["anim"] = "动画", ["tech"] = "科技", ["prerequisites"] = "前置",
        ["nodes"] = "节点", ["edges"] = "连线", ["entries"] = "条目"
    };

    private static readonly Regex NoisePathRegex = new(
        @"(^|/)(languages|locales|i18n|_docs|_reference|_templates)(/|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CommentKeyRegex = new(
        @"^_($|comment|.*_(note|notes|default|defaults|options|hint|hints|doc|todo))$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary> 根据复合后缀推导配置 Schema 分组名（如 core_buildings.building.s.toml → building） </summary>
    public static string InferSchemaGroup(string fileName) {
        string lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".s.toml", StringComparison.Ordinal)) {
            string stem = lower[..^".s.toml".Length];
            int dot = stem.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < stem.Length) return stem[(dot + 1)..];
        }

        string ext = Path.GetExtension(lower);
        if (!string.IsNullOrEmpty(ext)) {
            string stem = lower[..^ext.Length];
            int dot = stem.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < stem.Length) return stem[(dot + 1)..];
            return ext.TrimStart('.');
        }

        return "unknown";
    }

    /// <summary>
    /// 领域无关的路径模式自动聚类（适合大规模纯 JSON 目录，如 cultures/norman/buildings/*.json → cultures/*/buildings）。
    /// </summary>
    public static Dictionary<string, string> InferPathPatternGroups(IReadOnlyList<string> relativePaths) {
        Dictionary<string, HashSet<string>> secondDirsByTop = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, HashSet<string>> dirsForLeafByTop = new(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in relativePaths) {
            string norm = raw.Replace('\\', '/').Trim('/');
            string[] parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3) {
                if (!secondDirsByTop.TryGetValue(parts[0], out HashSet<string>? set)) {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    secondDirsByTop[parts[0]] = set;
                }
                set.Add(parts[1]);

                if (parts.Length == 3) {
                    string leafKey = $"{parts[0]}|{parts[2]}";
                    if (!dirsForLeafByTop.TryGetValue(leafKey, out HashSet<string>? lset)) {
                        lset = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        dirsForLeafByTop[leafKey] = lset;
                    }
                    lset.Add(parts[1]);
                }
            }
        }

        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in relativePaths) {
            string norm = raw.Replace('\\', '/').Trim('/');
            string[] parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string group;
            if (parts.Length <= 1) {
                group = InferSchemaGroup(parts.Length == 1 ? parts[0] : raw);
            }
            else if (parts.Length == 2) {
                group = parts[0];
            }
            else if (secondDirsByTop.TryGetValue(parts[0], out HashSet<string>? subSet) && subSet.Count >= 2) {
                if (parts.Length == 3) {
                    string leafKey = $"{parts[0]}|{parts[2]}";
                    bool sharedLeaf = dirsForLeafByTop.TryGetValue(leafKey, out HashSet<string>? lset) && lset.Count >= 2;
                    group = sharedLeaf ? $"{parts[0]}/*/{parts[2]}" : $"{parts[0]}/*";
                }
                else {
                    group = $"{parts[0]}/*/{parts[2]}";
                }
            }
            else {
                group = $"{parts[0]}/{parts[1]}";
            }

            map[raw] = group;
        }

        return map;
    }

    /// <summary> 扫描目录并返回文件分类索引、路径模式聚类、可解析性诊断与 Markdown 汇总报告 </summary>
    public static ScanResult ScanDirectory(string rootDir, string fileKindFilter = "all", bool recursive = true) {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        string fullRoot = Path.GetFullPath(rootDir);
        if (!Directory.Exists(fullRoot)) {
            throw new DirectoryNotFoundException($"配置目录不存在: {fullRoot}");
        }

        string filter = (fileKindFilter ?? "all").Trim().ToLowerInvariant();
        List<string> discovered = new();
        CollectCandidateFiles(fullRoot, recursive, filter, discovered);
        discovered.Sort(StringComparer.OrdinalIgnoreCase);

        List<string> relPaths = discovered.Select(abs => Path.GetRelativePath(fullRoot, abs).Replace('\\', '/')).ToList();
        Dictionary<string, string> patternMap = InferPathPatternGroups(relPaths);

        ScanResult result = new() { RootDir = fullRoot };
        for (int i = 0; i < discovered.Count; i++) {
            string abs = discovered[i];
            string rel = relPaths[i];
            string ext = Path.GetExtension(abs).ToLowerInvariant();
            string group = InferSchemaGroup(Path.GetFileName(abs));
            string patternGroup = patternMap.TryGetValue(rel, out string? pg) ? pg : group;
            long size = 0;
            try { size = new FileInfo(abs).Length; } catch { }

            ScanFileEntry entry = new() {
                RelativePath = rel,
                AbsolutePath = abs,
                SchemaGroup = group,
                PathPatternGroup = patternGroup,
                Extension = ext,
                SizeBytes = size
            };

            if (ConfigIRModuleBridge.TryParseFromFile(abs, out ConfigIR.IR? parsed, out string err) && parsed?.Root != null) {
                entry.ParseOk = true;
                entry.TopLevelFieldCount = parsed.Root.Children?.Length ?? 0;
                (string? arrKey, int arrCount) = DetectExpandableArray(parsed.Root);
                if (!string.IsNullOrEmpty(arrKey)) {
                    entry.ExpandArrayKey = arrKey;
                    entry.ExpandableItemCount = arrCount;
                }
                result.ValidFiles++;
            }
            else {
                entry.ParseOk = false;
                entry.Error = err;
                result.FailedFiles++;
            }

            result.Files.Add(entry);
            result.GroupCounts[group] = result.GroupCounts.TryGetValue(group, out int c) ? c + 1 : 1;
            result.PathPatternCounts[patternGroup] = result.PathPatternCounts.TryGetValue(patternGroup, out int pc) ? pc + 1 : 1;
        }

        sw.Stop();
        result.ElapsedMs = sw.ElapsedMilliseconds;
        result.TotalFiles = result.Files.Count;
        result.MarkdownReport = BuildScanMarkdown(result);
        return result;
    }

    /// <summary> 对目录或指定文件集合执行聚合，输出 Giant IR、字段观察报告与可选的配置类画布物化补丁 </summary>
    public static AggregateResult Aggregate(
        string baseDir,
        IReadOnlyList<string> filePaths,
        string outputDir,
        string arrayPolicy = "auto_expand_items",
        string scopeMode = "group_by_schema",
        string? groupFilter = null,
        bool materialize = true,
        bool expandNestedObjects = true,
        int maxInstancesPerGroup = 0,
        int maxMaterializeGroups = 12,
        string excludeNoiseMode = "i18n_and_meta",
        bool ignoreCommentKeys = true,
        int mapCollapseThreshold = 24,
        IReadOnlyDictionary<string, GlossaryEntry>? glossary = null) {
        System.Diagnostics.Stopwatch totalSw = System.Diagnostics.Stopwatch.StartNew();
        string fullBase = Path.GetFullPath(baseDir);
        string fullOut = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(fullOut);

        string normPolicy = string.Equals(arrayPolicy, "positional", StringComparison.OrdinalIgnoreCase)
            ? "positional"
            : "auto_expand_items";
        string normScope = scopeMode.ToLowerInvariant() switch {
            "merge_all" => "merge_all",
            "group_by_path_pattern" => "group_by_path_pattern",
            _ => "group_by_schema"
        };
        bool filterNoise = !string.Equals(excludeNoiseMode, "none", StringComparison.OrdinalIgnoreCase);

        List<string> orderedAbs = filePaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(Path.GetFullPath).ToList();
        List<string> allRels = orderedAbs.Select(abs =>
            FileHashWatchHelper.IsPathInsideRoot(fullBase, abs)
                ? Path.GetRelativePath(fullBase, abs).Replace('\\', '/')
                : Path.GetFileName(abs)).ToList();
        Dictionary<string, string>? patternMap = normScope == "group_by_path_pattern"
            ? InferPathPatternGroups(allRels)
            : null;

        Dictionary<string, List<(string RelPath, string AbsPath)>> groupedPaths = new(StringComparer.OrdinalIgnoreCase);
        AggregateResult result = new() {
            BaseDir = fullBase,
            ArrayPolicy = normPolicy,
            ScopeMode = normScope,
            MaxInstancesPerGroup = Math.Max(0, maxInstancesPerGroup),
            MaxMaterializeGroups = Math.Max(0, maxMaterializeGroups)
        };

        for (int i = 0; i < orderedAbs.Count; i++) {
            string abs = orderedAbs[i];
            string rel = allRels[i];
            if (!File.Exists(abs)) {
                result.SkippedFiles.Add($"{rel} (文件不存在)");
                continue;
            }

            if (filterNoise && IsNoiseConfigPath(rel)) {
                result.SkippedFiles.Add($"{rel} (已过滤噪音/i18n/元数据目录)");
                continue;
            }

            string groupName = normScope switch {
                "merge_all" => "MergedConfig",
                "group_by_path_pattern" => (patternMap != null && patternMap.TryGetValue(rel, out string? pg) ? pg : InferSchemaGroup(Path.GetFileName(abs))),
                _ => InferSchemaGroup(Path.GetFileName(abs))
            };
            if (!string.IsNullOrWhiteSpace(groupFilter)
                && !string.Equals(groupFilter, "all", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(groupName, groupFilter.Trim(), StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            if (!groupedPaths.TryGetValue(groupName, out List<(string, string)>? bucket)) {
                bucket = new List<(string, string)>();
                groupedPaths[groupName] = bucket;
            }

            bucket.Add((rel, abs));
        }

        List<Dictionary<string, object?>> combinedNodes = new();
        List<Dictionary<string, object?>> combinedEdges = new();
        double groupCursorY = 120;

        // 物化优先级：优先物化实例数量最多、最具代表性的配置类组（受 maxMaterializeGroups 限制避免超大图爆画布）
        HashSet<string> materializeSet = groupedPaths
            .OrderByDescending(k => k.Value.Count)
            .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Take(maxMaterializeGroups > 0 ? maxMaterializeGroups : int.MaxValue)
            .Select(k => k.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, List<(string RelPath, string AbsPath)>> kv in groupedPaths.OrderByDescending(k => k.Value.Count).ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) {
            System.Diagnostics.Stopwatch grpSw = System.Diagnostics.Stopwatch.StartNew();
            string groupName = kv.Key;
            List<IRSource> irSources = new();
            List<string> sourceFileNames = new();

            foreach ((string rel, string abs) in kv.Value) {
                if (maxInstancesPerGroup > 0 && irSources.Count >= maxInstancesPerGroup) {
                    break;
                }

                if (!ConfigIRModuleBridge.TryParseFromFile(abs, out ConfigIR.IR? doc, out string err) || doc?.Root == null) {
                    result.SkippedFiles.Add($"{rel} ({err})");
                    continue;
                }

                sourceFileNames.Add(rel);
                if (normPolicy == "auto_expand_items" && doc.Root != null) {
                    (string? arrKey, int count) = DetectExpandableArray(doc.Root);
                    if (!string.IsNullOrEmpty(arrKey) && count > 0) {
                        ConfigIR.IR.Node arrNode = doc.Root.Children!.First(c => c.Key == arrKey && c.Type == NodeTypeFlag.Array);
                        for (int idx = 0; idx < arrNode.Children!.Length; idx++) {
                            if (maxInstancesPerGroup > 0 && irSources.Count >= maxInstancesPerGroup) break;
                            ConfigIR.IR.Node elem = arrNode.Children[idx];
                            if (elem.Type != NodeTypeFlag.Object) continue;
                            ConfigIR.IR elemIr = ReRootNodeAsIr(elem);
                            irSources.Add(new IRSource($"{rel}#{arrKey}[{idx}]", elemIr));
                        }
                        continue;
                    }
                }

                irSources.Add(new IRSource(rel, doc));
            }

            if (irSources.Count == 0) continue;

            IRAggregationResult agg = IRWorkflowHelper.Aggregate(irSources);
            string safeGroup = FileHashWatchHelper.SanitizeFileName(groupName.Replace("/*/", "_all_").Replace("/", "_").Replace("*", "any"), "schema");
            string giantPath = Path.Combine(fullOut, $"{safeGroup}.giant.ir");
            VibeJsonDefaults.WriteTextAtomic(giantPath, agg.Giant.ToString());

            List<string> conflictFields = agg.Fields.Where(f => f.HasTypeConflict).Select(f => f.FieldKey).ToList();
            List<FieldSummaryItem> fieldSummaries = agg.Fields
                .Where(f => !string.IsNullOrEmpty(f.FieldKey) && f.FieldKey.Count(ch => ch == '/') <= 2)
                .Take(64)
                .Select(f => new FieldSummaryItem {
                    FieldKey = f.FieldKey,
                    Key = f.Key,
                    PresenceCount = f.PresenceCount,
                    MissingCount = f.MissingCount,
                    HasTypeConflict = f.HasTypeConflict,
                    ObservedTypes = f.Values.Select(v => v.Type.ToString()).Distinct(StringComparer.Ordinal).ToList(),
                    SampleValues = f.Values
                        .Select(v => v.HasValue ? (v.Value ?? "null") : "<unset>")
                        .Distinct(StringComparer.Ordinal)
                        .Take(4)
                        .ToList()
                })
                .ToList();

            string patchPath = string.Empty;
            bool shouldMaterialize = materialize && materializeSet.Contains(groupName);
            if (shouldMaterialize) {
                string classTitle = ResolveClassTitle(groupName, glossary);
                string sourceRef = $"config-studio:giant:{safeGroup}";
                (List<Dictionary<string, object?>> nodes, List<Dictionary<string, object?>> edges, double usedHeight) =
                    BuildModuleGraphEntitiesFromIr(
                        agg.Giant,
                        classTitle,
                        sourceRef,
                        stageMode: "giant",
                        expandNestedObjects,
                        originX: 980,
                        originY: groupCursorY,
                        ignoreCommentKeys,
                        mapCollapseThreshold,
                        glossary);

                groupCursorY += Math.Max(260, usedHeight + 60);
                combinedNodes.AddRange(nodes);
                combinedEdges.AddRange(edges);

                patchPath = Path.Combine(fullOut, $"{safeGroup}.giant.patch.json");
                VibeJsonDefaults.WriteTextAtomic(patchPath, VibeJsonDefaults.Serialize(new {
                    autoLayout = true,
                    layoutDirection = "LR",
                    addNodes = nodes,
                    addEdges = edges
                }));
            }

            grpSw.Stop();
            result.Groups.Add(new AggregateGroupReport {
                GroupName = groupName,
                SourceDocumentCount = kv.Value.Count,
                ExpandedInstanceCount = irSources.Count,
                SampledInstanceCount = irSources.Count,
                TotalFieldCount = agg.Fields.Count,
                TypeConflictCount = conflictFields.Count,
                ElapsedMs = grpSw.ElapsedMilliseconds,
                Materialized = shouldMaterialize,
                GiantIrPath = giantPath,
                PatchPath = patchPath,
                ConflictFields = conflictFields,
                SourceFiles = sourceFileNames.Take(20).ToList(),
                Fields = fieldSummaries
            });

            if (conflictFields.Count > 0) {
                result.HasAnyTypeConflict = true;
                result.TotalConflictCount += conflictFields.Count;
            }
        }

        if (materialize && combinedNodes.Count > 0) {
            result.CombinedPatchPath = Path.Combine(fullOut, "aggregate_modules.patch.json");
            VibeJsonDefaults.WriteTextAtomic(result.CombinedPatchPath, VibeJsonDefaults.Serialize(new {
                autoLayout = true,
                layoutDirection = "LR",
                addNodes = combinedNodes,
                addEdges = combinedEdges
            }));
        }

        totalSw.Stop();
        result.ElapsedMs = totalSw.ElapsedMilliseconds;
        result.MarkdownReport = BuildAggregateMarkdown(result);
        return result;
    }

    /// <summary> 从 Giant IR 提炼 .irt 模板与 Example.ir（若提供既有 .irt 则执行 RefreshTemplate 保留人工默认值与规则） </summary>
    public static ExtractTemplateResult ExtractOrRefreshTemplate(
        string giantIrPath,
        string outputDir,
        string? existingIrtPath = null,
        string? className = null,
        bool materialize = true,
        bool expandNestedObjects = true) {
        if (!ConfigIRModuleBridge.TryParseFromFile(giantIrPath, out ConfigIR.IR? giantIr, out string err) || giantIr?.Root == null) {
            throw new InvalidOperationException($"无法解析 Giant IR '{giantIrPath}': {err}");
        }

        string fullOut = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(fullOut);

        string inferredName = !string.IsNullOrWhiteSpace(className)
            ? className.Trim()
            : Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(giantIrPath));
        string safeName = FileHashWatchHelper.SanitizeFileName(inferredName, "ConfigClass");

        // 从 Giant IR 自身构造单源聚合结果以严格复用 IRWorkflowHelper.CreateTemplate 契约
        // 若存在聚合标签声明 typeConflict=true，严格阻断并告知调用方先解决类型冲突
        List<string> conflicts = new();
        CollectTypeConflictsFromGiant(giantIr.Root, conflicts);
        if (conflicts.Count > 0) {
            throw new InvalidOperationException($"存在未解决的类型冲突字段，拒绝生成模板: {string.Join(", ", conflicts.Take(8))}");
        }

        IRAggregationResult synthAgg = IRWorkflowHelper.Aggregate(new[] {
            new IRSource(Path.GetFileName(giantIrPath), giantIr)
        });
        IRTemplateResult tplRes = IRWorkflowHelper.CreateTemplate(synthAgg);

        bool refreshed = false;
        ConfigIR.IR finalTemplate = tplRes.Template;
        if (!string.IsNullOrWhiteSpace(existingIrtPath) && File.Exists(existingIrtPath)) {
            if (ConfigIRModuleBridge.TryParseFromFile(existingIrtPath, out ConfigIR.IR? oldIrt, out string oldErr) && oldIrt != null) {
                finalTemplate = IRWorkflowHelper.RefreshTemplate(oldIrt, tplRes.Template);
                refreshed = true;
            }
            else {
                throw new InvalidOperationException($"无法解析既有模板 '{existingIrtPath}': {oldErr}");
            }
        }

        string irtPath = Path.Combine(fullOut, $"{safeName}.irt");
        string examplePath = Path.Combine(fullOut, $"{safeName}.example.ir");
        VibeJsonDefaults.WriteTextAtomic(irtPath, finalTemplate.ToString());
        VibeJsonDefaults.WriteTextAtomic(examplePath, tplRes.Example.ToString());

        string patchPath = string.Empty;
        if (materialize) {
            string classTitle = ToPascalClassTitle(inferredName);
            string sourceRef = $"config-studio:template:{safeName}";
            (List<Dictionary<string, object?>> nodes, List<Dictionary<string, object?>> edges, _) =
                BuildModuleGraphEntitiesFromIr(
                    finalTemplate,
                    classTitle,
                    sourceRef,
                    stageMode: "template",
                    expandNestedObjects,
                    originX: 980,
                    originY: 480);

            patchPath = Path.Combine(fullOut, $"{safeName}.template.patch.json");
            VibeJsonDefaults.WriteTextAtomic(patchPath, VibeJsonDefaults.Serialize(new {
                addNodes = nodes,
                addEdges = edges
            }));
        }

        int fieldCount = finalTemplate.Root?.Children?.Length ?? 0;
        StringBuilder md = new();
        md.AppendLine($"### 模板提炼完成：{ToPascalClassTitle(inferredName)}");
        md.AppendLine();
        md.AppendLine($"- **模式**: {(refreshed ? "增量刷新（保留已有默认值与规则）" : "新建模板（叶值已清空默认值）")}");
        md.AppendLine($"- **顶层字段数**: {fieldCount}");
        md.AppendLine($"- **精简行数差**: {tplRes.RemovedLineCount}{(tplRes.HasLineWarning ? " ⚠️ 超过 100 行启发式阈值" : string.Empty)}");
        md.AppendLine($"- **模板产物**: `{irtPath}`");
        md.AppendLine($"- **观察快照**: `{examplePath}`");
        if (!string.IsNullOrEmpty(patchPath)) {
            md.AppendLine($"- **画布物化补丁**: `{patchPath}`");
        }

        return new ExtractTemplateResult {
            ClassName = inferredName,
            TemplateIrtPath = irtPath,
            ExampleIrPath = examplePath,
            PatchPath = patchPath,
            RefreshedExisting = refreshed,
            RemovedLineCount = tplRes.RemovedLineCount,
            HasLineWarning = tplRes.HasLineWarning,
            FieldCount = fieldCount,
            MarkdownReport = md.ToString()
        };
    }

    /// <summary> 使用 IRValueSetHelper 对 IR 全部字段执行取值规则校验（支持可选外置 rules.json 注入） </summary>
    public static ValidateResult ValidateWithRules(
        string irPath,
        string? outputDir = null,
        string? rulesJsonPath = null,
        string? atomicDir = null) {
        if (!ConfigIRModuleBridge.TryParseFromFile(irPath, out ConfigIR.IR? ir, out string err) || ir?.Root == null) {
            throw new InvalidOperationException($"无法解析 IR 文件 '{irPath}': {err}");
        }

        if (!string.IsNullOrWhiteSpace(rulesJsonPath) && File.Exists(rulesJsonPath)) {
            ApplyRulesJsonToIr(ir, rulesJsonPath);
        }

        Func<string, IEnumerable<string>>? atomicResolver = null;
        if (!string.IsNullOrWhiteSpace(atomicDir) && Directory.Exists(atomicDir)) {
            string fullAtomic = Path.GetFullPath(atomicDir);
            atomicResolver = refName => {
                string candidate = Path.GetFullPath(Path.Combine(fullAtomic, refName));
                if (!FileHashWatchHelper.IsPathInsideRoot(fullAtomic, candidate) || !File.Exists(candidate)) {
                    throw new FileNotFoundException($"原子集文件不存在或越界: {refName}");
                }
                return File.ReadAllLines(candidate)
                    .Select(l => l.Trim())
                    .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith('#'));
            };
        }

        List<string> violations = new();
        int checkedCount = 0;
        ValidateRecursive(ir.Root, atomicResolver, ref checkedCount, violations);

        string updatedPath = string.Empty;
        if (!string.IsNullOrWhiteSpace(outputDir)) {
            Directory.CreateDirectory(outputDir);
            updatedPath = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(irPath) + ".validated.ir");
            VibeJsonDefaults.WriteTextAtomic(updatedPath, ir.ToString());
        }

        StringBuilder md = new();
        md.AppendLine($"### 取值规则校验：{(violations.Count == 0 ? "✅ 通过" : $"❌ 发现 {violations.Count} 处违规")}");
        md.AppendLine();
        md.AppendLine($"- **源文件**: `{irPath}`");
        md.AppendLine($"- **检查节点数**: {checkedCount}");
        if (violations.Count > 0) {
            md.AppendLine();
            md.AppendLine("| # | 违规详情 |");
            md.AppendLine("| --- | --- |");
            for (int i = 0; i < Math.Min(violations.Count, 30); i++) {
                md.AppendLine($"| {i + 1} | {violations[i].Replace("|", "\\|")} |");
            }
        }

        return new ValidateResult {
            IrPath = Path.GetFullPath(irPath),
            IsValid = violations.Count == 0,
            CheckedCount = checkedCount,
            ViolationCount = violations.Count,
            Violations = violations,
            UpdatedIrPath = updatedPath,
            MarkdownReport = md.ToString()
        };
    }

    /// <summary> 基于模板 .irt / .ir 执行显式默认值实例化（严格省略未设默认值的标量字段） </summary>
    public static InstantiateResult InstantiateTemplate(
        string templateIrPath,
        string outputDir,
        string? instanceName = null,
        bool materialize = false,
        bool expandNestedObjects = false) {
        if (!ConfigIRModuleBridge.TryParseFromFile(templateIrPath, out ConfigIR.IR? tplIr, out string err) || tplIr?.Root == null) {
            throw new InvalidOperationException($"无法解析模板文件 '{templateIrPath}': {err}");
        }

        string fullOut = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(fullOut);

        int unsetCount = CountUnsetLeaves(tplIr.Root);
        ConfigIR.IR instanceIr = IRWorkflowHelper.CreateInstance(tplIr);

        string name = !string.IsNullOrWhiteSpace(instanceName)
            ? instanceName.Trim()
            : $"{Path.GetFileNameWithoutExtension(templateIrPath)}_instance";
        string safeName = FileHashWatchHelper.SanitizeFileName(name, "instance");
        string instPath = Path.Combine(fullOut, $"{safeName}.ir");
        VibeJsonDefaults.WriteTextAtomic(instPath, instanceIr.ToString());

        string patchPath = string.Empty;
        if (materialize) {
            (List<Dictionary<string, object?>> nodes, List<Dictionary<string, object?>> edges, _) =
                BuildModuleGraphEntitiesFromIr(
                    instanceIr,
                    $"{ToPascalClassTitle(name)} (实例)",
                    $"config-studio:instance:{safeName}",
                    stageMode: "instance",
                    expandNestedObjects,
                    originX: 980,
                    originY: 820);
            patchPath = Path.Combine(fullOut, $"{safeName}.instance.patch.json");
            VibeJsonDefaults.WriteTextAtomic(patchPath, VibeJsonDefaults.Serialize(new {
                addNodes = nodes,
                addEdges = edges
            }));
        }

        int includedTop = instanceIr.Root?.Children?.Length ?? 0;
        StringBuilder md = new();
        md.AppendLine($"### 配置类实例化完成：{name}");
        md.AppendLine();
        md.AppendLine($"- **来源模板**: `{templateIrPath}`");
        md.AppendLine($"- **保留顶层项**: {includedTop}");
        md.AppendLine($"- **已省略未设默认叶字段**: {unsetCount}");
        md.AppendLine($"- **实例产物**: `{instPath}`");

        return new InstantiateResult {
            TemplatePath = Path.GetFullPath(templateIrPath),
            InstanceIrPath = instPath,
            PatchPath = patchPath,
            IncludedTopFields = includedTop,
            OmittedUnsetFields = unsetCount,
            MarkdownReport = md.ToString()
        };
    }

    /// <summary> 候选重解析安全回写：经 IRWriteHelper.TrySerialize 验证语义等价后才落盘 </summary>
    public static WriteBackResult SafeWriteBack(
        string irPath,
        string targetFormat,
        string outputPath,
        bool previewOnly = false) {
        if (!ConfigIRModuleBridge.TryParseFromFile(irPath, out ConfigIR.IR? ir, out string err) || ir == null) {
            throw new InvalidOperationException($"无法解析 IR 文件 '{irPath}': {err}");
        }

        string ext = (targetFormat ?? "toml").Trim().ToLowerInvariant();
        if (!ext.StartsWith('.')) ext = "." + ext;

        bool ok = IRWriteHelper.TrySerialize(ir, ext, out string? serialized, out string? serErr);
        string fullOut = Path.GetFullPath(outputPath);

        if (!ok || serialized == null) {
            string failMsg = serErr ?? "IRWriteHelper 拒绝写回（语义等价校验失败或存在未设默认值的模板字段）。";
            return new WriteBackResult {
                IrPath = Path.GetFullPath(irPath),
                Format = ext,
                OutputPath = fullOut,
                Succeeded = false,
                PreviewOnly = previewOnly,
                Error = failMsg,
                MarkdownReport = $"### 安全回写被拒绝 (`{ext}`)\n\n> {failMsg}\n"
            };
        }

        if (!previewOnly) {
            VibeJsonDefaults.WriteTextAtomic(fullOut, serialized);
        }

        string preview = serialized.Length > 600 ? serialized[..600] + "\n..." : serialized;
        StringBuilder md = new();
        md.AppendLine($"### 安全回写{(previewOnly ? "预演" : "完成")} (`{ext}`)");
        md.AppendLine();
        md.AppendLine($"- **字节数**: {Encoding.UTF8.GetByteCount(serialized)}");
        md.AppendLine($"- **语义等价重解析校验**: ✅ 通过");
        if (!previewOnly) md.AppendLine($"- **输出文件**: `{fullOut}`");
        md.AppendLine();
        md.AppendLine($"```{ext.TrimStart('.')}");
        md.AppendLine(preview);
        md.AppendLine("```");

        return new WriteBackResult {
            IrPath = Path.GetFullPath(irPath),
            Format = ext,
            OutputPath = fullOut,
            Succeeded = true,
            PreviewOnly = previewOnly,
            ByteCount = Encoding.UTF8.GetByteCount(serialized),
            TextPreview = preview,
            MarkdownReport = md.ToString()
        };
    }

    /// <summary> 将任意 ConfigIR 文档映射为可幂等 upsert 的画布 ModuleContainer 节点与 TypeAssociation 连线（支持文档键过滤、动态字典折叠与便利翻译标注） </summary>
    public static (List<Dictionary<string, object?>> Nodes, List<Dictionary<string, object?>> Edges, double UsedHeight)
        BuildModuleGraphEntitiesFromIr(
            ConfigIR.IR ir,
            string classTitle,
            string sourceRef,
            string stageMode,
            bool expandNestedObjects,
            double originX,
            double originY,
            bool ignoreCommentKeys = true,
            int mapCollapseThreshold = 24,
            IReadOnlyDictionary<string, GlossaryEntry>? glossary = null) {
        List<Dictionary<string, object?>> nodes = new();
        List<Dictionary<string, object?>> edges = new();
        if (ir.Root == null) return (nodes, edges, 0);

        string rootRefKey = $"mod_{SanitizeRefKey(sourceRef)}";
        List<Dictionary<string, object?>> rootSlots = new();
        ConfigIR.IR.Node[] rawChildren = ir.Root.Children ?? Array.Empty<ConfigIR.IR.Node>();
        Dictionary<string, string> siblingNotes = ExtractSiblingNotes(rawChildren);
        ConfigIR.IR.Node[] children = ignoreCommentKeys
            ? rawChildren.Where(c => !IsCommentOrDocKey(c.Key)).ToArray()
            : rawChildren;

        // 若根对象本身即超大动态词典（如 traded_goods / quest_lang），自动折叠避免 24,000px 单卡爆炸
        if (mapCollapseThreshold > 0 && IsHomogeneousDynamicMap(children, mapCollapseThreshold, out string rootValType)) {
            string summaryText = $"Map<String, {rootValType}> · {children.Length} 项";
            rootSlots.Add(new Dictionary<string, object?> {
                ["slotId"] = "slot_map_root",
                ["name"] = "<dynamic_entries>",
                ["displayLabel"] = $"动态字典汇总 ({children.Length} 项)",
                ["description"] = $"检测到超过 {mapCollapseThreshold} 个高度同质标量键，已自动折叠为 Map<String, {rootValType}> 以保护画布可读性。",
                ["dataType"] = "Object",
                ["valuePreview"] = summaryText,
                ["allowInput"] = true,
                ["allowOutput"] = true,
                ["preferredEdgeSemantic"] = "typeAssociation",
                ["tags"] = new Dictionary<string, string>(StringComparer.Ordinal) {
                    ["vibe.stage"] = stageMode,
                    ["vibe.mapSummary"] = "true"
                }
            });

            foreach (ConfigIR.IR.Node sample in children.Take(5)) {
                (string? lbl, string? desc) = ResolveFieldTranslation(sample, glossary, siblingNotes);
                rootSlots.Add(new Dictionary<string, object?> {
                    ["slotId"] = $"slot_sample_{SanitizeRefKey(sample.Key)}",
                    ["name"] = sample.Key,
                    ["displayLabel"] = lbl,
                    ["description"] = desc,
                    ["dataType"] = sample.Type.ToString(),
                    ["valuePreview"] = FormatSlotPreview(sample, stageMode),
                    ["configIrPath"] = sample.Path,
                    ["allowInput"] = true,
                    ["allowOutput"] = true,
                    ["preferredEdgeSemantic"] = "normal",
                    ["tags"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["vibe.stage"] = stageMode }
                });
            }

            nodes.Add(new Dictionary<string, object?> {
                ["refKey"] = rootRefKey,
                ["prototypeId"] = "core.module",
                ["title"] = classTitle,
                ["summary"] = $"动态字典 Map<String, {rootValType}> · 共 {children.Length} 项（已折叠显示前 5 样例）",
                ["sourceRef"] = sourceRef,
                ["upsertBySourceRef"] = true,
                ["x"] = originX,
                ["y"] = originY,
                ["slots"] = rootSlots,
                ["configIrText"] = ir.ToString()
            });
            return (nodes, edges, 76 + rootSlots.Count * 34);
        }

        double childCursorY = originY;
        int nestedIdx = 0;

        for (int i = 0; i < children.Length; i++) {
            ConfigIR.IR.Node child = children[i];
            string slotId = $"ir_{i}_{(string.IsNullOrEmpty(child.Key) ? $"item_{i}" : child.Key)}";
            string preview = FormatSlotPreview(child, stageMode);
            string? widget = child.GetTag(ConfigIRModuleBridge.TagWidget);
            if (string.IsNullOrEmpty(widget) && child.Type == NodeTypeFlag.String && child.HasValue && HexColorRegex.IsMatch(child.Value ?? string.Empty)) {
                widget = "color";
            }

            (string? displayLabel, string? description) = ResolveFieldTranslation(child, glossary, siblingNotes);
            Dictionary<string, string> slotTags = new(StringComparer.Ordinal) {
                ["vibe.stage"] = stageMode
            };
            string? aggTag = child.GetTag("aggregation");
            if (!string.IsNullOrWhiteSpace(aggTag)) {
                TryAppendAggSummary(aggTag, slotTags);
            }

            ConfigIR.IR.Node[] childKids = ignoreCommentKeys && child.Children != null
                ? child.Children.Where(c => !IsCommentOrDocKey(c.Key)).ToArray()
                : (child.Children ?? Array.Empty<ConfigIR.IR.Node>());
            string mapValType = "Any";
            bool isCollapsedMap = child.Type == NodeTypeFlag.Object
                && mapCollapseThreshold > 0
                && IsHomogeneousDynamicMap(childKids, mapCollapseThreshold, out mapValType);

            if (isCollapsedMap) {
                preview = $"Map<K,{mapValType}>({childKids.Length})";
                slotTags["vibe.mapSummary"] = "true";
                string sampleKeys = string.Join(", ", childKids.Take(4).Select(k => k.Key));
                description = string.IsNullOrWhiteSpace(description)
                    ? $"动态字典（{childKids.Length} 项），样例键: {sampleKeys}"
                    : $"{description} | 动态字典（{childKids.Length} 项），样例键: {sampleKeys}";
            }

            bool isNestedObj = !isCollapsedMap && child.Type == NodeTypeFlag.Object && childKids.Length > 0;
            bool isNestedObjArr = child.Type == NodeTypeFlag.Array
                && childKids.Length > 0
                && childKids.Any(c => c.Type == NodeTypeFlag.Object);

            rootSlots.Add(new Dictionary<string, object?> {
                ["slotId"] = slotId,
                ["name"] = string.IsNullOrEmpty(child.Key) ? $"item_{i}" : child.Key,
                ["displayLabel"] = displayLabel,
                ["description"] = description,
                ["dataType"] = child.Type.ToString(),
                ["valuePreview"] = preview,
                ["configIrPath"] = child.Path,
                ["widget"] = widget,
                ["allowInput"] = true,
                ["allowOutput"] = true,
                ["preferredEdgeSemantic"] = (child.Type is NodeTypeFlag.Object or NodeTypeFlag.Array) ? "typeAssociation" : "normal",
                ["tags"] = slotTags
            });

            if (expandNestedObjects && nestedIdx < 8 && (isNestedObj || isNestedObjArr)) {
                ConfigIR.IR.Node sampleObj = isNestedObj
                    ? child
                    : childKids.First(c => c.Type == NodeTypeFlag.Object);
                string subRef = $"{sourceRef}.{SanitizeRefKey(child.Key)}";
                string subRefKey = $"sub_{SanitizeRefKey(subRef)}";
                List<Dictionary<string, object?>> subSlots = new();
                ConfigIR.IR.Node[] rawSub = sampleObj.Children ?? Array.Empty<ConfigIR.IR.Node>();
                Dictionary<string, string> subNotes = ExtractSiblingNotes(rawSub);
                ConfigIR.IR.Node[] subChildren = ignoreCommentKeys
                    ? rawSub.Where(c => !IsCommentOrDocKey(c.Key)).ToArray()
                    : rawSub;

                if (mapCollapseThreshold > 0 && IsHomogeneousDynamicMap(subChildren, mapCollapseThreshold, out string subMapType)) {
                    subSlots.Add(new Dictionary<string, object?> {
                        ["slotId"] = "sub_map_summary",
                        ["name"] = "<dynamic_map>",
                        ["displayLabel"] = $"动态字典汇总 ({subChildren.Length} 项)",
                        ["description"] = $"样例键: {string.Join(", ", subChildren.Take(5).Select(k => k.Key))}",
                        ["dataType"] = "Object",
                        ["valuePreview"] = $"Map<K,{subMapType}>({subChildren.Length})",
                        ["allowInput"] = true,
                        ["allowOutput"] = true,
                        ["preferredEdgeSemantic"] = "typeAssociation",
                        ["tags"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["vibe.mapSummary"] = "true" }
                    });
                }
                else {
                    int maxSub = Math.Min(subChildren.Length, 24);
                    for (int j = 0; j < maxSub; j++) {
                        ConfigIR.IR.Node sc = subChildren[j];
                        (string? slbl, string? sdesc) = ResolveFieldTranslation(sc, glossary, subNotes);
                        subSlots.Add(new Dictionary<string, object?> {
                            ["slotId"] = $"sub_{j}_{SanitizeRefKey(sc.Key)}",
                            ["name"] = string.IsNullOrEmpty(sc.Key) ? $"field_{j}" : sc.Key,
                            ["displayLabel"] = slbl,
                            ["description"] = sdesc,
                            ["dataType"] = sc.Type.ToString(),
                            ["valuePreview"] = FormatSlotPreview(sc, stageMode),
                            ["configIrPath"] = sc.Path,
                            ["allowInput"] = true,
                            ["allowOutput"] = true,
                            ["preferredEdgeSemantic"] = (sc.Type is NodeTypeFlag.Object or NodeTypeFlag.Array) ? "typeAssociation" : "normal"
                        });
                    }
                    if (subChildren.Length > maxSub) {
                        subSlots.Add(new Dictionary<string, object?> {
                            ["slotId"] = "sub_more",
                            ["name"] = $"...+{subChildren.Length - maxSub}",
                            ["displayLabel"] = $"其余 {subChildren.Length - maxSub} 项已折叠",
                            ["dataType"] = "Object",
                            ["valuePreview"] = $"共 {subChildren.Length} 项",
                            ["allowInput"] = false,
                            ["allowOutput"] = false,
                            ["tags"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["vibe.mapSummary"] = "true" }
                        });
                    }
                }

                double subHeight = 72 + Math.Max(1, subSlots.Count) * 34;
                string subLabel = !string.IsNullOrWhiteSpace(displayLabel) && displayLabel != child.Key
                    ? $"{displayLabel} ({child.Key})"
                    : child.Key;
                string edgeLabel = !string.IsNullOrWhiteSpace(displayLabel)
                    ? (isNestedObjArr ? $"{displayLabel}[]" : displayLabel)
                    : (isNestedObjArr ? $"{child.Key}[]" : child.Key);
                nodes.Add(new Dictionary<string, object?> {
                    ["refKey"] = subRefKey,
                    ["prototypeId"] = "core.module",
                    ["title"] = $"{classTitle} · {subLabel}",
                    ["summary"] = isNestedObjArr ? $"数组元素子对象 ({childKids.Length} 项)" : "嵌套子对象",
                    ["sourceRef"] = subRef,
                    ["upsertBySourceRef"] = true,
                    ["x"] = originX + 360,
                    ["y"] = childCursorY,
                    ["slots"] = subSlots
                });
                edges.Add(new Dictionary<string, object?> {
                    ["sourceRefKey"] = rootRefKey,
                    ["sourceSlotId"] = slotId,
                    ["targetRefKey"] = subRefKey,
                    ["semanticKind"] = "typeAssociation",
                    ["label"] = edgeLabel
                });
                childCursorY += subHeight + 36;
                nestedIdx++;
            }
        }

        string stageLabel = stageMode switch {
            "giant" => "聚合观察态 (Giant IR)",
            "template" => "配置类模板 (.irt)",
            "instance" => "配置实例 (.ir)",
            _ => "配置类"
        };

        nodes.Insert(0, new Dictionary<string, object?> {
            ["refKey"] = rootRefKey,
            ["prototypeId"] = "core.module",
            ["title"] = classTitle,
            ["summary"] = $"{stageLabel} · {children.Length} 个成员",
            ["sourceRef"] = sourceRef,
            ["upsertBySourceRef"] = true,
            ["x"] = originX,
            ["y"] = originY,
            ["slots"] = rootSlots,
            ["configIrText"] = ir.ToString()
        });

        double rootHeight = 76 + Math.Max(1, rootSlots.Count) * 34;
        double usedHeight = Math.Max(rootHeight, childCursorY - originY);
        return (nodes, edges, usedHeight);
    }

    private static string FormatSlotPreview(ConfigIR.IR.Node node, string stageMode) {
        if (node.Type is NodeTypeFlag.Object or NodeTypeFlag.Array) {
            return $"({node.Children?.Length ?? 0} 项)";
        }

        if (!node.HasValue) {
            return "<未设默认>";
        }

        string raw = node.Value ?? "null";
        if (stageMode == "giant") {
            string? aggJson = node.GetTag("aggregation");
            if (!string.IsNullOrWhiteSpace(aggJson)) {
                try {
                    using JsonDocument doc = JsonDocument.Parse(aggJson);
                    bool conflict = doc.RootElement.TryGetProperty("typeConflict", out JsonElement tc) && tc.GetBoolean();
                    int presence = doc.RootElement.TryGetProperty("presence", out JsonElement pr) ? pr.GetInt32() : 0;
                    int missing = doc.RootElement.TryGetProperty("missing", out JsonElement ms) ? ms.GetInt32() : 0;
                    string prefix = conflict ? "[冲突] " : string.Empty;
                    return $"{prefix}{raw} ({presence}/{presence + missing})";
                }
                catch { }
            }
        }

        return raw;
    }

    private static void TryAppendAggSummary(string aggJson, Dictionary<string, string> tags) {
        try {
            using JsonDocument doc = JsonDocument.Parse(aggJson);
            if (doc.RootElement.TryGetProperty("presence", out JsonElement pr)) {
                tags["agg.presence"] = pr.GetInt32().ToString();
            }
            if (doc.RootElement.TryGetProperty("missing", out JsonElement ms)) {
                tags["agg.missing"] = ms.GetInt32().ToString();
            }
            if (doc.RootElement.TryGetProperty("typeConflict", out JsonElement tc) && tc.GetBoolean()) {
                tags["agg.conflict"] = "true";
            }
        }
        catch { }
    }

    private static (string? ArrayKey, int ItemCount) DetectExpandableArray(ConfigIR.IR.Node root) {
        if (root.Type != NodeTypeFlag.Object || root.Children == null) return (null, 0);
        string[] preferredKeys = { "items", "nodes", "entries", "records" };
        foreach (string pk in preferredKeys) {
            ConfigIR.IR.Node? match = root.Children.FirstOrDefault(c =>
                string.Equals(c.Key, pk, StringComparison.OrdinalIgnoreCase)
                && c.Type == NodeTypeFlag.Array
                && c.Children is { Length: > 0 }
                && c.Children.All(elem => elem.Type == NodeTypeFlag.Object));
            if (match != null) {
                return (match.Key, match.Children!.Length);
            }
        }

        return (null, 0);
    }

    /// <summary> 将任意 Object 子节点安全重根化为独立冷 ConfigIR.IR（无损保留标签与 HasValue=false） </summary>
    private static ConfigIR.IR ReRootNodeAsIr(ConfigIR.IR.Node sourceRoot) {
        StringBuilder tagSb = new();
        StringBuilder mainSb = new();
        tagSb.AppendLine("#Tag");
        tagSb.AppendLine("Object:\"\"::@ir.sourceFormat = \"Unknown\"");
        mainSb.AppendLine("#Main");
        EmitColdNodeRecursive(sourceRoot, string.Empty, string.Empty, isRoot: true, tagSb, mainSb);
        return ConfigIR.IR.Parse(tagSb + Environment.NewLine + mainSb);
    }

    private static void EmitColdNodeRecursive(
        ConfigIR.IR.Node node,
        string parentPath,
        string keyOverride,
        bool isRoot,
        StringBuilder tagSb,
        StringBuilder mainSb) {
        string key = isRoot ? string.Empty : keyOverride;
        string encodedKey = EncodeColdKey(key);
        string path = string.IsNullOrEmpty(parentPath)
            ? $"{node.Type}:\"{encodedKey}\""
            : $"{parentPath}>{node.Type}:\"{encodedKey}\"";

        if (!isRoot) {
            foreach (KeyValuePair<string, string> tag in node.Tags) {
                if (tag.Key.StartsWith("@ir.", StringComparison.Ordinal)) continue;
                tagSb.AppendLine($"{path}::{EncodeColdKey(tag.Key)} = \"{EncodeColdValue(tag.Value)}\"");
            }
        }

        if (node.Type is NodeTypeFlag.Object or NodeTypeFlag.Array) {
            mainSb.AppendLine($"{path} = @container");
            if (node.Children != null) {
                for (int i = 0; i < node.Children.Length; i++) {
                    ConfigIR.IR.Node child = node.Children[i];
                    string childKey = node.Type == NodeTypeFlag.Array ? i.ToString() : child.Key;
                    EmitColdNodeRecursive(child, path, childKey, isRoot: false, tagSb, mainSb);
                }
            }
        }
        else {
            if (!node.HasValue) {
                tagSb.AppendLine($"{path}::@ir.hasValue = \"false\"");
                mainSb.AppendLine($"{path} = null");
            }
            else {
                mainSb.AppendLine($"{path} = {EncodeColdValue(node.Value)}");
            }
        }
    }

    private static string EncodeColdKey(string key) {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        if (key.StartsWith("@key:", StringComparison.Ordinal)
            || key != key.Trim()
            || key.IndexOfAny(new[] { '>', '=', '"', ':', '\r', '\n', '\t' }) >= 0) {
            return "@key:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(key)).TrimEnd('=');
        }

        return key;
    }

    private static string EncodeColdValue(string? value) {
        if (value == null) return "null";
        if (value == "null"
            || value == "@container"
            || value.StartsWith("@b64:", StringComparison.Ordinal)
            || value != value.Trim()
            || value.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0) {
            return "@b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        return value;
    }

    private static void CollectCandidateFiles(string dir, bool recursive, string filter, List<string> output) {
        foreach (string file in Directory.GetFiles(dir)) {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (!SupportedExts.Contains(ext)) continue;
            if (filter != "all" && !string.Equals(ext.TrimStart('.'), filter, StringComparison.OrdinalIgnoreCase)) continue;
            output.Add(file);
        }

        if (!recursive) return;
        foreach (string sub in Directory.GetDirectories(dir)) {
            string name = Path.GetFileName(sub);
            if (SkipDirNames.Contains(name)) continue;
            FileAttributes attr = File.GetAttributes(sub);
            if ((attr & FileAttributes.ReparsePoint) != 0) continue;
            CollectCandidateFiles(sub, true, filter, output);
        }
    }

    private static void CollectTypeConflictsFromGiant(ConfigIR.IR.Node node, List<string> conflicts) {
        string? agg = node.GetTag("aggregation");
        if (!string.IsNullOrWhiteSpace(agg)) {
            try {
                using JsonDocument doc = JsonDocument.Parse(agg);
                if (doc.RootElement.TryGetProperty("typeConflict", out JsonElement tc) && tc.GetBoolean()) {
                    conflicts.Add(node.Key);
                }
            }
            catch { }
        }

        if (node.Children != null) {
            foreach (ConfigIR.IR.Node c in node.Children) CollectTypeConflictsFromGiant(c, conflicts);
        }
    }

    private static void ApplyRulesJsonToIr(ConfigIR.IR ir, string rulesJsonPath) {
        using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(rulesJsonPath));
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
        foreach (JsonProperty prop in doc.RootElement.EnumerateObject()) {
            ConfigIR.IR.Node? node = FindNodeByPathOrKey(ir.Root, prop.Name);
            if (node == null) continue;
            IRValueRuleSet ruleSet = IRValueSetHelper.ParseRules(prop.Value.GetRawText());
            IRValueSetHelper.SetRules(node, ruleSet);
        }
    }

    private static ConfigIR.IR.Node? FindNodeByPathOrKey(ConfigIR.IR.Node? current, string selector) {
        if (current == null) return null;
        if (string.Equals(current.Path, selector, StringComparison.Ordinal)
            || string.Equals(current.Key, selector, StringComparison.OrdinalIgnoreCase)) {
            return current;
        }

        if (current.Children != null) {
            foreach (ConfigIR.IR.Node c in current.Children) {
                ConfigIR.IR.Node? hit = FindNodeByPathOrKey(c, selector);
                if (hit != null) return hit;
            }
        }

        return null;
    }

    private static void ValidateRecursive(
        ConfigIR.IR.Node node,
        Func<string, IEnumerable<string>>? atomicResolver,
        ref int checkedCount,
        List<string> violations) {
        checkedCount++;
        if (!string.IsNullOrWhiteSpace(node.GetTag(IRValueSetHelper.TagName))) {
            if (!IRValueSetHelper.TryValidate(node, out string err, atomicResolver!, null!)) {
                violations.Add($"{node.Path}: {err}");
            }
        }

        if (node.Children != null) {
            foreach (ConfigIR.IR.Node c in node.Children) {
                ValidateRecursive(c, atomicResolver, ref checkedCount, violations);
            }
        }
    }

    private static int CountUnsetLeaves(ConfigIR.IR.Node node) {
        if (node.Type is NodeTypeFlag.Object or NodeTypeFlag.Array) {
            return (node.Children ?? Array.Empty<ConfigIR.IR.Node>()).Sum(CountUnsetLeaves);
        }

        return node.HasValue ? 0 : 1;
    }

    private static string BuildScanMarkdown(ScanResult scan) {
        StringBuilder sb = new();
        sb.AppendLine("### 配置目录扫描索引");
        sb.AppendLine();
        sb.AppendLine($"- **根目录**: `{scan.RootDir}`");
        sb.AppendLine($"- **总文件数**: {scan.TotalFiles}（✅ 有效 **{scan.ValidFiles}** / ❌ 失败 **{scan.FailedFiles}**，耗时 **{scan.ElapsedMs} ms**）");
        sb.AppendLine();
        if (scan.PathPatternCounts.Count > 0) {
            sb.AppendLine("| 目录路径模式聚类 | 文件数 |");
            sb.AppendLine("| --- | --- |");
            foreach (KeyValuePair<string, int> kv in scan.PathPatternCounts.OrderByDescending(k => k.Value).Take(25)) {
                sb.AppendLine($"| `{kv.Key}` | {kv.Value} |");
            }
            sb.AppendLine();
        }
        sb.AppendLine("| 文件路径 | 路径模式 | 分组 | 状态 | 顶层字段 | 可展开数组 |");
        sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
        foreach (ScanFileEntry f in scan.Files.Take(40)) {
            string status = f.ParseOk ? "✅ 可解析" : $"❌ {f.Error.Replace("|", "\\|")}";
            string exp = string.IsNullOrEmpty(f.ExpandArrayKey) ? "-" : $"{f.ExpandArrayKey}[{f.ExpandableItemCount}]";
            sb.AppendLine($"| `{f.RelativePath}` | `{f.PathPatternGroup}` | `{f.SchemaGroup}` | {status} | {f.TopLevelFieldCount} | {exp} |");
        }
        return sb.ToString();
    }

    private static string BuildAggregateMarkdown(AggregateResult agg) {
        StringBuilder sb = new();
        sb.AppendLine($"### 多实例聚合报告 ({agg.Groups.Count} 组，耗时 {agg.ElapsedMs} ms)");
        sb.AppendLine();
        sb.AppendLine($"- **数组策略**: `{agg.ArrayPolicy}` | **分组模式**: `{agg.ScopeMode}` | **单组采样上限**: {(agg.MaxInstancesPerGroup > 0 ? agg.MaxInstancesPerGroup.ToString() : "全量")}");
        sb.AppendLine($"- **类型冲突总数**: {(agg.TotalConflictCount == 0 ? "0 ✅" : $"**{agg.TotalConflictCount} ❌**")}");
        sb.AppendLine();
        sb.AppendLine("| 配置类分组 | 源文件 | 展开/采样 | 字段数 | 类型冲突 | 耗时 | Giant IR |");
        sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
        foreach (AggregateGroupReport g in agg.Groups) {
            string cText = g.TypeConflictCount == 0 ? "0" : $"⚠️ {g.TypeConflictCount} ({string.Join(", ", g.ConflictFields.Take(3))})";
            sb.AppendLine($"| `{g.GroupName}` | {g.SourceDocumentCount} | {g.ExpandedInstanceCount} | {g.TotalFieldCount} | {cText} | {g.ElapsedMs} ms | `{Path.GetFileName(g.GiantIrPath)}` |");
        }
        if (agg.SkippedFiles.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("#### 跳过/解析失败文件");
            foreach (string s in agg.SkippedFiles.Take(10)) {
                sb.AppendLine($"- `{s}`");
            }
        }
        return sb.ToString();
    }

    /// <summary> 根据术语词典与词根拼译自动生成「中文类名 (PascalName)」 </summary>
    public static string ResolveClassTitle(string groupName, IReadOnlyDictionary<string, GlossaryEntry>? glossary) {
        string pascal = ToPascalClassTitle(groupName);
        if (glossary != null) {
            if (glossary.TryGetValue(groupName, out GlossaryEntry? gExact) && !string.IsNullOrWhiteSpace(gExact.Label)) {
                return $"{gExact.Label} ({pascal})";
            }
            if (glossary.TryGetValue(pascal, out GlossaryEntry? gPascal) && !string.IsNullOrWhiteSpace(gPascal.Label)) {
                return $"{gPascal.Label} ({pascal})";
            }
        }

        string? composed = ComposeChineseLabelFromKey(groupName.Replace("/*/", "_").Replace("/", "_").Replace("*", string.Empty));
        if (!string.IsNullOrWhiteSpace(composed)) {
            return $"{composed} ({pascal})";
        }

        return pascal;
    }

    private static string ToPascalClassTitle(string raw) {
        string[] parts = Regex.Split(raw.Trim(), @"[^a-zA-Z0-9]+")
            .Where(p => !string.IsNullOrEmpty(p))
            .ToArray();
        if (parts.Length == 0) return "ConfigClass";
        return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static string SanitizeRefKey(string raw) =>
        Regex.Replace(raw ?? "ref", @"[^a-zA-Z0-9_]+", "_").Trim('_').ToLowerInvariant();

    /// <summary> 判断路径是否属于典型噪音/i18n/模板元数据目录 </summary>
    public static bool IsNoiseConfigPath(string relativePath) =>
        NoisePathRegex.IsMatch(relativePath.Replace('\\', '/'));

    /// <summary> 判断键名是否属于 _comment / _*_note / _*_default 等人类文档注释键 </summary>
    public static bool IsCommentOrDocKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && CommentKeyRegex.IsMatch(key.Trim());

    /// <summary> 启发式识别高度同质动态字典 Map&lt;K, V&gt;（避免把上百个物品/词条键误展开为类槽位） </summary>
    private static bool IsHomogeneousDynamicMap(ConfigIR.IR.Node[] children, int threshold, out string valueType) {
        valueType = "Any";
        if (children.Length <= threshold) return false;
        Dictionary<NodeTypeFlag, int> typeCounts = new();
        int scalarCount = 0;
        foreach (ConfigIR.IR.Node c in children) {
            typeCounts[c.Type] = typeCounts.TryGetValue(c.Type, out int cnt) ? cnt + 1 : 1;
            if (c.Type is not (NodeTypeFlag.Object or NodeTypeFlag.Array)) scalarCount++;
        }

        double scalarRatio = (double)scalarCount / children.Length;
        KeyValuePair<NodeTypeFlag, int> top = typeCounts.OrderByDescending(k => k.Value).First();
        double topRatio = (double)top.Value / children.Length;
        if (scalarRatio >= 0.85 && topRatio >= 0.70) {
            valueType = top.Key.ToString();
            return true;
        }

        return false;
    }

    private static Dictionary<string, string> ExtractSiblingNotes(ConfigIR.IR.Node[] siblings) {
        Dictionary<string, string> notes = new(StringComparer.OrdinalIgnoreCase);
        foreach (ConfigIR.IR.Node n in siblings) {
            if (!n.HasValue || string.IsNullOrWhiteSpace(n.Value) || !n.Key.StartsWith('_')) continue;
            Match m = Regex.Match(n.Key, @"^_(.+?)_(note|notes|default|defaults|options|hint|hints)$", RegexOptions.IgnoreCase);
            if (m.Success) {
                string target = m.Groups[1].Value;
                string tag = m.Groups[2].Value;
                string existing = notes.TryGetValue(target, out string? ex) ? ex + " | " : string.Empty;
                notes[target] = $"{existing}[{tag}] {n.Value.Trim()}";
            }
        }
        return notes;
    }

    /// <summary> 读取自定义/内置翻译术语表 JSON（兼容 {"key": "中文"} 与 {"key": {"label":"中文","desc":"说明"}}） </summary>
    public static Dictionary<string, GlossaryEntry> LoadGlossary(string? glossaryJsonPath) {
        Dictionary<string, GlossaryEntry> dict = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(glossaryJsonPath) || !File.Exists(glossaryJsonPath)) return dict;
        try {
            using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(glossaryJsonPath));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return dict;
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject()) {
                if (prop.Value.ValueKind == JsonValueKind.String) {
                    dict[prop.Name] = new GlossaryEntry { Label = prop.Value.GetString() ?? string.Empty };
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object) {
                    string lbl = prop.Value.TryGetProperty("label", out JsonElement lEl) ? (lEl.GetString() ?? string.Empty) : string.Empty;
                    string desc = prop.Value.TryGetProperty("desc", out JsonElement dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;
                    if (!string.IsNullOrWhiteSpace(lbl) || !string.IsNullOrWhiteSpace(desc)) {
                        dict[prop.Name] = new GlossaryEntry { Label = lbl, Description = desc };
                    }
                }
            }
        }
        catch {
            // ignore malformed optional glossary
        }
        return dict;
    }

    private static (string? Label, string? Desc) ResolveFieldTranslation(
        ConfigIR.IR.Node node,
        IReadOnlyDictionary<string, GlossaryEntry>? glossary,
        Dictionary<string, string> siblingNotes) {
        string? existingLabel = node.GetTag(ConfigIRModuleBridge.TagDisplayLabel);
        string? existingDesc = node.GetTag(ConfigIRModuleBridge.TagDescription) ?? node.GetTag("comment");
        string? noteFromSibling = siblingNotes.TryGetValue(node.Key, out string? sn) ? sn : null;
        string? mergedDesc = string.IsNullOrWhiteSpace(existingDesc) ? noteFromSibling : (noteFromSibling == null ? existingDesc : $"{existingDesc} | {noteFromSibling}");

        if (!string.IsNullOrWhiteSpace(existingLabel)) {
            return (existingLabel, mergedDesc);
        }

        if (glossary != null && glossary.TryGetValue(node.Key, out GlossaryEntry? entry)) {
            string? d = string.IsNullOrWhiteSpace(mergedDesc) ? (string.IsNullOrWhiteSpace(entry.Description) ? null : entry.Description) : mergedDesc;
            return (string.IsNullOrWhiteSpace(entry.Label) ? null : entry.Label, d);
        }

        string? composed = ComposeChineseLabelFromKey(node.Key);
        return (composed, mergedDesc);
    }

    /// <summary> 基于常见工程/游戏词根将 snake_case / camelCase 键自动拼装为可读中文标签 </summary>
    public static string? ComposeChineseLabelFromKey(string? rawKey) {
        if (string.IsNullOrWhiteSpace(rawKey)) return null;
        string spaced = Regex.Replace(rawKey, @"([a-z0-9])([A-Z])", "$1_$2");
        string[] tokens = Regex.Split(spaced.ToLowerInvariant(), @"[^a-z0-9]+")
            .Where(t => !string.IsNullOrEmpty(t))
            .ToArray();
        if (tokens.Length == 0) return null;

        List<string> zhParts = new();
        int matched = 0;
        foreach (string tok in tokens) {
            if (BuiltInStemZh.TryGetValue(tok, out string? zh)) {
                matched++;
                if (!string.IsNullOrEmpty(zh)) zhParts.Add(zh);
            }
            else {
                zhParts.Add(tok);
            }
        }

        // 至少一半词根命中才生成兜底译名，避免纯生僻专有名词产生噪音
        if (matched == 0 || matched * 2 < tokens.Length) return null;
        return string.Join(string.Empty, zhParts);
    }

    /// <summary> 模板锚点对照：比对官方骨架模板与反推 Giant IR，显式列出模板遗漏字段与冲突字段 </summary>
    public static AnchorDiffResult CompareTemplateWithGiant(string templatePath, string giantIrPath) {
        if (!ConfigIRModuleBridge.TryParseFromFile(templatePath, out ConfigIR.IR? tplIr, out string tErr) || tplIr?.Root == null) {
            throw new InvalidOperationException($"无法解析模板文件 '{templatePath}': {tErr}");
        }
        if (!ConfigIRModuleBridge.TryParseFromFile(giantIrPath, out ConfigIR.IR? giantIr, out string gErr) || giantIr?.Root == null) {
            throw new InvalidOperationException($"无法解析 Giant IR '{giantIrPath}': {gErr}");
        }

        HashSet<string> tplKeys = (tplIr.Root.Children ?? Array.Empty<ConfigIR.IR.Node>())
            .Select(c => c.Key)
            .Where(k => !IsCommentOrDocKey(k))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        ConfigIR.IR.Node[] realNodes = (giantIr.Root.Children ?? Array.Empty<ConfigIR.IR.Node>())
            .Where(c => !IsCommentOrDocKey(c.Key))
            .ToArray();
        HashSet<string> realKeys = realNodes.Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<string> conflicts = new();
        CollectTypeConflictsFromGiant(giantIr.Root, conflicts);

        AnchorDiffResult diff = new() {
            TemplatePath = Path.GetFullPath(templatePath),
            GiantIrPath = Path.GetFullPath(giantIrPath),
            SharedKeys = tplKeys.Intersect(realKeys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList(),
            TemplateOnlyKeys = tplKeys.Except(realKeys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList(),
            RealOnlyKeys = realKeys.Except(tplKeys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList(),
            ConflictKeys = conflicts.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList()
        };

        StringBuilder md = new();
        md.AppendLine("### 模板锚点对照报告");
        md.AppendLine();
        md.AppendLine($"- **官方模板**: `{Path.GetFileName(templatePath)}`（有效顶层键 **{tplKeys.Count}**）");
        md.AppendLine($"- **反推 Giant IR**: `{Path.GetFileName(giantIrPath)}`（有效顶层键 **{realKeys.Count}**）");
        md.AppendLine($"- **共同键**: {diff.SharedKeys.Count} | **仅模板有**: {diff.TemplateOnlyKeys.Count} | **真实配置新增**: **{diff.RealOnlyKeys.Count}** | **类型冲突**: {diff.ConflictKeys.Count}");
        if (diff.RealOnlyKeys.Count > 0) {
            md.AppendLine();
            md.AppendLine("#### 真实配置中存在但模板遗漏的字段");
            foreach (string k in diff.RealOnlyKeys.Take(40)) {
                string? zh = ComposeChineseLabelFromKey(k);
                md.AppendLine($"- `{k}`{(zh != null ? $"（{zh}）" : string.Empty)}");
            }
        }
        diff.MarkdownReport = md.ToString();
        return diff;
    }

    /// <summary> 导出画布全部 ModuleContainer 的翻译术语表（JSON + Markdown，便于人/AI 批量翻译） </summary>
    public static (int Total, int Translated, string JsonPath, string MdPath) ExportI18nCatalog(
        CanvasGraphIR graph,
        string outDir) {
        Directory.CreateDirectory(outDir);
        List<I18nCatalogItem> items = new();
        foreach (CanvasNodeIR node in graph.Nodes.Where(n => n.PrimitiveKind == NodePrimitiveKind.ModuleContainer)) {
            items.Add(new I18nCatalogItem {
                NodeId = node.NodeId,
                ModuleTitle = node.Title,
                FieldKey = "__class__",
                DataType = "Class",
                DisplayLabel = node.Title,
                Description = node.Summary ?? string.Empty,
                Status = Regex.IsMatch(node.Title, @"[\u4e00-\u9fff]") ? "translated" : "untranslated"
            });
            foreach (NodeSlotIR slot in node.Slots) {
                bool hasLabel = !string.IsNullOrWhiteSpace(slot.DisplayLabel);
                items.Add(new I18nCatalogItem {
                    NodeId = node.NodeId,
                    ModuleTitle = node.Title,
                    FieldKey = slot.Name,
                    DataType = slot.DataType,
                    DisplayLabel = slot.DisplayLabel ?? string.Empty,
                    Description = slot.Description ?? string.Empty,
                    Status = hasLabel ? "translated" : "untranslated"
                });
            }
        }

        int translated = items.Count(i => i.Status == "translated");
        string jsonPath = Path.Combine(outDir, "config_i18n_catalog.json");
        string mdPath = Path.Combine(outDir, "config_i18n_catalog.md");
        VibeJsonDefaults.WriteTextAtomic(jsonPath, VibeJsonDefaults.Serialize(new {
            total = items.Count,
            translated,
            untranslated = items.Count - translated,
            entries = items
        }));

        StringBuilder md = new();
        md.AppendLine($"### 配置字段翻译术语表（已译 **{translated}** / 总计 **{items.Count}**）");
        md.AppendLine();
        md.AppendLine("| 模块 | 原键名 | 类型 | 中文译名 | 说明 |");
        md.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (I18nCatalogItem it in items.Take(80)) {
            md.AppendLine($"| `{it.ModuleTitle}` | `{it.FieldKey}` | `{it.DataType}` | {it.DisplayLabel} | {it.Description.Replace("|", "\\|")} |");
        }
        VibeJsonDefaults.WriteTextAtomic(mdPath, md.ToString());
        return (items.Count, translated, jsonPath, mdPath);
    }

    /// <summary> 将翻译术语表或词典 JSON 一键回灌到画布全部 ModuleContainer 槽位及 .ir 文件 </summary>
    public static int ApplyI18nCatalog(
        CanvasGraphIR graph,
        string workspaceRoot,
        WorkspaceArchiveController archive,
        string i18nJsonPath,
        bool useStemFallback = true) {
        if (!File.Exists(i18nJsonPath)) throw new FileNotFoundException($"翻译文件不存在: {i18nJsonPath}");
        Dictionary<string, GlossaryEntry> glossary = new(StringComparer.OrdinalIgnoreCase);

        using (JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(i18nJsonPath))) {
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("entries", out JsonElement arr)
                && arr.ValueKind == JsonValueKind.Array) {
                foreach (JsonElement el in arr.EnumerateArray()) {
                    string key = el.TryGetProperty("fieldKey", out JsonElement kEl) ? (kEl.GetString() ?? string.Empty) : string.Empty;
                    string lbl = el.TryGetProperty("displayLabel", out JsonElement lEl) ? (lEl.GetString() ?? string.Empty) : string.Empty;
                    string desc = el.TryGetProperty("description", out JsonElement dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;
                    if (!string.IsNullOrWhiteSpace(key) && (!string.IsNullOrWhiteSpace(lbl) || !string.IsNullOrWhiteSpace(desc))) {
                        glossary[key] = new GlossaryEntry { Label = lbl, Description = desc };
                    }
                }
            }
            else {
                glossary = LoadGlossary(i18nJsonPath);
            }
        }

        int updated = 0;
        foreach (CanvasNodeIR node in graph.Nodes.Where(n => n.PrimitiveKind == NodePrimitiveKind.ModuleContainer)) {
            bool touched = false;
            // 支持通过术语表或 __class__ 键批量汉化模块节点类名（Title）
            if (glossary.TryGetValue(node.Title, out GlossaryEntry? clsExact) && !string.IsNullOrWhiteSpace(clsExact.Label)
                && !node.Title.Contains(clsExact.Label, StringComparison.Ordinal)) {
                node.Title = $"{clsExact.Label} ({node.Title})";
                touched = true;
                updated++;
            }
            else if (useStemFallback && !Regex.IsMatch(node.Title, @"[\u4e00-\u9fff]")) {
                string? zhClass = ComposeChineseLabelFromKey(node.Title);
                if (!string.IsNullOrWhiteSpace(zhClass)) {
                    node.Title = $"{zhClass} ({node.Title})";
                    touched = true;
                    updated++;
                }
            }

            foreach (NodeSlotIR slot in node.Slots) {
                if (glossary.TryGetValue(slot.Name, out GlossaryEntry? entry)) {
                    if (!string.IsNullOrWhiteSpace(entry.Label) && slot.DisplayLabel != entry.Label) {
                        slot.DisplayLabel = entry.Label;
                        touched = true;
                        updated++;
                    }
                    if (!string.IsNullOrWhiteSpace(entry.Description) && string.IsNullOrWhiteSpace(slot.Description)) {
                        slot.Description = entry.Description;
                        touched = true;
                    }
                }
                else if (useStemFallback && string.IsNullOrWhiteSpace(slot.DisplayLabel)) {
                    string? zh = ComposeChineseLabelFromKey(slot.Name);
                    if (!string.IsNullOrWhiteSpace(zh)) {
                        slot.DisplayLabel = zh;
                        touched = true;
                        updated++;
                    }
                }
            }

            if (touched) {
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                ConfigIR.IR moduleIr = ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots);
                // 关键：refreshSlots: false 保留原有 SlotId，杜绝嵌套子模块连线从属性条目掉回大头！
                archive.SaveModuleNodeIrFile(workspaceRoot, node, moduleIr, refreshSlots: false);
            }
        }

        return updated;
    }
}
