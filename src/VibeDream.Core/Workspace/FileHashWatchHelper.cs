using System.IO.Compression;
using System.Security.Cryptography;

namespace VibeDream.Core.Workspace;

/// <summary> 路径防穿越守卫、ZIP 解压限额与 SHA-256 文件哈希脏校验门面 </summary>
public static class FileHashWatchHelper {
    public const int MaxZipEntryCount = 2000;
    public const long MaxZipSingleFileBytes = 100L * 1024 * 1024; // 100 MB
    public const long MaxZipTotalBytes = 500L * 1024 * 1024;      // 500 MB

    public static bool IsPathInsideRoot(string rootDir, string candidatePath) {
        string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          + Path.DirectorySeparatorChar;
        string fullCandidate = Path.GetFullPath(candidatePath);
        return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fullCandidate + Path.DirectorySeparatorChar, fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断路径是否允许受控只读访问：必须位于 workspaceRoot 内，或位于显式授权的 allowedReadOnlyRoots 白名单目录内。
    /// 写操作与脚本执行必须继续使用 <see cref="IsPathInsideRoot"/>。
    /// </summary>
    public static bool IsPathAllowedForRead(
        string workspaceRoot,
        IEnumerable<string>? allowedReadOnlyRoots,
        string candidatePath) {
        if (string.IsNullOrWhiteSpace(candidatePath)) return false;
        string fullCandidate = Path.GetFullPath(candidatePath);
        if (!string.IsNullOrWhiteSpace(workspaceRoot) && IsPathInsideRoot(workspaceRoot, fullCandidate)) {
            return true;
        }

        if (allowedReadOnlyRoots != null) {
            foreach (string root in allowedReadOnlyRoots) {
                if (!string.IsNullOrWhiteSpace(root) && IsPathInsideRoot(root, fullCandidate)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 按可选切片锚点提取文本片段：
    /// - 行段切片：#L10-L80 或 #L42（1-based，含首尾行）
    /// - Markdown 标题切片：#二级标题（截取该标题至下一同级/更高级标题之间内容）
    /// </summary>
    public static string ExtractContentSlice(string fullText, string? sliceAnchor) {
        if (string.IsNullOrEmpty(fullText) || string.IsNullOrWhiteSpace(sliceAnchor)) {
            return fullText;
        }

        string anchor = sliceAnchor.Trim();
        if (anchor.StartsWith('#')) anchor = anchor[1..].Trim();
        if (string.IsNullOrWhiteSpace(anchor)) return fullText;

        string[] lines = fullText.Replace("\r\n", "\n").Split('\n');

        // 1. #L10-L80 or #L10
        System.Text.RegularExpressions.Match lineMatch =
            System.Text.RegularExpressions.Regex.Match(anchor, @"^L(\d+)(?:\s*-\s*L?(\d+))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (lineMatch.Success) {
            int start = int.Parse(lineMatch.Groups[1].Value);
            int end = lineMatch.Groups[2].Success ? int.Parse(lineMatch.Groups[2].Value) : start;
            if (start < 1) start = 1;
            if (end < start) end = start;
            if (start > lines.Length) return string.Empty;
            int count = Math.Min(end, lines.Length) - start + 1;
            return string.Join(Environment.NewLine, lines.Skip(start - 1).Take(count));
        }

        // 2. Markdown heading slice: #标题文本
        int hitIdx = -1;
        int hitLevel = 0;
        for (int i = 0; i < lines.Length; i++) {
            string trimmed = lines[i].TrimStart();
            if (!trimmed.StartsWith('#')) continue;
            int level = 0;
            while (level < trimmed.Length && trimmed[level] == '#') level++;
            if (level == 0 || level > 6 || level >= trimmed.Length || trimmed[level] != ' ') continue;
            string headingText = trimmed[(level + 1)..].Trim();
            if (string.Equals(headingText, anchor, StringComparison.OrdinalIgnoreCase)
                || headingText.Contains(anchor, StringComparison.OrdinalIgnoreCase)) {
                hitIdx = i;
                hitLevel = level;
                break;
            }
        }

        if (hitIdx < 0) return fullText;

        int endIdx = lines.Length;
        for (int i = hitIdx + 1; i < lines.Length; i++) {
            string trimmed = lines[i].TrimStart();
            if (!trimmed.StartsWith('#')) continue;
            int level = 0;
            while (level < trimmed.Length && trimmed[level] == '#') level++;
            if (level > 0 && level <= hitLevel && level < trimmed.Length && trimmed[level] == ' ') {
                endIdx = i;
                break;
            }
        }

        return string.Join(Environment.NewLine, lines.Skip(hitIdx).Take(endIdx - hitIdx)).TrimEnd();
    }

    /// <summary> 流式限额解压单个 ZIP 条目（防御高压缩比 Zip Bomb 耗尽磁盘/内存） </summary>
    public static void ExtractZipEntryBounded(
        ZipArchiveEntry entry,
        string fullDestPath,
        ref long cumulativeBytes,
        long maxSingleFileBytes = MaxZipSingleFileBytes,
        long maxTotalBytes = MaxZipTotalBytes) {
        string? dir = Path.GetDirectoryName(fullDestPath);
        if (!string.IsNullOrEmpty(dir)) {
            Directory.CreateDirectory(dir);
        }

        byte[] buffer = new byte[81920];
        long entryBytes = 0;
        using Stream src = entry.Open();
        using FileStream dst = new(fullDestPath, FileMode.Create, FileAccess.Write, FileShare.None);
        int read;
        while ((read = src.Read(buffer, 0, buffer.Length)) > 0) {
            entryBytes += read;
            cumulativeBytes += read;
            if (entryBytes > maxSingleFileBytes) {
                throw new InvalidOperationException(
                    $"ZIP 条目 '{entry.FullName}' 解压体积超过单文件上限 ({maxSingleFileBytes / (1024 * 1024)} MB)。");
            }

            if (cumulativeBytes > maxTotalBytes) {
                throw new InvalidOperationException(
                    $"ZIP 解压总体积超过安全上限 ({maxTotalBytes / (1024 * 1024)} MB)，已中止解压。");
            }

            dst.Write(buffer, 0, read);
        }
    }

    public static string SanitizeFileName(string rawName, string fallback = "unnamed") {
        if (string.IsNullOrWhiteSpace(rawName)) {
            return fallback;
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = rawName.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++) {
            if (Array.IndexOf(invalid, chars[i]) >= 0) {
                chars[i] = '_';
            }
        }

        string cleaned = new string(chars).Trim('.');
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    public static string ComputeFileSha256(string filePath) {
        using FileStream fs = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeBytesSha256(byte[] data) {
        byte[] hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
