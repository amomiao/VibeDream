using System.Text;
using ConfigIR.Core;
using ConfigIR.Helpr;
using VibeDream.Core.Helpers;

namespace VibeDream.Core.IR;

/// <summary>
/// 一级静态门面：将原生 ConfigIR (<see cref="ConfigIR.IR"/>) 与模块节点 (<see cref="NodePrimitiveKind.ModuleContainer"/>)
/// 的“文本大头 + 矮窄小条目”结构进行双向无损映射。
/// </summary>
public static class ConfigIRModuleBridge {
    public const string TagPort = "vibe.port";
    public const string TagEdgeSemantic = "vibe.edgeSemantic";
    public const string TagSummary = "vibe.summary";

    /// <summary> 解析 .ir / .toml / .json / .ini 等 ConfigIR 支持的任意配置文件 </summary>
    public static bool TryParseFromFile(string filePath, out ConfigIR.IR? ir, out string error) {
        ir = null;
        error = string.Empty;
        if (!File.Exists(filePath)) {
            error = $"文件不存在: {filePath}";
            return false;
        }

        string ext = Path.GetExtension(filePath);
        string content = VibeJsonDefaults.ReadTextUtf8(filePath);
        if (string.Equals(ext, ".ir", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".irt", StringComparison.OrdinalIgnoreCase)) {
            if (ConfigIR.IR.TryParse(content, out ConfigIR.IR? parsed) && parsed != null) {
                ir = parsed;
                return true;
            }

            error = "ConfigIR .ir 冷数据解析失败，请检查 #Tag / #Main 语法。";
            return false;
        }

        if (IRHelper.TryGetIR(ext, content, out ConfigIR.IR? adapted) && adapted != null) {
            ir = adapted;
            return true;
        }

        error = $"ConfigIR 暂不支持扩展名 '{ext}' 或内容格式有误。";
        return false;
    }

    /// <summary> 从 .ir 文本直接解析 </summary>
    public static bool TryParseIrText(string irText, out ConfigIR.IR? ir, out string error) {
        ir = null;
        error = string.Empty;
        if (ConfigIR.IR.TryParse(irText, out ConfigIR.IR? parsed) && parsed != null) {
            ir = parsed;
            return true;
        }

        error = "无效的 ConfigIR 文本格式。";
        return false;
    }

    /// <summary>
    /// 从模块条目清单构造标准 ConfigIR .ir 冷数据文本并解析校验，
    /// 保证严格遵循六大 NodeTypeFlag (Null/Boolean/Number/String/Object/Array)。
    /// </summary>
    public static ConfigIR.IR BuildIrFromModuleSlots(string moduleName, IReadOnlyList<NodeSlotIR> slots) {
        StringBuilder tagSb = new();
        StringBuilder mainSb = new();

        string rootPath = "Object:\"\"";
        tagSb.AppendLine("#Tag");
        tagSb.AppendLine($"{rootPath}::@ir.sourceFormat = \"Unknown\"");
        if (!string.IsNullOrWhiteSpace(moduleName)) {
            tagSb.AppendLine($"{rootPath}::{TagSummary} = \"{EscapeTagValue(moduleName)}\"");
        }

        mainSb.AppendLine("#Main");
        mainSb.AppendLine($"{rootPath} = @container");

        HashSet<string> usedKeys = new(StringComparer.Ordinal);
        for (int i = 0; i < slots.Count; i++) {
            NodeSlotIR slot = slots[i];
            NodeTypeFlag typeFlag = ParseNodeTypeFlag(slot.DataType);
            string key = string.IsNullOrWhiteSpace(slot.Name) ? $"member_{i + 1}" : slot.Name.Trim();
            key = SanitizeColdKey(key);
            if (!usedKeys.Add(key)) {
                key = $"{key}_{i + 1}";
                usedKeys.Add(key);
            }

            string nodePath = $"{rootPath}>{typeFlag}:\"{key}\"";
            string portMode = (slot.AllowInput, slot.AllowOutput) switch {
                (true, true) => "inout",
                (true, false) => "in",
                (false, true) => "out",
                _ => "none"
            };
            tagSb.AppendLine($"{nodePath}::{TagPort} = \"{portMode}\"");
            if (slot.PreferredEdgeSemantic == EdgeSemanticKind.TypeAssociation) {
                tagSb.AppendLine($"{nodePath}::{TagEdgeSemantic} = \"TypeAssociation\"");
            }

            if (typeFlag == NodeTypeFlag.Object || typeFlag == NodeTypeFlag.Array) {
                mainSb.AppendLine($"{nodePath} = @container");
            }
            else {
                string literal = FormatDefaultScalar(typeFlag, slot.ValuePreview);
                mainSb.AppendLine($"{nodePath} = {literal}");
            }
        }

        string irText = tagSb + Environment.NewLine + mainSb;
        return ConfigIR.IR.Parse(irText);
    }

    /// <summary> 将 ConfigIR.IR 的根节点直接子项提取为模块节点的“矮窄小条目”集合 </summary>
    public static List<NodeSlotIR> ExtractModuleSlots(ConfigIR.IR ir) {
        List<NodeSlotIR> result = new();
        if (ir.Root?.Children == null) {
            return result;
        }

        for (int i = 0; i < ir.Root.Children.Length; i++) {
            ConfigIR.IR.Node child = ir.Root.Children[i];
            string portTag = child.GetTag(TagPort) ?? "inout";
            bool allowIn = portTag is "in" or "inout";
            bool allowOut = portTag is "out" or "inout";

            string? semanticTag = child.GetTag(TagEdgeSemantic);
            EdgeSemanticKind edgeSemantic =
                string.Equals(semanticTag, "TypeAssociation", StringComparison.OrdinalIgnoreCase)
                || child.Type == NodeTypeFlag.Object
                || child.Type == NodeTypeFlag.Array
                    ? EdgeSemanticKind.TypeAssociation
                    : EdgeSemanticKind.Normal;

            string preview = child.Type is NodeTypeFlag.Object or NodeTypeFlag.Array
                ? $"({child.Children?.Length ?? 0} 项)"
                : (child.HasValue ? (child.Value ?? "null") : "<unset>");

            result.Add(new NodeSlotIR {
                SlotId = $"ir_{i}_{child.Key}",
                Name = string.IsNullOrEmpty(child.Key) ? $"item_{i}" : child.Key,
                DataType = child.Type.ToString(),
                ValuePreview = preview,
                ConfigIrPath = child.Path,
                AllowInput = allowIn,
                AllowOutput = allowOut,
                PreferredEdgeSemantic = edgeSemantic
            });
        }

        return result;
    }

    /// <summary> 按 ConfigIR Path 修改标量值并返回更新后的冷数据文本 </summary>
    public static bool TryUpdateScalarValue(ConfigIR.IR ir, string path, string value, out string error) {
        return ir.TrySetValue(path, value, out error);
    }

    /// <summary> 创建自带示范六大基础类型 (Object/Array/String/Number/Boolean/Null) 的默认模块 IR </summary>
    public static ConfigIR.IR CreateStarterClassModuleIR(string className) {
        List<NodeSlotIR> starterSlots = new() {
            new NodeSlotIR { Name = "Id", DataType = "String", ValuePreview = "entity_001", AllowInput = true, AllowOutput = true },
            new NodeSlotIR { Name = "Health", DataType = "Number", ValuePreview = "100", AllowInput = true, AllowOutput = true },
            new NodeSlotIR { Name = "IsActive", DataType = "Boolean", ValuePreview = "true", AllowInput = true, AllowOutput = true },
            new NodeSlotIR { Name = "Config", DataType = "Object", AllowInput = true, AllowOutput = true, PreferredEdgeSemantic = EdgeSemanticKind.TypeAssociation },
            new NodeSlotIR { Name = "Tags", DataType = "Array", AllowInput = true, AllowOutput = true, PreferredEdgeSemantic = EdgeSemanticKind.TypeAssociation },
            new NodeSlotIR { Name = "ParentRef", DataType = "Null", ValuePreview = "null", AllowInput = true, AllowOutput = true }
        };
        return BuildIrFromModuleSlots(className, starterSlots);
    }

    public static NodeTypeFlag ParseNodeTypeFlag(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) {
            return NodeTypeFlag.String;
        }

        if (Enum.TryParse(raw.Trim(), ignoreCase: true, out NodeTypeFlag parsed)) {
            return parsed;
        }

        return raw.Trim().ToLowerInvariant() switch {
            "bool" => NodeTypeFlag.Boolean,
            "int" or "float" or "double" => NodeTypeFlag.Number,
            "list" or "array" => NodeTypeFlag.Array,
            "obj" or "object" or "class" or "struct" => NodeTypeFlag.Object,
            "null" => NodeTypeFlag.Null,
            _ => NodeTypeFlag.String
        };
    }

    private static string FormatDefaultScalar(NodeTypeFlag type, string? raw) {
        if (type == NodeTypeFlag.Null) {
            return "null";
        }

        if (type == NodeTypeFlag.Boolean) {
            return string.Equals(raw?.Trim(), "false", StringComparison.OrdinalIgnoreCase) ? "false" : "true";
        }

        if (type == NodeTypeFlag.Number) {
            if (!string.IsNullOrWhiteSpace(raw) && double.TryParse(raw.Trim(), out double num) && !double.IsNaN(num) && !double.IsInfinity(num)) {
                return raw.Trim();
            }

            return "0";
        }

        // String: base64 wrap if contains quotes/newlines/reserved words
        string s = raw ?? string.Empty;
        if (s == "null" || s == "@container" || s.StartsWith("@b64:", StringComparison.Ordinal)
            || s != s.Trim() || s.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0) {
            return "@b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        }

        return s;
    }

    private static string SanitizeColdKey(string key) {
        return key
            .Replace("\"", "_")
            .Replace(">", "_")
            .Replace("=", "_")
            .Replace(":", "_")
            .Replace("\r", string.Empty)
            .Replace("\n", string.Empty)
            .Trim();
    }

    private static string EscapeTagValue(string value) {
        if (value.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0 || value != value.Trim()) {
            return "@b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        return value;
    }
}
