using System.Security.Cryptography;

namespace VibeDream.Core.Workspace;

/// <summary> 路径防穿越守卫与 SHA-256 文件哈希脏校验门面 </summary>
public static class FileHashWatchHelper {
    public static bool IsPathInsideRoot(string rootDir, string candidatePath) {
        string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          + Path.DirectorySeparatorChar;
        string fullCandidate = Path.GetFullPath(candidatePath);
        return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fullCandidate + Path.DirectorySeparatorChar, fullRoot, StringComparison.OrdinalIgnoreCase);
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
