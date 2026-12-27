using System.Text.Json;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;

namespace VibeDream.Core.Workspace;

/// <summary>
/// 批量原子建图 (graph apply) 与分组感知自动排版 (layout auto) 辅助门面。
/// 面向 AI Agent 高效生成无重叠的大型架构/文档画布。
/// </summary>
public static class CanvasLayoutAndPatchHelper {
    public sealed class PatchApplyResult {
        public int AddedNodes { get; set; }
        public int UpdatedNodes { get; set; }
        public int DeletedNodes { get; set; }
        public int AddedEdges { get; set; }
        public int DeletedEdges { get; set; }
        public Dictionary<string, string> RefToNodeId { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// 原子应用 JSON 补丁包到当前激活画布并一次性落盘。
    /// 支持字段：allowedReadOnlyRoots[] / addNodes[] / updateNodes[] / deleteNodes[] / addEdges[] / deleteEdges[]。
    /// </summary>
    public static PatchApplyResult ApplyGraphPatch(
        WorkspaceOpenResult ws,
        ModRegistryController mods,
        WorkspaceArchiveController archive,
        string patchJson) {
        PatchApplyResult result = ApplyGraphPatchInMemory(ws.Graph, ws.Manifest, ws.RootDir, mods, archive, patchJson);
        archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        return result;
    }

    /// <summary>
    /// 在内存态原子应用 JSON 补丁包（不直接触发磁盘 SaveWorkspace，供执行驱动与 CLI 统一持久化）。
    /// 支持 upsertBySourceRef 幂等刷新已有节点并保留其画布坐标、slots 批量同步、连线去重与可选 autoLayout。
    /// </summary>
    public static PatchApplyResult ApplyGraphPatchInMemory(
        CanvasGraphIR graph,
        VibeProjectManifest manifest,
        string workspaceRoot,
        ModRegistryController mods,
        WorkspaceArchiveController archive,
        string patchJson) {
        PatchApplyResult result = new();
        using JsonDocument doc = JsonDocument.Parse(patchJson);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) {
            throw new InvalidOperationException("graph patch 必须是 JSON 对象。");
        }

        // 1. Optional allowedReadOnlyRoots
        if (root.TryGetProperty("allowedReadOnlyRoots", out JsonElement rootsEl) && rootsEl.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement r in rootsEl.EnumerateArray()) {
                string? dir = r.GetString();
                if (!string.IsNullOrWhiteSpace(dir)) {
                    string full = Path.GetFullPath(dir);
                    if (!manifest.AllowedReadOnlyRoots.Contains(full, StringComparer.OrdinalIgnoreCase)) {
                        manifest.AllowedReadOnlyRoots.Add(full);
                    }
                }
            }
        }

        // 2. Delete edges / nodes first if specified
        if (root.TryGetProperty("deleteEdges", out JsonElement delEdgesEl) && delEdgesEl.ValueKind == JsonValueKind.Array) {
            HashSet<string> delIds = delEdgesEl.EnumerateArray()
                .Select(e => e.GetString())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .ToHashSet(StringComparer.Ordinal);
            result.DeletedEdges = graph.Edges.RemoveAll(e => delIds.Contains(e.EdgeId));
        }

        if (root.TryGetProperty("deleteNodes", out JsonElement delNodesEl) && delNodesEl.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement dn in delNodesEl.EnumerateArray()) {
                string? sel = dn.GetString();
                CanvasNodeIR? target = ResolveNode(graph, sel, result.RefToNodeId);
                if (target != null) {
                    graph.Nodes.Remove(target);
                    graph.Edges.RemoveAll(e => e.SourceNodeId == target.NodeId || e.TargetNodeId == target.NodeId);
                    result.DeletedNodes++;
                }
            }
        }

        // 3. Add or upsert nodes
        if (root.TryGetProperty("addNodes", out JsonElement addNodesEl) && addNodesEl.ValueKind == JsonValueKind.Array) {
            int autoIdx = 0;
            foreach (JsonElement item in addNodesEl.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? refKey = GetString(item, "refKey") ?? GetString(item, "id");
                bool upsertBySourceRef = item.TryGetProperty("upsertBySourceRef", out JsonElement upEl)
                    && upEl.ValueKind == JsonValueKind.True;
                string? srcRef = GetString(item, "sourceRef");

                if (upsertBySourceRef && !string.IsNullOrWhiteSpace(srcRef)) {
                    CanvasNodeIR? existing = graph.Nodes.FirstOrDefault(n =>
                        string.Equals(n.SourceRef, srcRef, StringComparison.OrdinalIgnoreCase));
                    if (existing != null) {
                        double keepX = existing.X;
                        double keepY = existing.Y;
                        ApplyJsonNodePatch(existing, item, manifest);
                        existing.X = keepX;
                        existing.Y = keepY;
                        existing.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        if (existing.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                            PersistModuleNodeIr(existing, item, workspaceRoot, archive);
                        }
                        result.UpdatedNodes++;
                        if (!string.IsNullOrWhiteSpace(refKey)) {
                            result.RefToNodeId[refKey] = existing.NodeId;
                        }
                        continue;
                    }
                }

                string protoId = GetString(item, "prototypeId") ?? GetString(item, "proto") ?? "core.text";
                if (!mods.TryGetPrototype(protoId, manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    throw new InvalidOperationException($"原型 '{protoId}' 不可用（请先启用所属模组）。");
                }

                double x = GetDouble(item, "x") ?? (80 + (autoIdx % 4) * 340);
                double y = GetDouble(item, "y") ?? (80 + (autoIdx / 4) * 240);
                autoIdx++;
                string? title = GetString(item, "title");
                CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, x, y, title);
                ApplyJsonNodePatch(node, item, manifest);

                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    PersistModuleNodeIr(node, item, workspaceRoot, archive);
                }

                graph.Nodes.Add(node);
                result.AddedNodes++;

                if (!string.IsNullOrWhiteSpace(refKey)) {
                    result.RefToNodeId[refKey] = node.NodeId;
                }
            }
        }

        // 4. Update nodes
        if (root.TryGetProperty("updateNodes", out JsonElement updNodesEl) && updNodesEl.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement item in updNodesEl.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? sel = GetString(item, "nodeId") ?? GetString(item, "refKey") ?? GetString(item, "title");
                CanvasNodeIR? target = ResolveNode(graph, sel, result.RefToNodeId);
                if (target == null) continue;
                ApplyJsonNodePatch(target, item, manifest);
                if (target.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    PersistModuleNodeIr(target, item, workspaceRoot, archive);
                }
                target.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                result.UpdatedNodes++;
            }
        }

        // 5. Add edges (deduplicated)
        if (root.TryGetProperty("addEdges", out JsonElement addEdgesEl) && addEdgesEl.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement item in addEdgesEl.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? fromSel = GetString(item, "from") ?? GetString(item, "source") ?? GetString(item, "sourceRefKey");
                string? toSel = GetString(item, "to") ?? GetString(item, "target") ?? GetString(item, "targetRefKey");
                CanvasNodeIR? src = ResolveNode(graph, fromSel, result.RefToNodeId);
                CanvasNodeIR? dst = ResolveNode(graph, toSel, result.RefToNodeId);
                if (src == null || dst == null || src.NodeId == dst.NodeId) continue;

                EdgeSemanticKind sem = EdgeSemanticKind.Normal;
                string? semRaw = GetString(item, "semanticKind") ?? GetString(item, "semantic");
                if (!string.IsNullOrWhiteSpace(semRaw)) {
                    Enum.TryParse(semRaw, ignoreCase: true, out sem);
                }

                EdgeBranchKind branch = EdgeBranchKind.Default;
                string? brRaw = GetString(item, "branchKind") ?? GetString(item, "branch");
                if (!string.IsNullOrWhiteSpace(brRaw)) {
                    Enum.TryParse(brRaw, ignoreCase: true, out branch);
                }

                string? sourceSlotId = GetString(item, "sourceSlotId");
                string? targetSlotId = GetString(item, "targetSlotId");
                string label = GetString(item, "label") ?? string.Empty;

                // 模块连线归一化 SlotId（支持传 slotId 或属性原键名），确保连线精准锚定对应属性条目而非大头
                if (src.PrimitiveKind == NodePrimitiveKind.ModuleContainer && !string.IsNullOrWhiteSpace(sourceSlotId)) {
                    NodeSlotIR? matchedSrcSlot = src.Slots.FirstOrDefault(s => string.Equals(s.SlotId, sourceSlotId, StringComparison.Ordinal))
                        ?? src.Slots.FirstOrDefault(s => string.Equals(s.Name, sourceSlotId, StringComparison.OrdinalIgnoreCase));
                    if (matchedSrcSlot != null) sourceSlotId = matchedSrcSlot.SlotId;
                }
                if (dst.PrimitiveKind == NodePrimitiveKind.ModuleContainer && !string.IsNullOrWhiteSpace(targetSlotId)) {
                    NodeSlotIR? matchedDstSlot = dst.Slots.FirstOrDefault(s => string.Equals(s.SlotId, targetSlotId, StringComparison.Ordinal))
                        ?? dst.Slots.FirstOrDefault(s => string.Equals(s.Name, targetSlotId, StringComparison.OrdinalIgnoreCase));
                    if (matchedDstSlot != null) targetSlotId = matchedDstSlot.SlotId;
                }

                bool exists = graph.Edges.Any(e =>
                    string.Equals(e.SourceNodeId, src.NodeId, StringComparison.Ordinal)
                    && string.Equals(e.TargetNodeId, dst.NodeId, StringComparison.Ordinal)
                    && string.Equals(e.SourceSlotId ?? string.Empty, sourceSlotId ?? string.Empty, StringComparison.Ordinal)
                    && string.Equals(e.TargetSlotId ?? string.Empty, targetSlotId ?? string.Empty, StringComparison.Ordinal)
                    && e.SemanticKind == sem
                    && string.Equals(e.Label ?? string.Empty, label, StringComparison.Ordinal));
                if (exists) continue;

                graph.Edges.Add(new CanvasEdgeIR {
                    EdgeId = "edge_" + Guid.NewGuid().ToString("N")[..8],
                    SourceNodeId = src.NodeId,
                    SourceSlotId = sourceSlotId,
                    TargetNodeId = dst.NodeId,
                    TargetSlotId = targetSlotId,
                    SemanticKind = sem,
                    BranchKind = branch,
                    Label = label
                });
                result.AddedEdges++;
            }
        }

        // 6. Optional autoLayout
        if (root.TryGetProperty("autoLayout", out JsonElement autoLayoutEl) && autoLayoutEl.ValueKind == JsonValueKind.True) {
            string direction = GetString(root, "layoutDirection") ?? "LR";
            AutoLayoutCanvas(graph, direction, respectGroups: true);
        }

        return result;
    }

    private static void PersistModuleNodeIr(
        CanvasNodeIR node,
        JsonElement item,
        string workspaceRoot,
        WorkspaceArchiveController archive) {
        bool hasExplicitSlots = item.TryGetProperty("slots", out JsonElement slotsEl)
            && slotsEl.ValueKind == JsonValueKind.Array
            && slotsEl.GetArrayLength() > 0;
        string? rawIrText = GetString(item, "configIrText");
        if (!string.IsNullOrWhiteSpace(rawIrText)
            && ConfigIRModuleBridge.TryParseIrText(rawIrText, out ConfigIR.IR? parsedIr, out _)
            && parsedIr != null) {
            // 若补丁同时显式传入了已过滤/折叠/翻译的 slots，优先保留 slots 视图并仅同步原始冷 IR 文件
            if (!hasExplicitSlots) {
                node.Slots = ConfigIRModuleBridge.ExtractModuleSlots(parsedIr);
            }
            archive.SaveModuleNodeIrFile(workspaceRoot, node, parsedIr, refreshSlots: !hasExplicitSlots);
            return;
        }

        ConfigIR.IR moduleIr = node.Slots.Count > 0
            ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
            : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
        archive.SaveModuleNodeIrFile(workspaceRoot, node, moduleIr);
    }

    /// <summary>
    /// 16:9 宽屏感知、分组感知无重叠拓扑自动排版：
    /// 1. 按无向边拆分连通分量，分量内执行 Kahn 分层与单层超高自动折列；
    /// 2. 跨分量与跨分组采用 16:9 目标宽度货架横向填充，消除竖方向累次超长问题。
    /// </summary>
    public static void AutoLayoutCanvas(CanvasGraphIR graph, string direction = "LR", bool respectGroups = true) {
        bool isTB = string.Equals(direction, "TB", StringComparison.OrdinalIgnoreCase);
        const double colGap = 140;
        const double rowGap = 86;
        const double groupPadX = 56;
        const double groupPadTop = 68;
        const double groupPadBottom = 44;
        const double outerGap = 110;
        const double targetAspect = 16.0 / 9.0;

        List<CanvasNodeIR> groups = respectGroups
            ? graph.Nodes.Where(n => n.PrimitiveKind == NodePrimitiveKind.GroupContainer).ToList()
            : new List<CanvasNodeIR>();
        List<CanvasNodeIR> regular = graph.Nodes
            .Where(n => n.PrimitiveKind != NodePrimitiveKind.GroupContainer)
            .ToList();

        if (groups.Count == 0) {
            LayoutSubset(regular, graph.Edges, startX: 80, startY: 80, isTB, colGap, rowGap, targetAspect);
            return;
        }

        HashSet<string> groupedIds = new(StringComparer.Ordinal);
        List<PackedBlock> blocks = new();

        foreach (CanvasNodeIR grp in groups) {
            List<CanvasNodeIR> members = regular
                .Where(n => !groupedIds.Contains(n.NodeId) && ExplainableContextHelper.IsNodeCenterInsideGroup(n, grp))
                .ToList();
            foreach (CanvasNodeIR m in members) groupedIds.Add(m.NodeId);

            if (members.Count > 0) {
                (double subW, double subH) = LayoutSubset(
                    members,
                    graph.Edges,
                    groupPadX,
                    groupPadTop,
                    isTB,
                    colGap * 0.85,
                    rowGap * 0.85,
                    targetAspect);
                grp.X = 0;
                grp.Y = 0;
                grp.Width = Math.Round(Math.Max(360, subW + groupPadX * 2));
                grp.Height = Math.Round(Math.Max(220, subH + groupPadTop + groupPadBottom));
            }
            else {
                grp.X = 0;
                grp.Y = 0;
            }

            List<CanvasNodeIR> blockNodes = new(members.Count + 1) { grp };
            blockNodes.AddRange(members);
            blocks.Add(new PackedBlock(blockNodes, grp.Width, grp.Height, grp.Y, grp.X));
        }

        List<CanvasNodeIR> ungrouped = regular.Where(n => !groupedIds.Contains(n.NodeId)).ToList();
        if (ungrouped.Count > 0) {
            // 将未分组节点按连通分量拆成独立块，与分组框一起按 16:9 横向货架排布
            List<List<CanvasNodeIR>> ungroupedComps = SplitConnectedComponents(ungrouped, graph.Edges);
            foreach (List<CanvasNodeIR> comp in ungroupedComps) {
                (double cw, double ch) = LayoutSingleComponent(comp, graph.Edges, isTB, colGap, rowGap);
                blocks.Add(new PackedBlock(comp, cw, ch, comp.Min(n => n.Y), comp.Min(n => n.X)));
            }
        }

        PackBlocksAspect(blocks, 80, 80, outerGap, outerGap, targetAspect);
    }

    private sealed record PackedBlock(
        List<CanvasNodeIR> Nodes,
        double Width,
        double Height,
        double OrigY,
        double OrigX);

    private static (double Width, double Height) LayoutSubset(
        List<CanvasNodeIR> subset,
        List<CanvasEdgeIR> allEdges,
        double startX,
        double startY,
        bool isTB,
        double colGap,
        double rowGap,
        double targetAspect) {
        if (subset.Count == 0) return (0, 0);

        List<List<CanvasNodeIR>> components = SplitConnectedComponents(subset, allEdges);
        if (components.Count == 1) {
            (double w, double h) = LayoutSingleComponent(components[0], allEdges, isTB, colGap, rowGap);
            ShiftNodes(components[0], startX, startY);
            return (w, h);
        }

        List<PackedBlock> blocks = new(components.Count);
        foreach (List<CanvasNodeIR> comp in components) {
            (double cw, double ch) = LayoutSingleComponent(comp, allEdges, isTB, colGap, rowGap);
            blocks.Add(new PackedBlock(comp, cw, ch, comp.Min(n => n.Y), comp.Min(n => n.X)));
        }

        return PackBlocksAspect(blocks, startX, startY, colGap, rowGap, targetAspect);
    }

    private static List<List<CanvasNodeIR>> SplitConnectedComponents(
        List<CanvasNodeIR> subset,
        List<CanvasEdgeIR> allEdges) {
        HashSet<string> ids = subset.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, CanvasNodeIR> map = subset.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        Dictionary<string, List<string>> undirected = subset.ToDictionary(n => n.NodeId, _ => new List<string>(), StringComparer.Ordinal);

        foreach (CanvasEdgeIR e in allEdges) {
            if (ids.Contains(e.SourceNodeId) && ids.Contains(e.TargetNodeId) && e.SourceNodeId != e.TargetNodeId) {
                undirected[e.SourceNodeId].Add(e.TargetNodeId);
                undirected[e.TargetNodeId].Add(e.SourceNodeId);
            }
        }

        HashSet<string> visited = new(StringComparer.Ordinal);
        List<List<CanvasNodeIR>> result = new();
        foreach (CanvasNodeIR n in subset) {
            if (!visited.Add(n.NodeId)) continue;
            List<CanvasNodeIR> comp = new();
            Queue<string> q = new();
            q.Enqueue(n.NodeId);
            while (q.Count > 0) {
                string curr = q.Dequeue();
                comp.Add(map[curr]);
                foreach (string nb in undirected[curr]) {
                    if (visited.Add(nb)) q.Enqueue(nb);
                }
            }
            result.Add(comp);
        }

        return result;
    }

    private static (double Width, double Height) LayoutSingleComponent(
        List<CanvasNodeIR> comp,
        List<CanvasEdgeIR> allEdges,
        bool isTB,
        double colGap,
        double rowGap) {
        if (comp.Count == 0) return (0, 0);

        HashSet<string> ids = comp.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, int> inDeg = comp.ToDictionary(n => n.NodeId, _ => 0, StringComparer.Ordinal);
        Dictionary<string, List<string>> adj = comp.ToDictionary(n => n.NodeId, _ => new List<string>(), StringComparer.Ordinal);

        foreach (CanvasEdgeIR e in allEdges) {
            if (ids.Contains(e.SourceNodeId) && ids.Contains(e.TargetNodeId) && e.SourceNodeId != e.TargetNodeId) {
                adj[e.SourceNodeId].Add(e.TargetNodeId);
                inDeg[e.TargetNodeId]++;
            }
        }

        Dictionary<string, int> layer = new(StringComparer.Ordinal);
        Queue<string> q = new();
        foreach (CanvasNodeIR n in comp) {
            if (inDeg[n.NodeId] == 0) {
                layer[n.NodeId] = 0;
                q.Enqueue(n.NodeId);
            }
        }

        while (q.Count > 0) {
            string u = q.Dequeue();
            int lu = layer[u];
            foreach (string v in adj[u]) {
                int lv = Math.Max(layer.GetValueOrDefault(v, 0), lu + 1);
                layer[v] = lv;
                inDeg[v]--;
                if (inDeg[v] == 0) {
                    q.Enqueue(v);
                }
            }
        }

        foreach (CanvasNodeIR n in comp) {
            layer.TryAdd(n.NodeId, 0);
        }

        List<List<CanvasNodeIR>> layers = comp
            .GroupBy(n => layer[n.NodeId])
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(n => n.Y).ThenBy(n => n.X).ToList())
            .ToList();

        double maxX = 0;
        double maxY = 0;
        double primaryCursor = 0;

        foreach (List<CanvasNodeIR> bucket in layers) {
            if (!isTB && bucket.Count >= 4) {
                double totalColH = bucket.Sum(GetEffectiveNodeHeight) + (bucket.Count - 1) * rowGap;
                double maxSingleH = bucket.Max(GetEffectiveNodeHeight);
                if (totalColH > Math.Max(900, maxSingleH * 2.2)) {
                    double avgW = bucket.Average(GetEffectiveNodeWidth);
                    double avgH = bucket.Average(GetEffectiveNodeHeight);
                    int maxRows = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(bucket.Count * (avgW + colGap) / Math.Max(120, avgH + rowGap) * (9.0 / 16.0))));
                    int idx = 0;
                    while (idx < bucket.Count) {
                        List<CanvasNodeIR> subCol = bucket.Skip(idx).Take(maxRows).ToList();
                        idx += subCol.Count;
                        double secY = 0;
                        double subMaxW = 0;
                        foreach (CanvasNodeIR n in subCol) {
                            double nw = GetEffectiveNodeWidth(n);
                            double nh = GetEffectiveNodeHeight(n);
                            n.X = Math.Round(primaryCursor);
                            n.Y = Math.Round(secY);
                            secY += nh + rowGap;
                            subMaxW = Math.Max(subMaxW, nw);
                            maxX = Math.Max(maxX, n.X + nw);
                            maxY = Math.Max(maxY, n.Y + nh);
                        }
                        primaryCursor += subMaxW + colGap;
                    }
                    continue;
                }
            }

            double secondaryCursor = 0;
            double maxPrimarySize = 0;

            foreach (CanvasNodeIR n in bucket) {
                double nw = GetEffectiveNodeWidth(n);
                double nh = GetEffectiveNodeHeight(n);
                if (isTB) {
                    n.X = Math.Round(secondaryCursor);
                    n.Y = Math.Round(primaryCursor);
                    secondaryCursor += nw + colGap;
                    maxPrimarySize = Math.Max(maxPrimarySize, nh);
                }
                else {
                    n.X = Math.Round(primaryCursor);
                    n.Y = Math.Round(secondaryCursor);
                    secondaryCursor += nh + rowGap;
                    maxPrimarySize = Math.Max(maxPrimarySize, nw);
                }

                maxX = Math.Max(maxX, n.X + nw);
                maxY = Math.Max(maxY, n.Y + nh);
            }

            primaryCursor += maxPrimarySize + (isTB ? rowGap : colGap);
        }

        return (maxX, maxY);
    }

    /// <summary> 按 16:9 宽屏目标宽度进行货架式横向填充，使整体画布包围盒贴近 16:9 且零重叠 </summary>
    private static (double Width, double Height) PackBlocksAspect(
        List<PackedBlock> blocks,
        double startX,
        double startY,
        double gapX,
        double gapY,
        double targetAspect) {
        if (blocks.Count == 0) return (0, 0);

        double maxBlockW = blocks.Max(b => b.Width);
        double totalArea = blocks.Sum(b => (b.Width + gapX) * (b.Height + gapY));
        double targetWidth = Math.Max(maxBlockW, Math.Sqrt(totalArea * targetAspect));

        // 高度优先（同高按宽度降序），提升货架填充紧凑度并压低整体竖向高度
        List<PackedBlock> ordered = blocks
            .OrderByDescending(b => b.Height)
            .ThenByDescending(b => b.Width)
            .ThenBy(b => b.OrigY)
            .ThenBy(b => b.OrigX)
            .ToList();

        double curX = 0;
        double curY = 0;
        double rowMaxH = 0;
        double totalMaxX = 0;
        double totalMaxY = 0;

        foreach (PackedBlock b in ordered) {
            if (curX > 0 && curX + b.Width > targetWidth) {
                curX = 0;
                curY += rowMaxH + gapY;
                rowMaxH = 0;
            }

            ShiftNodes(b.Nodes, startX + curX, startY + curY);
            totalMaxX = Math.Max(totalMaxX, curX + b.Width);
            totalMaxY = Math.Max(totalMaxY, curY + b.Height);
            curX += b.Width + gapX;
            rowMaxH = Math.Max(rowMaxH, b.Height);
        }

        return (totalMaxX, totalMaxY);
    }

    private static void ShiftNodes(List<CanvasNodeIR> nodes, double dx, double dy) {
        foreach (CanvasNodeIR n in nodes) {
            n.X = Math.Round(n.X + dx);
            n.Y = Math.Round(n.Y + dy);
        }
    }

    /// <summary> 有效占用宽度：带右侧小尾巴的执行节点预留 +280px 安全间距，防止遮挡邻列节点 </summary>
    public static double GetEffectiveNodeWidth(CanvasNodeIR n) =>
        n.PrimitiveKind == NodePrimitiveKind.ExecutionContainer && n.TailAttachment != null
            ? n.Width + 280
            : n.Width;

    /// <summary> 有效占用高度：动态计算模块节点成员槽位高度与折叠分组框高度 </summary>
    public static double GetEffectiveNodeHeight(CanvasNodeIR n) =>
        n.PrimitiveKind == NodePrimitiveKind.ModuleContainer
            ? 76 + Math.Max(1, n.Slots.Count) * 34
            : n.PrimitiveKind == NodePrimitiveKind.GroupContainer && n.Group?.Collapsed == true
                ? 86
                : n.Height;

    private static CanvasNodeIR? ResolveNode(
        CanvasGraphIR graph,
        string? selector,
        Dictionary<string, string> refMap) {
        if (string.IsNullOrWhiteSpace(selector)) return null;
        if (refMap.TryGetValue(selector, out string? mappedId)) {
            return graph.Nodes.FirstOrDefault(n => n.NodeId == mappedId);
        }
        return graph.Nodes.FirstOrDefault(n => string.Equals(n.NodeId, selector, StringComparison.Ordinal))
            ?? graph.Nodes.FirstOrDefault(n => string.Equals(n.Title, selector, StringComparison.OrdinalIgnoreCase));
    }

    private static void ApplyJsonNodePatch(CanvasNodeIR node, JsonElement item, VibeProjectManifest manifest) {
        string? title = GetString(item, "title");
        if (!string.IsNullOrWhiteSpace(title)) node.Title = title;
        if (item.TryGetProperty("summary", out JsonElement sumEl) && sumEl.ValueKind == JsonValueKind.String) {
            node.Summary = sumEl.GetString() ?? string.Empty;
        }
        if (item.TryGetProperty("textContent", out JsonElement txtEl) && txtEl.ValueKind == JsonValueKind.String) {
            node.TextContent = txtEl.GetString() ?? string.Empty;
        }
        else if (item.TryGetProperty("text", out JsonElement tEl) && tEl.ValueKind == JsonValueKind.String) {
            node.TextContent = tEl.GetString() ?? string.Empty;
        }

        if (item.TryGetProperty("slots", out JsonElement slotsEl) && slotsEl.ValueKind == JsonValueKind.Array) {
            List<NodeSlotIR> slots = new();
            int idx = 0;
            foreach (JsonElement sEl in slotsEl.EnumerateArray()) {
                if (sEl.ValueKind != JsonValueKind.Object) continue;
                idx++;
                string slotId = GetString(sEl, "slotId") ?? GetString(sEl, "id") ?? $"slot_{idx}";
                string name = GetString(sEl, "name") ?? slotId;
                string dataType = GetString(sEl, "dataType") ?? "String";
                string valPreview = GetString(sEl, "valuePreview") ?? string.Empty;
                bool allowIn = !sEl.TryGetProperty("allowInput", out JsonElement aiEl) || aiEl.ValueKind != JsonValueKind.False;
                bool allowOut = !sEl.TryGetProperty("allowOutput", out JsonElement aoEl) || aoEl.ValueKind != JsonValueKind.False;
                EdgeSemanticKind sem = EdgeSemanticKind.Normal;
                string? semRaw = GetString(sEl, "preferredEdgeSemantic");
                if (!string.IsNullOrWhiteSpace(semRaw)) Enum.TryParse(semRaw, ignoreCase: true, out sem);
                Dictionary<string, string>? tags = null;
                if (sEl.TryGetProperty("tags", out JsonElement tagsEl) && tagsEl.ValueKind == JsonValueKind.Object) {
                    tags = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (JsonProperty tp in tagsEl.EnumerateObject()) {
                        tags[tp.Name] = tp.Value.ValueKind == JsonValueKind.String
                            ? (tp.Value.GetString() ?? string.Empty)
                            : tp.Value.GetRawText();
                    }
                }
                slots.Add(new NodeSlotIR {
                    SlotId = slotId,
                    Name = name,
                    DataType = dataType,
                    ValuePreview = valPreview,
                    ConfigIrPath = GetString(sEl, "configIrPath"),
                    Widget = GetString(sEl, "widget"),
                    DisplayLabel = GetString(sEl, "displayLabel"),
                    Description = GetString(sEl, "description"),
                    AllowInput = allowIn,
                    AllowOutput = allowOut,
                    PreferredEdgeSemantic = sem,
                    Tags = tags ?? new Dictionary<string, string>(StringComparer.Ordinal)
                });
            }
            node.Slots = slots;
        }

        double? x = GetDouble(item, "x");
        if (x.HasValue) node.X = x.Value;
        double? y = GetDouble(item, "y");
        if (y.HasValue) node.Y = y.Value;
        double? w = GetDouble(item, "width");
        if (w.HasValue && w.Value >= 120) node.Width = w.Value;
        double? h = GetDouble(item, "height");
        if (h.HasValue && h.Value >= 110) node.Height = h.Value;

        string? filePath = GetString(item, "filePath");
        if (!string.IsNullOrWhiteSpace(filePath)) node.FilePath = filePath;
        string? slice = GetString(item, "contentSliceAnchor") ?? GetString(item, "slice");
        if (slice != null) node.ContentSliceAnchor = slice;
        string? sourceRef = GetString(item, "sourceRef");
        if (sourceRef != null) node.SourceRef = sourceRef;
        string? targetCanvas = GetString(item, "targetCanvasId");
        if (!string.IsNullOrWhiteSpace(targetCanvas)) {
            CanvasPageEntry? entry = WorkspaceArchiveController.FindCanvasBySelector(manifest.Canvases, targetCanvas);
            node.TargetCanvasId = entry?.CanvasId ?? targetCanvas;
        }
        string? stageTag = GetString(item, "stageTag");
        if (!string.IsNullOrWhiteSpace(stageTag) && node.PrimitiveKind == NodePrimitiveKind.GroupContainer) {
            node.Group ??= new GroupSpecIR();
            node.Group.StageTag = stageTag;
        }
        string? fillColor = GetString(item, "fillColor");
        if (!string.IsNullOrWhiteSpace(fillColor) && node.PrimitiveKind == NodePrimitiveKind.GroupContainer) {
            node.Group ??= new GroupSpecIR();
            node.Group.FillColor = fillColor;
        }
    }

    private static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static double? GetDouble(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.TryGetDouble(out double val)
            ? val
            : null;
}
