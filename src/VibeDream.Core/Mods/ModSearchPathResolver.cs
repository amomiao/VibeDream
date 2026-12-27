namespace VibeDream.Core.Mods;

/// <summary>
/// 统一 Desktop 与 CLI 的模组搜索路径解析器：
/// - 内置共享 mods 目录（索引 0，sourceScope="builtin"）
/// - 用户文档 mods 目录 %USERPROFILE%/Documents/VibeDream/mods（索引 1，sourceScope="user"，同名模组/模板高优先级覆盖）
/// </summary>
public static class ModSearchPathResolver {
    /// <summary> 返回用户级模组目录（默认 %USERPROFILE%/Documents/VibeDream/mods） </summary>
    public static string ResolveDefaultUserModsDir(string? customDataRootDir = null) {
        if (!string.IsNullOrWhiteSpace(customDataRootDir)) {
            return Path.GetFullPath(Path.Combine(customDataRootDir, "mods"));
        }

        string? envDataRoot = Environment.GetEnvironmentVariable("VIBEDREAM_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(envDataRoot)) {
            return Path.GetFullPath(Path.Combine(envDataRoot, "mods"));
        }

        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(docs)) {
            return Path.GetFullPath(Path.Combine(docs, "VibeDream", "mods"));
        }

        return Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VibeDream",
            "mods"));
    }

    /// <summary> 解析共享内置 mods 根目录（优先显式参数 -> VIBEDREAM_MODS_DIR -> Desktop 共享目录 -> 当前/上级目录） </summary>
    public static string ResolveBuiltinModsDir(string? explicitModsDir = null) {
        if (!string.IsNullOrWhiteSpace(explicitModsDir)) {
            return Path.GetFullPath(explicitModsDir);
        }

        string? envMods = Environment.GetEnvironmentVariable("VIBEDREAM_MODS_DIR");
        if (!string.IsNullOrWhiteSpace(envMods) && Directory.Exists(envMods)) {
            return Path.GetFullPath(envMods);
        }

        string baseDir = AppContext.BaseDirectory;
        List<string> candidates = new() {
            Path.GetFullPath(Path.Combine(baseDir, "..", "VibeDreamDesktop", "mods")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "dist", "VibeDreamDesktop", "mods")),
            Path.GetFullPath(Path.Combine(baseDir, "mods")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "mods"))
        };

        // 向上最多回溯 6 层寻找仓库根 mods/
        string probe = baseDir;
        for (int i = 0; i < 6; i++) {
            DirectoryInfo? parent = Directory.GetParent(probe);
            if (parent == null) break;
            probe = parent.FullName;
            candidates.Add(Path.GetFullPath(Path.Combine(probe, "mods")));
        }

        foreach (string candidate in candidates) {
            if (Directory.Exists(candidate)) {
                return candidate;
            }
        }

        return Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "mods"));
    }

    /// <summary>
    /// 返回按加载优先级排序且去重的模组扫描根列表：[内置 mods 目录, 用户 Documents/VibeDream/mods 目录]。
    /// 后加载的用户目录自动高优先级覆盖内置同名模组/模板。
    /// </summary>
    public static string[] ResolveSearchRoots(
        string? explicitBuiltinModsDir = null,
        string? explicitUserModsDir = null,
        bool includeUserMods = true) {
        List<string> roots = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        void AddIfUnique(string? dir) {
            if (string.IsNullOrWhiteSpace(dir)) return;
            string normalized = Path.GetFullPath(dir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (seen.Add(normalized)) {
                roots.Add(normalized);
            }
        }

        AddIfUnique(ResolveBuiltinModsDir(explicitBuiltinModsDir));
        if (includeUserMods) {
            string userDir = !string.IsNullOrWhiteSpace(explicitUserModsDir)
                ? explicitUserModsDir
                : ResolveDefaultUserModsDir();
            AddIfUnique(userDir);
        }

        return roots.ToArray();
    }
}
