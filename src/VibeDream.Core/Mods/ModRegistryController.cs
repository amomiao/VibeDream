using System.IO.Compression;
using System.Text.Json;
using ConfigIR.Helpr;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Workspace;

namespace VibeDream.Core.Mods;

/// <summary>
/// 模块三核心注册表：扫描内置与用户扩展 mods/ 目录（使用原生 ConfigIR 解析 mod.toml），
/// 并严格按“项目已启用模组”过滤对外暴露的可用节点原型与模板整合包。
/// </summary>
public sealed class ModRegistryController {
    private readonly List<string> _searchRoots = new();
    private readonly Dictionary<string, ModManifest> _mods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TemplatePackManifest> _templates = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ModLoadIssue> _loadIssues = new();

    public IReadOnlyCollection<ModManifest> AllMods => _mods.Values;
    public IReadOnlyCollection<TemplatePackManifest> AllTemplates => _templates.Values;
    public IReadOnlyCollection<ModLoadIssue> LoadIssues => _loadIssues;
    public IReadOnlyCollection<string> SearchRoots => _searchRoots;
    public string ModsRootDir => _searchRoots.FirstOrDefault() ?? string.Empty;

    public ModRegistryController(params string[] modSearchRoots) {
        for (int i = 0; i < modSearchRoots.Length; i++) {
            if (!string.IsNullOrWhiteSpace(modSearchRoots[i])) {
                _searchRoots.Add(Path.GetFullPath(modSearchRoots[i]));
            }
        }

        Reload();
    }

    public void Reload() {
        _mods.Clear();
        _templates.Clear();
        _loadIssues.Clear();

        // 1. 始终注册硬编码 Core 包（4 大基础容器原语 + 行为控制节点）
        ModManifest coreMod = BuildCoreModManifest();
        _mods[coreMod.ModId] = coreMod;

        // 2. 扫描外部 mods 目录（通过 ConfigIR 原生 TommoAdapter 解析 mod.toml）
        //    同时加载：
        //    (a) 与 mods/ 同级的根 templates/ 目录（归属 core）
        //    (b) 各模组目录下离散的 mods/<modId>/templates/ 目录（归属对应 modId）
        //    (c) 向后兼容旧版 mods/templates/ 目录
        for (int i = 0; i < _searchRoots.Count; i++) {
            string root = _searchRoots[i];
            string? parentDir = Path.GetDirectoryName(root);
            if (!string.IsNullOrWhiteSpace(parentDir)) {
                string siblingTemplatesDir = Path.Combine(parentDir, "templates");
                if (Directory.Exists(siblingTemplatesDir)) {
                    LoadTemplatesFromDir(siblingTemplatesDir, "core", "内置基础与技术栈");
                }
            }

            if (!Directory.Exists(root)) {
                continue;
            }

            string sourceScope = i == 0 ? "builtin" : "user";
            foreach (string subDir in Directory.GetDirectories(root)) {
                string folderName = Path.GetFileName(subDir);
                if (string.Equals(folderName, "templates", StringComparison.OrdinalIgnoreCase)) {
                    LoadTemplatesFromDir(subDir, null, null);
                    continue;
                }

                string tomlPath = Path.Combine(subDir, "mod.toml");
                if (File.Exists(tomlPath)) {
                    ModManifest? loaded = TryLoadModFromToml(tomlPath, subDir, sourceScope);
                    if (loaded != null && !string.IsNullOrWhiteSpace(loaded.ModId)) {
                        _mods[loaded.ModId] = loaded;
                        string modTemplatesDir = Path.Combine(subDir, "templates");
                        if (Directory.Exists(modTemplatesDir)) {
                            LoadTemplatesFromDir(modTemplatesDir, loaded.ModId, loaded.Name);
                        }
                    }
                }
            }
        }

        NormalizeTemplateMetadata();
    }

    /// <summary> 仅返回核心包 + 当前项目已启用模组所声明的全部节点原型 </summary>
    public List<NodePrototypeManifest> GetEnabledPrototypes(IEnumerable<string> enabledModIds) {
        HashSet<string> enabled = new(enabledModIds, StringComparer.OrdinalIgnoreCase) { "core" };
        List<NodePrototypeManifest> list = new();
        foreach (ModManifest mod in _mods.Values) {
            if (!mod.IsCore && !enabled.Contains(mod.ModId)) {
                continue;
            }

            list.AddRange(mod.Nodes);
        }

        return list;
    }

    /// <summary> 返回当前项目已启用模组声明的全部执行配置文件 </summary>
    public List<ModExecutionProfile> GetEnabledProfiles(IEnumerable<string> enabledModIds) {
        HashSet<string> enabled = new(enabledModIds, StringComparer.OrdinalIgnoreCase) { "core" };
        List<ModExecutionProfile> list = new();
        foreach (ModManifest mod in _mods.Values) {
            if (!mod.IsCore && !enabled.Contains(mod.ModId)) {
                continue;
            }

            list.AddRange(mod.Profiles);
        }

        return list;
    }

    /// <summary> 解析指定模组的物理根目录（供 ShellProcessDriver 注入 VIBEDREAM_MOD_DIR） </summary>
    public string? ResolveModRootDirectory(string? modId) {
        if (string.IsNullOrWhiteSpace(modId) || string.Equals(modId, "core", StringComparison.OrdinalIgnoreCase)) {
            return null;
        }

        return _mods.TryGetValue(modId, out ModManifest? mod) && !string.IsNullOrWhiteSpace(mod.RootDirectory)
            ? mod.RootDirectory
            : null;
    }

    public bool TryGetPrototype(string prototypeId, IEnumerable<string> enabledModIds, out NodePrototypeManifest? proto) {
        List<NodePrototypeManifest> enabled = GetEnabledPrototypes(enabledModIds);
        for (int i = 0; i < enabled.Count; i++) {
            if (string.Equals(enabled[i].PrototypeId, prototypeId, StringComparison.OrdinalIgnoreCase)) {
                proto = enabled[i];
                return true;
            }
        }

        proto = null;
        return false;
    }

    public bool TryGetMod(string modId, out ModManifest? mod) => _mods.TryGetValue(modId, out mod);

    public bool TryGetTemplate(string templateId, out TemplatePackManifest? template) =>
        _templates.TryGetValue(templateId, out template);

    /// <summary>
    /// 从标准 .zip 模组包导入安装模组与配套模板（支持 game-dev-mod-v3.zip 结构：
    /// 顶层包含 &lt;modId&gt;/mod.toml 与可选 templates/*.template.json，自动忽略 __pycache__ 与 .pyc；
    /// 先解压到临时暂存目录并执行 ZipSlip 与 Zip Bomb 限额校验，通过后原子落盘）。
    /// </summary>
    public (List<string> InstalledMods, List<string> InstalledTemplates) InstallModZip(
        string zipPath,
        string targetModsDir,
        int maxEntries = FileHashWatchHelper.MaxZipEntryCount,
        long maxSingleFileBytes = FileHashWatchHelper.MaxZipSingleFileBytes,
        long maxTotalBytes = FileHashWatchHelper.MaxZipTotalBytes) {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) {
            throw new FileNotFoundException($"未找到模组压缩包: {zipPath}");
        }

        string destRoot = Path.GetFullPath(targetModsDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Directory.CreateDirectory(destRoot);

        HashSet<string> installedMods = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> installedTemplates = new(StringComparer.OrdinalIgnoreCase);
        string stagingRoot = Path.Combine(Path.GetTempPath(), $"vibedream_mod_stage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingRoot);

        try {
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            List<string> nonEmptyEntries = archive.Entries
                .Where(e => !string.IsNullOrEmpty(e.Name))
                .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            if (nonEmptyEntries.Count == 0) {
                throw new InvalidOperationException("模组压缩包为空。");
            }

            bool rootHasModToml = nonEmptyEntries.Any(p => string.Equals(p, "mod.toml", StringComparison.OrdinalIgnoreCase));
            string singleRootPrefix = string.Empty;
            if (!rootHasModToml) {
                List<string> topSegs = nonEmptyEntries
                    .Select(p => p.Split('/')[0])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (topSegs.Count == 1
                    && !nonEmptyEntries.Any(p => string.Equals(p, $"{topSegs[0]}/mod.toml", StringComparison.OrdinalIgnoreCase))
                    && nonEmptyEntries.Any(p => p.EndsWith("/mod.toml", StringComparison.OrdinalIgnoreCase))) {
                    singleRootPrefix = topSegs[0] + "/";
                }
            }

            string rawName = Path.GetFileNameWithoutExtension(zipPath);
            string fallbackModFolder = string.IsNullOrWhiteSpace(rawName)
                ? "mod"
                : string.Concat(rawName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

            int entryCount = 0;
            long cumulativeBytes = 0;
            List<string> stagedRelPaths = new();

            foreach (ZipArchiveEntry entry in archive.Entries) {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (!string.IsNullOrEmpty(singleRootPrefix) && rel.StartsWith(singleRootPrefix, StringComparison.OrdinalIgnoreCase)) {
                    rel = rel[singleRootPrefix.Length..];
                }

                if (string.IsNullOrWhiteSpace(rel)
                    || rel.Contains("/__pycache__/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("__pycache__/", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }

                entryCount++;
                if (entryCount > maxEntries) {
                    throw new InvalidOperationException($"模组 ZIP 条目数超过安全上限 ({maxEntries})，已中止安装。");
                }

                string targetRel = rootHasModToml ? $"{fallbackModFolder}/{rel}" : rel;
                string stagedFull = Path.GetFullPath(Path.Combine(stagingRoot, targetRel.Replace('/', Path.DirectorySeparatorChar)));
                string finalFull = Path.GetFullPath(Path.Combine(destRoot, targetRel.Replace('/', Path.DirectorySeparatorChar)));
                if (!FileHashWatchHelper.IsPathInsideRoot(stagingRoot, stagedFull)
                    || !FileHashWatchHelper.IsPathInsideRoot(destRoot, finalFull)) {
                    continue; // Zip-Slip 防护（兼容带尾部斜杠的 targetModsDir）
                }

                FileHashWatchHelper.ExtractZipEntryBounded(
                    entry,
                    stagedFull,
                    ref cumulativeBytes,
                    maxSingleFileBytes,
                    maxTotalBytes);
                stagedRelPaths.Add(targetRel);

                string[] parts = targetRel.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && string.Equals(parts[1], "mod.toml", StringComparison.OrdinalIgnoreCase)) {
                    installedMods.Add(parts[0]);
                }
                else if (parts.Length >= 2
                    && string.Equals(parts[0], "templates", StringComparison.OrdinalIgnoreCase)
                    && parts[^1].EndsWith(".template.json", StringComparison.OrdinalIgnoreCase)) {
                    installedTemplates.Add(Path.GetFileNameWithoutExtension(parts[^1]).Replace(".template", string.Empty));
                }
                else if (parts.Length >= 3
                    && string.Equals(parts[1], "templates", StringComparison.OrdinalIgnoreCase)
                    && parts[^1].EndsWith(".template.json", StringComparison.OrdinalIgnoreCase)) {
                    installedTemplates.Add(Path.GetFileNameWithoutExtension(parts[^1]).Replace(".template", string.Empty));
                }
            }

            if (installedMods.Count == 0 && installedTemplates.Count == 0) {
                throw new InvalidOperationException("压缩包内未检测到有效的 mod.toml 或 templates/*.template.json。");
            }

            foreach (string relPath in stagedRelPaths) {
                string srcFile = Path.Combine(stagingRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                string dstFile = Path.Combine(destRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                File.Copy(srcFile, dstFile, overwrite: true);
            }
        }
        finally {
            if (Directory.Exists(stagingRoot)) {
                try { Directory.Delete(stagingRoot, recursive: true); } catch { }
            }
        }

        if (!_searchRoots.Any(r => string.Equals(r, destRoot, StringComparison.OrdinalIgnoreCase))) {
            _searchRoots.Add(destRoot);
        }

        Reload();
        return (installedMods.ToList(), installedTemplates.ToList());
    }

    private void LoadTemplatesFromDir(string dir, string? defaultOwnerModId, string? defaultOwnerModName) {
        foreach (string file in Directory.GetFiles(dir, "*.template.json")) {
            try {
                string json = VibeJsonDefaults.ReadTextUtf8(file);
                TemplatePackManifest? tpl = VibeJsonDefaults.Deserialize<TemplatePackManifest>(json);
                if (tpl != null && !string.IsNullOrWhiteSpace(tpl.TemplateId)) {
                    if (string.IsNullOrWhiteSpace(tpl.OwnerModId) && !string.IsNullOrWhiteSpace(defaultOwnerModId)) {
                        tpl.OwnerModId = defaultOwnerModId;
                    }

                    if (string.IsNullOrWhiteSpace(tpl.OwnerModName) && !string.IsNullOrWhiteSpace(defaultOwnerModName)) {
                        tpl.OwnerModName = defaultOwnerModName;
                    }

                    _templates[tpl.TemplateId] = tpl;
                }
                else {
                    RecordIssue(file, "template", "模板 JSON 缺少有效的 templateId 字段。");
                }
            }
            catch (Exception ex) {
                RecordIssue(file, "template", $"模板解析失败：{ex.Message}");
            }
        }
    }

    private void NormalizeTemplateMetadata() {
        foreach (TemplatePackManifest tpl in _templates.Values) {
            if (string.IsNullOrWhiteSpace(tpl.OwnerModId)) {
                string? nonCoreReq = tpl.RequiredMods.FirstOrDefault(
                    m => !string.IsNullOrWhiteSpace(m) && !string.Equals(m, "core", StringComparison.OrdinalIgnoreCase));
                tpl.OwnerModId = !string.IsNullOrWhiteSpace(nonCoreReq) ? nonCoreReq : "core";
            }

            if (string.Equals(tpl.OwnerModId, "core", StringComparison.OrdinalIgnoreCase)) {
                tpl.OwnerModId = "core";
                tpl.OwnerModName = "内置基础与技术栈";
            }
            else if (string.IsNullOrWhiteSpace(tpl.OwnerModName)) {
                tpl.OwnerModName = _mods.TryGetValue(tpl.OwnerModId, out ModManifest? ownerMod) && !string.IsNullOrWhiteSpace(ownerMod.Name)
                    ? ownerMod.Name
                    : tpl.OwnerModId;
            }

            if (tpl.Tags.Count == 0) {
                tpl.Tags = InferDefaultTemplateTags(tpl);
            }
        }
    }

    private static List<string> InferDefaultTemplateTags(TemplatePackManifest tpl) {
        string combined = $"{tpl.OwnerModId} {tpl.Category} {tpl.TemplateId} {tpl.Name}".ToLowerInvariant();
        if (combined.Contains("config-studio") || combined.Contains("配置")) {
            return new List<string> { "配置工程" };
        }
        if (combined.Contains("game-dev") || combined.Contains("游戏")) {
            return new List<string> { "游戏开发" };
        }
        if (combined.Contains("video-gen") || combined.Contains("ai多媒体") || combined.Contains("视频") || combined.Contains("多媒体")) {
            return new List<string> { "AI多媒体" };
        }
        if (combined.Contains("mod-authoring") || combined.Contains("模组开发")) {
            return new List<string> { "模组开发" };
        }
        if (combined.Contains("stack-") || combined.Contains("技术栈")) {
            return new List<string> { "技术栈" };
        }

        return new List<string> { "基础" };
    }

    private ModManifest? TryLoadModFromToml(string tomlPath, string modDir, string sourceScope) {
        try {
            string text = VibeJsonDefaults.ReadTextUtf8(tomlPath);
            if (!IRHelper.TryGetIR(".toml", text, out ConfigIR.IR? ir) || ir?.Root?.Children == null) {
                RecordIssue(tomlPath, "mod", "TOML 语法解析失败，请检查 mod.toml 格式。");
                return null;
            }

            ConfigIR.IR.Node? modSection = FindChild(ir.Root, "mod");
            if (modSection == null) {
                RecordIssue(tomlPath, "mod", "缺少必需的 [mod] 清单节。");
                return null;
            }

            FileInfo fi = new(tomlPath);
            ModManifest mod = new() {
                ModId = GetScalar(modSection, "id") ?? Path.GetFileName(modDir),
                Name = GetScalar(modSection, "name") ?? Path.GetFileName(modDir),
                Version = GetScalar(modSection, "version") ?? "1.0.0",
                Author = GetScalar(modSection, "author") ?? "Community",
                Description = GetScalar(modSection, "description") ?? string.Empty,
                IsCore = false,
                SourceScope = sourceScope,
                RootDirectory = modDir,
                FileSizeBytes = ComputeDirectorySize(modDir, fi.Length),
                LastModifiedAtMs = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                Tags = GetStringArray(modSection, "tags"),
                Dependencies = GetStringArray(modSection, "dependencies"),
                ConflictsWith = GetStringArray(modSection, "conflicts_with")
            };

            ConfigIR.IR.Node? nodesArray = FindChild(ir.Root, "nodes");
            if (nodesArray?.Children != null) {
                for (int i = 0; i < nodesArray.Children.Length; i++) {
                    ConfigIR.IR.Node nObj = nodesArray.Children[i];
                    NodePrototypeManifest proto = ParseNodePrototype(nObj, mod.ModId, modDir);
                    if (!string.IsNullOrWhiteSpace(proto.PrototypeId)) {
                        mod.Nodes.Add(proto);
                    }
                }
            }

            // 解析模组级本机配置项声明 ([[settings]])
            ConfigIR.IR.Node? settingsArray = FindChild(ir.Root, "settings");
            if (settingsArray?.Children != null) {
                for (int i = 0; i < settingsArray.Children.Length; i++) {
                    ConfigIR.IR.Node sObj = settingsArray.Children[i];
                    string key = GetScalar(sObj, "key") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    mod.SettingsSchema.Add(new ModSettingField {
                        Key = key,
                        Label = GetScalar(sObj, "label") ?? key,
                        FieldType = GetScalar(sObj, "type") ?? "string",
                        DefaultValue = GetScalar(sObj, "default") ?? string.Empty,
                        Description = GetScalar(sObj, "description") ?? string.Empty,
                        EnvVar = GetScalar(sObj, "env_var"),
                        Placeholder = GetScalar(sObj, "placeholder")
                    });
                }
            }

            // 扫描模组声明的执行配置文件（优先 profiles/index.json + profiles/*.json，同时支持 mod.toml [[profiles]]）
            LoadModExecutionProfiles(mod, ir.Root, modDir);

            return mod;
        }
        catch (Exception ex) {
            RecordIssue(tomlPath, "mod", $"模组加载异常：{ex.Message}");
            return null;
        }
    }

    private void RecordIssue(string path, string kind, string message) {
        _loadIssues.Add(new ModLoadIssue {
            Path = path,
            Kind = kind,
            Message = message,
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
    }

    private static long ComputeDirectorySize(string dir, long fallback) {
        try {
            long total = 0;
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
                total += new FileInfo(file).Length;
            }

            return total;
        }
        catch {
            return fallback;
        }
    }

    private static NodePrototypeManifest ParseNodePrototype(ConfigIR.IR.Node nObj, string modId, string modDir) {
        string id = GetScalar(nObj, "id") ?? string.Empty;
        string extendsRaw = GetScalar(nObj, "extends") ?? "ExecutionContainer";
        if (!Enum.TryParse(extendsRaw, ignoreCase: true, out NodePrimitiveKind primitive)) {
            primitive = NodePrimitiveKind.ExecutionContainer;
        }

        string flowRaw = GetScalar(nObj, "flow_mode") ?? "PipelineDag";
        if (!Enum.TryParse(flowRaw, ignoreCase: true, out FlowParadigmKind flowMode)) {
            flowMode = FlowParadigmKind.PipelineDag;
        }

        string scriptKindRaw = GetScalar(nObj, "script_kind") ?? "PowerShell";
        if (!Enum.TryParse(scriptKindRaw, ignoreCase: true, out ExecutionScriptKind scriptKind)) {
            scriptKind = ExecutionScriptKind.PowerShell;
        }

        string? scriptFile = GetScalar(nObj, "script_file");
        string? inlineScript = GetScalar(nObj, "inline_script");
        if (!string.IsNullOrWhiteSpace(scriptFile)) {
            string fullScript = Path.GetFullPath(Path.Combine(modDir, scriptFile));
            if (File.Exists(fullScript)) {
                inlineScript = VibeJsonDefaults.ReadTextUtf8(fullScript);
            }
        }

        BTControlKind? btKind = null;
        string? btKindRaw = GetScalar(nObj, "behavior_kind");
        if (!string.IsNullOrWhiteSpace(btKindRaw) && Enum.TryParse(btKindRaw, ignoreCase: true, out BTControlKind parsedBt)) {
            btKind = parsedBt;
        }

        int timeoutMs = 30000;
        string? timeoutRaw = GetScalar(nObj, "timeout_ms");
        if (!string.IsNullOrWhiteSpace(timeoutRaw) && int.TryParse(timeoutRaw, out int parsedTimeout) && parsedTimeout >= 0) {
            timeoutMs = parsedTimeout;
        }

        string? defaultProfileId = GetScalar(nObj, "default_profile_id");

        NodePrototypeManifest proto = new() {
            PrototypeId = id,
            ModId = modId,
            DisplayName = GetScalar(nObj, "display_name") ?? id,
            Description = GetScalar(nObj, "description") ?? string.Empty,
            Category = GetScalar(nObj, "category") ?? modId,
            Extends = primitive,
            FlowMode = flowMode,
            PortDirection = primitive == NodePrimitiveKind.FileContainer ? PortDirection.OutputOnly : PortDirection.InputOutput,
            AccentColor = GetScalar(nObj, "accent_color") ?? "#4F8CFF",
            AllowTailAttachment = !string.Equals(GetScalar(nObj, "allow_tail_attachment"), "false", StringComparison.OrdinalIgnoreCase),
            Expandable = string.Equals(GetScalar(nObj, "expandable"), "true", StringComparison.OrdinalIgnoreCase),
            AutoMatchExtensions = GetStringArray(nObj, "auto_match_extensions"),
            ScriptKind = scriptKind,
            ScriptRelativePath = scriptFile,
            InlineScript = inlineScript,
            TimeoutMs = timeoutMs,
            DefaultProfileId = defaultProfileId,
            OnAbortCleanupScript = GetScalar(nObj, "on_abort_cleanup"),
            DefaultBehaviorKind = btKind
        };

        ConfigIR.IR.Node? slotsArray = FindChild(nObj, "slots");
        if (slotsArray?.Children != null) {
            for (int i = 0; i < slotsArray.Children.Length; i++) {
                ConfigIR.IR.Node sObj = slotsArray.Children[i];
                string semRaw = GetScalar(sObj, "edge_semantic") ?? "Normal";
                if (!Enum.TryParse(semRaw, ignoreCase: true, out EdgeSemanticKind edgeSem)) {
                    edgeSem = EdgeSemanticKind.Normal;
                }

                Dictionary<string, string> slotTags = new(StringComparer.Ordinal);
                ConfigIR.IR.Node? tagsNode = FindChild(sObj, "tags");
                if (tagsNode?.Children != null) {
                    for (int t = 0; t < tagsNode.Children.Length; t++) {
                        ConfigIR.IR.Node tChild = tagsNode.Children[t];
                        if (!string.IsNullOrWhiteSpace(tChild.Key) && tChild.HasValue && tChild.Value != null) {
                            slotTags[tChild.Key] = tChild.Value;
                        }
                    }
                }

                string? widget = GetScalar(sObj, "widget");
                if (string.IsNullOrWhiteSpace(widget) && slotTags.TryGetValue(ConfigIRModuleBridge.TagWidget, out string? tagWidget)) {
                    widget = tagWidget;
                }

                proto.Slots.Add(new ModSlotPrototype {
                    SlotId = GetScalar(sObj, "id") ?? $"slot_{i + 1}",
                    Name = GetScalar(sObj, "name") ?? $"参数 {i + 1}",
                    Direction = GetScalar(sObj, "direction") ?? "input",
                    DataType = GetScalar(sObj, "data_type") ?? "String",
                    AcceptTypes = GetStringArray(sObj, "accept_types"),
                    EdgeSemantic = edgeSem,
                    DefaultValue = GetScalar(sObj, "default_value"),
                    Widget = widget,
                    Tags = slotTags
                });
            }
        }

        return proto;
    }

    private static ConfigIR.IR.Node? FindChild(ConfigIR.IR.Node parent, string key) {
        if (parent.Children == null) {
            return null;
        }

        for (int i = 0; i < parent.Children.Length; i++) {
            if (string.Equals(parent.Children[i].Key, key, StringComparison.OrdinalIgnoreCase)) {
                return parent.Children[i];
            }
        }

        return null;
    }

    private static string? GetScalar(ConfigIR.IR.Node parent, string key) {
        ConfigIR.IR.Node? child = FindChild(parent, key);
        return child is { HasValue: true } ? child.Value : null;
    }

    private static List<string> GetStringArray(ConfigIR.IR.Node parent, string key) {
        List<string> list = new();
        ConfigIR.IR.Node? child = FindChild(parent, key);
        if (child?.Children == null) {
            return list;
        }

        for (int i = 0; i < child.Children.Length; i++) {
            if (!string.IsNullOrWhiteSpace(child.Children[i].Value)) {
                list.Add(child.Children[i].Value);
            }
        }

        return list;
    }

    /// <summary> 扫描并合并 mods/&lt;modId&gt;/profiles/index.json、profiles/*.json 与 mod.toml [[profiles]] </summary>
    private void LoadModExecutionProfiles(ModManifest mod, ConfigIR.IR.Node tomlRoot, string modDir) {
        Dictionary<string, ModExecutionProfile> byId = new(StringComparer.OrdinalIgnoreCase);

        string profilesDir = Path.Combine(modDir, "profiles");
        string indexPath = Path.Combine(profilesDir, "index.json");
        if (File.Exists(indexPath)) {
            try {
                using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(indexPath));
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("default_profile_id", out JsonElement defEl) && defEl.ValueKind == JsonValueKind.String) {
                    mod.DefaultProfileId = defEl.GetString();
                }

                if (root.TryGetProperty("profiles", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array) {
                    foreach (JsonElement item in arr.EnumerateArray()) {
                        ModExecutionProfile profile = ParseProfileFromIndexEntry(mod.ModId, profilesDir, item);
                        if (!string.IsNullOrWhiteSpace(profile.Id)) {
                            byId[profile.Id] = profile;
                        }
                    }
                }
            }
            catch (Exception ex) {
                RecordIssue(indexPath, "mod", $"profiles/index.json 解析失败：{ex.Message}");
            }
        }
        else if (Directory.Exists(profilesDir)) {
            foreach (string file in Directory.GetFiles(profilesDir, "*.json")) {
                if (string.Equals(Path.GetFileName(file), "index.json", StringComparison.OrdinalIgnoreCase)) continue;
                try {
                    ModExecutionProfile profile = new() {
                        ModId = mod.ModId,
                        ConfigFile = $"profiles/{Path.GetFileName(file)}"
                    };
                    MergeProfileDetailJson(profile, file);
                    if (!string.IsNullOrWhiteSpace(profile.Id)) {
                        byId[profile.Id] = profile;
                    }
                }
                catch (Exception ex) {
                    RecordIssue(file, "mod", $"执行配置文件解析失败：{ex.Message}");
                }
            }
        }

        // 额外支持在 mod.toml 中直接声明 [[profiles]]
        ConfigIR.IR.Node? tomlProfiles = FindChild(tomlRoot, "profiles");
        if (tomlProfiles?.Children != null) {
            for (int i = 0; i < tomlProfiles.Children.Length; i++) {
                ConfigIR.IR.Node pObj = tomlProfiles.Children[i];
                string pid = GetScalar(pObj, "id") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(pid) || byId.ContainsKey(pid)) continue;
                string? relFile = GetScalar(pObj, "file");
                ModExecutionProfile profile = new() {
                    Id = pid,
                    ModId = mod.ModId,
                    Name = GetScalar(pObj, "name") ?? pid,
                    ConfigFile = !string.IsNullOrWhiteSpace(relFile) ? relFile : $"profiles/{pid}.json",
                    ProviderId = GetScalar(pObj, "provider_id") ?? string.Empty,
                    Category = GetScalar(pObj, "category") ?? "general",
                    Status = GetScalar(pObj, "status") ?? "ready",
                    Description = GetScalar(pObj, "description") ?? string.Empty
                };
                if (!string.IsNullOrWhiteSpace(relFile)) {
                    string full = Path.GetFullPath(Path.Combine(modDir, relFile));
                    if (File.Exists(full)) MergeProfileDetailJson(profile, full);
                }

                byId[profile.Id] = profile;
            }
        }

        mod.Profiles.AddRange(byId.Values);
        if (string.IsNullOrWhiteSpace(mod.DefaultProfileId) && mod.Profiles.Count > 0) {
            mod.DefaultProfileId = mod.Profiles[0].Id;
        }
    }

    private static ModExecutionProfile ParseProfileFromIndexEntry(string modId, string profilesDir, JsonElement entry) {
        string file = GetJsonString(entry, "file") ?? string.Empty;
        string id = GetJsonString(entry, "id") ?? Path.GetFileNameWithoutExtension(file);
        ModExecutionProfile profile = new() {
            Id = id,
            ModId = modId,
            Name = GetJsonString(entry, "name") ?? id,
            ConfigFile = string.IsNullOrWhiteSpace(file) ? $"profiles/{id}.json" : $"profiles/{file.TrimStart('/', '\\')}",
            ProviderId = GetJsonString(entry, "provider_id") ?? string.Empty,
            Category = GetJsonString(entry, "category") ?? "general",
            Status = GetJsonString(entry, "status") ?? "ready",
            Description = GetJsonString(entry, "description") ?? string.Empty
        };

        if (!string.IsNullOrWhiteSpace(file)) {
            string detailPath = Path.GetFullPath(Path.Combine(profilesDir, file));
            if (File.Exists(detailPath)) {
                MergeProfileDetailJson(profile, detailPath);
            }
        }

        return profile;
    }

    private static void MergeProfileDetailJson(ModExecutionProfile profile, string detailPath) {
        using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(detailPath));
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return;

        if (string.IsNullOrWhiteSpace(profile.Id)) {
            profile.Id = GetJsonString(root, "id") ?? Path.GetFileNameWithoutExtension(detailPath);
        }

        string? name = GetJsonString(root, "name");
        if (!string.IsNullOrWhiteSpace(name)) profile.Name = name;

        string? providerId = GetJsonString(root, "provider_id");
        if (!string.IsNullOrWhiteSpace(providerId)) profile.ProviderId = providerId;

        string? category = GetJsonString(root, "category");
        if (!string.IsNullOrWhiteSpace(category)) profile.Category = category;

        string? status = GetJsonString(root, "status");
        if (!string.IsNullOrWhiteSpace(status)) profile.Status = status;

        string? desc = GetJsonString(root, "description");
        if (!string.IsNullOrWhiteSpace(desc)) profile.Description = desc;

        if (root.TryGetProperty("estimated_runtime_sec", out JsonElement estEl) && estEl.TryGetInt32(out int estSec)) {
            profile.EstimatedRuntimeSec = estSec;
        }

        if (root.TryGetProperty("default_ref_media_count", out JsonElement refEl) && refEl.TryGetInt32(out int refCount)) {
            profile.DefaultRefMediaCount = refCount;
        }

        if (root.TryGetProperty("timeout_ms", out JsonElement toEl) && toEl.TryGetInt32(out int toMs) && toMs >= 0) {
            profile.TimeoutMs = toMs;
        }

        if (root.TryGetProperty("input_limits", out JsonElement limEl) && limEl.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty prop in limEl.EnumerateObject()) {
                if (prop.Value.TryGetInt32(out int limVal) && limVal >= 0) {
                    profile.InputLimits[prop.Name] = limVal;
                }
            }
        }

        if (root.TryGetProperty("parameters", out JsonElement paramsEl) && paramsEl.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty prop in paramsEl.EnumerateObject()) {
                profile.Parameters[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? (prop.Value.GetString() ?? string.Empty)
                    : prop.Value.ToString();
            }
        }

        if (root.TryGetProperty("options", out JsonElement optsEl) && optsEl.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty prop in optsEl.EnumerateObject()) {
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                List<string> vals = new();
                foreach (JsonElement v in prop.Value.EnumerateArray()) {
                    string s = v.ValueKind == JsonValueKind.String ? (v.GetString() ?? string.Empty) : v.ToString();
                    if (!string.IsNullOrWhiteSpace(s)) vals.Add(s);
                }

                if (vals.Count > 0) profile.Options[prop.Name] = vals;
            }
        }

        if (root.TryGetProperty("parameter_schemas", out JsonElement schemasEl) && schemasEl.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty prop in schemasEl.EnumerateObject()) {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                JsonElement sObj = prop.Value;
                ModParameterSchema schema = new() {
                    Label = GetJsonString(sObj, "label") ?? prop.Name,
                    ControlType = GetJsonString(sObj, "type") ?? "string",
                    Unit = GetJsonString(sObj, "unit"),
                    Description = GetJsonString(sObj, "description")
                };
                if (sObj.TryGetProperty("min", out JsonElement minEl) && minEl.TryGetDouble(out double minVal)) schema.Min = minVal;
                if (sObj.TryGetProperty("max", out JsonElement maxEl) && maxEl.TryGetDouble(out double maxVal)) schema.Max = maxVal;
                if (sObj.TryGetProperty("step", out JsonElement stepEl) && stepEl.TryGetDouble(out double stepVal)) schema.Step = stepVal;
                if (sObj.TryGetProperty("options", out JsonElement sOpts) && sOpts.ValueKind == JsonValueKind.Array) {
                    foreach (JsonElement ov in sOpts.EnumerateArray()) {
                        string sv = ov.ValueKind == JsonValueKind.String ? (ov.GetString() ?? string.Empty) : ov.ToString();
                        if (!string.IsNullOrWhiteSpace(sv)) schema.Options.Add(sv);
                    }
                }
                if (sObj.TryGetProperty("option_labels", out JsonElement olEl) && olEl.ValueKind == JsonValueKind.Object) {
                    foreach (JsonProperty olProp in olEl.EnumerateObject()) {
                        string lv = olProp.Value.ValueKind == JsonValueKind.String ? (olProp.Value.GetString() ?? string.Empty) : olProp.Value.ToString();
                        if (!string.IsNullOrWhiteSpace(lv)) schema.OptionLabels[olProp.Name] = lv;
                    }
                }

                profile.ParameterSchemas[prop.Name] = schema;
            }
        }
    }

    private static string? GetJsonString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    /// <summary> 硬编码 Core 包：严格对应《节点设计.md》4 大基础节点类 + 常用文件子类型 + 行为节点 </summary>
    public static ModManifest BuildCoreModManifest() {
        return new ModManifest {
            ModId = "core",
            Name = "VibeDream Core 核心原语包",
            Version = "2.0.0",
            Author = "VibeDream",
            Description = "程序本体硬编码支持的 4 大基础容器原语（文字、文件、执行、模块）与行为控制节点。",
            IsCore = true,
            SourceScope = "core",
            Tags = new List<string> { "core", "builtin" },
            Nodes = new List<NodePrototypeManifest> {
                new() {
                    PrototypeId = "core.text",
                    ModId = "core",
                    DisplayName = "文字节点",
                    Description = "收 | 发；支持字体大小调整与双击详细编辑窗口",
                    Category = "基础节点",
                    Extends = NodePrimitiveKind.TextContainer,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#38BDF8"
                },
                new() {
                    PrototypeId = "core.file.text",
                    ModId = "core",
                    DisplayName = "文本文件",
                    Description = "仅发；绑定本地文本文件",
                    Category = "文件节点",
                    Extends = NodePrimitiveKind.FileContainer,
                    PortDirection = PortDirection.OutputOnly,
                    AccentColor = "#60A5FA",
                    AutoMatchExtensions = new List<string> { ".txt", ".md", ".json", ".toml", ".ir", ".cs", ".ts", ".ps1", ".bat" }
                },
                new() {
                    PrototypeId = "core.file.image",
                    ModId = "core",
                    DisplayName = "图片文件",
                    Description = "仅发；本地图片预览",
                    Category = "文件节点",
                    Extends = NodePrimitiveKind.FileContainer,
                    PortDirection = PortDirection.OutputOnly,
                    AccentColor = "#34D399",
                    AutoMatchExtensions = new List<string> { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" }
                },
                new() {
                    PrototypeId = "core.file.video",
                    ModId = "core",
                    DisplayName = "视频文件",
                    Description = "仅发；节点内小窗播放视频",
                    Category = "文件节点",
                    Extends = NodePrimitiveKind.FileContainer,
                    PortDirection = PortDirection.OutputOnly,
                    AccentColor = "#A78BFA",
                    AutoMatchExtensions = new List<string> { ".mp4", ".webm", ".mov", ".mkv" }
                },
                new() {
                    PrototypeId = "core.file.audio",
                    ModId = "core",
                    DisplayName = "音乐文件",
                    Description = "仅发；声波波形预览与播放",
                    Category = "文件节点",
                    Extends = NodePrimitiveKind.FileContainer,
                    PortDirection = PortDirection.OutputOnly,
                    AccentColor = "#FBBF24",
                    AutoMatchExtensions = new List<string> { ".mp3", ".wav", ".ogg", ".flac", ".m4a" }
                },
                new() {
                    PrototypeId = "core.file.folder",
                    ModId = "core",
                    DisplayName = "目录 / 工程根",
                    Description = "绑定本地目录或工程根目录并向执行节点透传目录路径",
                    Category = "文件节点",
                    Extends = NodePrimitiveKind.FileContainer,
                    FlowMode = FlowParadigmKind.PipelineDag,
                    PortDirection = PortDirection.OutputOnly,
                    AccentColor = "#F59E0B",
                    AllowTailAttachment = false
                },
                new() {
                    PrototypeId = "core.execution",
                    ModId = "core",
                    DisplayName = "执行节点",
                    Description = "可配置收|发数量与类型；通过 .bat / .ps1 执行本地 IO，执行后右侧拉出小尾巴",
                    Category = "执行与流程",
                    Extends = NodePrimitiveKind.ExecutionContainer,
                    FlowMode = FlowParadigmKind.PipelineDag,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#4F8CFF",
                    AllowTailAttachment = true,
                    ScriptKind = ExecutionScriptKind.PowerShell,
                    InlineScript = "# 读取上游输入 JSON 并输出处理结果\r\n$inputData = Get-Content -LiteralPath $env:VIBEDREAM_INPUT_JSON -Raw -Encoding UTF8 | ConvertFrom-Json\r\n$summary = \"已接收 $($inputData.inputs.Count) 个输入参数 | 时间: $(Get-Date -Format 'HH:mm:ss')\"\r\n$outObj = @{ outputKind = 'text'; title = '执行产物'; textPreview = $summary }\r\n$outPath = Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'\r\n[System.IO.File]::WriteAllText($outPath, ($outObj | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))\r\nWrite-Output $summary",
                    Slots = new List<ModSlotPrototype> {
                        new() { SlotId = "in_text", Name = "输入文本", Direction = "input", DataType = "String", AcceptTypes = new List<string> { "text", "any" } }
                    }
                },
                new() {
                    PrototypeId = "core.module",
                    ModId = "core",
                    DisplayName = "模块节点",
                    Description = "",
                    Category = "结构与架构",
                    Extends = NodePrimitiveKind.ModuleContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#06B6D4",
                    Expandable = true
                },
                new() {
                    PrototypeId = "core.human_gate",
                    ModId = "core",
                    DisplayName = "人机审批门禁",
                    Description = "支持暂停等待人工通过/打回批注并写回黑板，或一键切换无人值守自动放行",
                    Category = "协同与门禁",
                    Extends = NodePrimitiveKind.HumanGateContainer,
                    FlowMode = FlowParadigmKind.PipelineDag,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#F43F5E",
                    AllowTailAttachment = false
                },
                new() {
                    PrototypeId = "core.group",
                    ModId = "core",
                    DisplayName = "视觉分组框",
                    Description = "阶段泳道与视觉分区容器，支持整体拖拽并让 explain 按阶段分章导出",
                    Category = "结构与架构",
                    Extends = NodePrimitiveKind.GroupContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.None,
                    AccentColor = "#64748B",
                    AllowTailAttachment = false
                },
                new() {
                    PrototypeId = "core.checklist",
                    ModId = "core",
                    DisplayName = "核查清单",
                    Description = "结构化验收/核查清单（实测/模拟/未验/失败），支持逐条批注与一键导出 Markdown",
                    Category = "协同与门禁",
                    Extends = NodePrimitiveKind.ChecklistContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#10B981",
                    AllowTailAttachment = false
                },
                new() {
                    PrototypeId = "core.canvas_portal",
                    ModId = "core",
                    DisplayName = "子画布传送门",
                    Description = "在主画布拓扑中显式指向目标子画布，支持双击钻入与 explain 路径提示",
                    Category = "结构与架构",
                    Extends = NodePrimitiveKind.CanvasPortalContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#8B5CF6",
                    AllowTailAttachment = false
                },
                new() {
                    PrototypeId = "core.behavior",
                    ModId = "core",
                    DisplayName = "条件节点",
                    Description = "兼容旧版行为节点，默认条件分支",
                    Category = "行为树/兼容",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FACC15",
                    DefaultBehaviorKind = BTControlKind.Condition
                },
                // -------- Momos.BehaviorTree 组合节点 (Composite — 5 种) --------
                new() {
                    PrototypeId = "core.bt.sequence",
                    ModId = "core",
                    DisplayName = "顺序 Sequence",
                    Description = "按顺序依次执行子节点，全部成功则成功",
                    Category = "行为树/组合",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#38BDF8",
                    DefaultBehaviorKind = BTControlKind.Sequence
                },
                new() {
                    PrototypeId = "core.bt.selector",
                    ModId = "core",
                    DisplayName = "选择 Selector",
                    Description = "依次尝试子节点，任一成功即返回成功",
                    Category = "行为树/组合",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#34D399",
                    DefaultBehaviorKind = BTControlKind.Selector
                },
                new() {
                    PrototypeId = "core.bt.reactive_sequence",
                    ModId = "core",
                    DisplayName = "响应顺序 ReactiveSequence",
                    Description = "每帧重检前序条件，条件失效立即中止后续",
                    Category = "行为树/组合",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#38BDF8",
                    DefaultBehaviorKind = BTControlKind.ReactiveSequence
                },
                new() {
                    PrototypeId = "core.bt.reactive_selector",
                    ModId = "core",
                    DisplayName = "响应选择 ReactiveSelector",
                    Description = "每帧优先检测高优先级分支并可打断低优分支",
                    Category = "行为树/组合",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#34D399",
                    DefaultBehaviorKind = BTControlKind.ReactiveSelector
                },
                new() {
                    PrototypeId = "core.bt.parallel",
                    ModId = "core",
                    DisplayName = "并行 Parallel",
                    Description = "同时推进全部子节点，按成功/失败策略收敛",
                    Category = "行为树/组合",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#A78BFA",
                    DefaultBehaviorKind = BTControlKind.Parallel
                },
                // -------- Momos.BehaviorTree 修饰节点 (Decorator — 6 种) --------
                new() {
                    PrototypeId = "core.bt.inverter",
                    ModId = "core",
                    DisplayName = "取反 Inverter",
                    Description = "将子节点 Success 与 Failure 结果互换",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Inverter
                },
                new() {
                    PrototypeId = "core.bt.succeeder",
                    ModId = "core",
                    DisplayName = "恒成功 Succeeder",
                    Description = "无论子节点成败均强制返回 Success",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Succeeder
                },
                new() {
                    PrototypeId = "core.bt.failer",
                    ModId = "core",
                    DisplayName = "恒失败 Failer",
                    Description = "无论子节点成败均强制返回 Failure",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Failer
                },
                new() {
                    PrototypeId = "core.bt.repeater",
                    ModId = "core",
                    DisplayName = "重复 Repeater",
                    Description = "按设定次数重复执行单一子节点",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Repeater
                },
                new() {
                    PrototypeId = "core.bt.cooldown",
                    ModId = "core",
                    DisplayName = "冷却 Cooldown",
                    Description = "成功后在冷却时间内拦截再次触发",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Cooldown
                },
                new() {
                    PrototypeId = "core.bt.timeout",
                    ModId = "core",
                    DisplayName = "超时 Timeout",
                    Description = "限定子节点最大允许执行时长",
                    Category = "行为树/修饰",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FB923C",
                    DefaultBehaviorKind = BTControlKind.Timeout
                },
                // -------- Momos.BehaviorTree 叶子节点 (Leaf — 3 种) --------
                new() {
                    PrototypeId = "core.bt.condition",
                    ModId = "core",
                    DisplayName = "条件 Condition",
                    Description = "检测黑板状态或条件表达式，支持 True/False 分支",
                    Category = "行为树/叶子",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#FACC15",
                    DefaultBehaviorKind = BTControlKind.Condition
                },
                new() {
                    PrototypeId = "core.bt.action",
                    ModId = "core",
                    DisplayName = "动作 Action",
                    Description = "执行具体操作或写入黑板键值",
                    Category = "行为树/叶子",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#2DD4BF",
                    DefaultBehaviorKind = BTControlKind.Action
                },
                new() {
                    PrototypeId = "core.bt.subtree",
                    ModId = "core",
                    DisplayName = "子树 SubTree",
                    Description = "引用并复用同工作区中的其他子画布行为树",
                    Category = "行为树/叶子",
                    Extends = NodePrimitiveKind.BehaviorContainer,
                    FlowMode = FlowParadigmKind.BehaviorTree,
                    PortDirection = PortDirection.InputOutput,
                    AccentColor = "#F472B6",
                    DefaultBehaviorKind = BTControlKind.SubTree
                }
            }
        };
    }
}
