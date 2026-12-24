using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VibeDream.Core.Helpers;

/// <summary> 全局 JSON 序列化契约与无 BOM UTF-8 文件读写门面 </summary>
public static class VibeJsonDefaults {
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions Options = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    public static void WriteTextAtomic(string filePath, string content) {
        string full = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) {
            Directory.CreateDirectory(dir);
        }

        string tempPath = full + ".tmp." + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(tempPath, content, Utf8NoBom);
        File.Move(tempPath, full, overwrite: true);
    }

    public static string ReadTextUtf8(string filePath) => File.ReadAllText(filePath, Utf8NoBom);
}
