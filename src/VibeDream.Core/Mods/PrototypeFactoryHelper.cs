using VibeDream.Core.IR;

namespace VibeDream.Core.Mods;

/// <summary> 一级门面：根据原型清单实例化多态节点，并根据本地文件扩展名自动嗅探 FileContainer 子类型 </summary>
public static class PrototypeFactoryHelper {
    public static FileMediaSubKind InferFileSubKind(string? filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) {
            return FileMediaSubKind.Generic;
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch {
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" => FileMediaSubKind.Image,
            ".mp4" or ".webm" or ".mov" or ".mkv" => FileMediaSubKind.Video,
            ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" => FileMediaSubKind.Audio,
            ".cs" or ".ts" or ".tsx" or ".js" or ".py" or ".cpp" or ".h" => FileMediaSubKind.Code,
            ".txt" or ".md" or ".json" or ".toml" or ".ini" or ".ir" or ".ps1" or ".bat" => FileMediaSubKind.Text,
            _ => FileMediaSubKind.Generic
        };
    }

    public static string InferCorePrototypeByExtension(string? filePath) {
        return InferFileSubKind(filePath) switch {
            FileMediaSubKind.Image => "core.file.image",
            FileMediaSubKind.Video => "core.file.video",
            FileMediaSubKind.Audio => "core.file.audio",
            _ => "core.file.text"
        };
    }

    public static CanvasNodeIR CreateNodeFromPrototype(
        NodePrototypeManifest proto,
        double x,
        double y,
        string? customTitle = null) {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string nodeId = "node_" + Guid.NewGuid().ToString("N")[..10];

        FileMediaSubKind fileSubKind = proto.PrototypeId switch {
            "core.file.image" => FileMediaSubKind.Image,
            "core.file.video" => FileMediaSubKind.Video,
            "core.file.audio" => FileMediaSubKind.Audio,
            "core.file.text" => FileMediaSubKind.Text,
            "core.file.folder" => FileMediaSubKind.Folder,
            _ => FileMediaSubKind.Generic
        };

        (double width, double height) = proto.Extends switch {
            NodePrimitiveKind.TextContainer => (280.0, 220.0),
            NodePrimitiveKind.FileContainer when fileSubKind == FileMediaSubKind.Audio => (356.0, 160.0),
            NodePrimitiveKind.FileContainer when fileSubKind == FileMediaSubKind.Video => (356.0, 200.0),
            NodePrimitiveKind.FileContainer when fileSubKind == FileMediaSubKind.Image => (240.0, 200.0),
            NodePrimitiveKind.FileContainer when fileSubKind == FileMediaSubKind.Folder => (300.0, 180.0),
            NodePrimitiveKind.FileContainer => (280.0, 200.0),
            NodePrimitiveKind.ExecutionContainer => (356.0, 200.0),
            NodePrimitiveKind.ModuleContainer => (280.0, 200.0),
            NodePrimitiveKind.BehaviorContainer => (256.0, 130.0),
            NodePrimitiveKind.HumanGateContainer => (320.0, 210.0),
            NodePrimitiveKind.GroupContainer => (560.0, 360.0),
            NodePrimitiveKind.ChecklistContainer => (340.0, 250.0),
            NodePrimitiveKind.CanvasPortalContainer => (280.0, 140.0),
            _ => (280.0, 200.0)
        };

        CanvasNodeIR node = new() {
            NodeId = nodeId,
            ModId = proto.ModId,
            PrototypeId = proto.PrototypeId,
            PrimitiveKind = proto.Extends,
            FileSubKind = fileSubKind,
            FlowMode = proto.FlowMode,
            PortDirection = proto.Extends == NodePrimitiveKind.FileContainer
                ? PortDirection.OutputOnly
                : proto.PortDirection,
            Title = string.IsNullOrWhiteSpace(customTitle) ? proto.DisplayName : customTitle.Trim(),
            Summary = proto.Description,
            TextContent = string.Empty,
            X = Math.Round(x),
            Y = Math.Round(y),
            Width = width,
            Height = height,
            AccentColor = proto.AccentColor,
            FontSize = 13,
            CreatedAtMs = now,
            UpdatedAtMs = now
        };

        for (int i = 0; i < proto.Slots.Count; i++) {
            ModSlotPrototype s = proto.Slots[i];
            bool allowIn = !string.Equals(s.Direction, "output", StringComparison.OrdinalIgnoreCase);
            bool allowOut = !string.Equals(s.Direction, "input", StringComparison.OrdinalIgnoreCase);
            node.Slots.Add(new NodeSlotIR {
                SlotId = s.SlotId,
                Name = s.Name,
                DataType = s.DataType,
                ValuePreview = s.DefaultValue,
                Widget = s.Widget,
                Tags = new Dictionary<string, string>(s.Tags, StringComparer.Ordinal),
                AllowInput = allowIn,
                AllowOutput = allowOut,
                AcceptTypes = new List<string>(s.AcceptTypes),
                PreferredEdgeSemantic = s.EdgeSemantic
            });
        }

        if (proto.Extends == NodePrimitiveKind.ExecutionContainer) {
            node.Execution = new ExecutionSpecIR {
                ScriptKind = proto.ScriptKind,
                ScriptContent = proto.InlineScript ?? string.Empty,
                ScriptFilePath = proto.ScriptRelativePath,
                ModelPresetId = !string.IsNullOrWhiteSpace(proto.DefaultProfileId) ? proto.DefaultProfileId : "default",
                TimeoutMs = proto.TimeoutMs >= 0 ? proto.TimeoutMs : 30000
            };
        }
        else if (proto.Extends == NodePrimitiveKind.ModuleContainer && node.Slots.Count == 0) {
            ConfigIR.IR starterIr = ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
            node.Slots = ConfigIRModuleBridge.ExtractModuleSlots(starterIr);
        }
        else if (proto.Extends == NodePrimitiveKind.BehaviorContainer) {
            BTControlKind kind = proto.DefaultBehaviorKind ?? BTControlKind.Condition;
            node.Behavior = CreateDefaultBehaviorSpec(kind);
        }
        else if (proto.Extends == NodePrimitiveKind.HumanGateContainer) {
            node.HumanGate = new HumanGateSpecIR {
                GateMode = "pause_for_human",
                ApprovalStatus = "pending",
                WriteBlackboardKey = "human_gate_passed",
                PromptSummary = "请审阅上游输出后选择「通过」或「打回」并可附带批注。"
            };
        }
        else if (proto.Extends == NodePrimitiveKind.GroupContainer) {
            node.Group = new GroupSpecIR {
                FillColor = "rgba(56, 189, 248, 0.08)",
                StageTag = "阶段分区"
            };
        }
        else if (proto.Extends == NodePrimitiveKind.ChecklistContainer) {
            node.Checklist = new List<ChecklistItemIR> {
                new() { Id = "chk_1", Text = "核心功能主流程已亲验通过", Status = "todo", Note = string.Empty },
                new() { Id = "chk_2", Text = "性能指标与 0 报错门禁达标", Status = "todo", Note = string.Empty }
            };
        }
        else if (proto.Extends == NodePrimitiveKind.CanvasPortalContainer) {
            node.TargetCanvasId = string.Empty;
        }

        return node;
    }

    private static BehaviorSpecIR CreateDefaultBehaviorSpec(BTControlKind kind) {
        return kind switch {
            BTControlKind.Sequence => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "按顺序依次执行全部子节点" },
            BTControlKind.Selector => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "依次尝试子节点，首胜即止" },
            BTControlKind.ReactiveSequence => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "每帧重检前序条件并按序执行" },
            BTControlKind.ReactiveSelector => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "高优分支就绪时打断低优分支" },
            BTControlKind.Parallel => new BehaviorSpecIR {
                ControlKind = kind,
                IntentExpression = "并行推进所有子节点",
                ParallelSuccessPolicy = BTParallelPolicy.RequireAll,
                ParallelFailPolicy = BTParallelPolicy.RequireOne
            },
            BTControlKind.Inverter => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "反转子节点 Success/Failure 结果" },
            BTControlKind.Succeeder => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "强制包装为 Success" },
            BTControlKind.Failer => new BehaviorSpecIR { ControlKind = kind, IntentExpression = "强制包装为 Failure" },
            BTControlKind.Repeater => new BehaviorSpecIR {
                ControlKind = kind,
                IntentExpression = "循环重复执行子节点",
                RepeatCount = 3,
                MaxStepsPerTick = 64
            },
            BTControlKind.Cooldown => new BehaviorSpecIR {
                ControlKind = kind,
                IntentExpression = "冷却门控：冷却期内拦截执行",
                DurationSec = 5.0
            },
            BTControlKind.Timeout => new BehaviorSpecIR {
                ControlKind = kind,
                IntentExpression = "超时中止：超过时限强制失败",
                DurationSec = 10.0
            },
            BTControlKind.Action => new BehaviorSpecIR {
                ControlKind = kind,
                OpName = "SetReady",
                IntentExpression = "执行动作并写入黑板",
                WriteBlackboardKey = "done",
                WriteBlackboardValue = "true"
            },
            BTControlKind.SubTree => new BehaviorSpecIR {
                ControlKind = kind,
                IntentExpression = "调用同工作区子画布行为树",
                SubTreeId = string.Empty
            },
            _ => new BehaviorSpecIR {
                ControlKind = BTControlKind.Condition,
                OpName = "CheckReady",
                IntentExpression = "检查黑板 ready == true",
                BlackboardKey = "ready",
                CompareOp = "eq",
                CompareValue = "true"
            }
        };
    }
}
