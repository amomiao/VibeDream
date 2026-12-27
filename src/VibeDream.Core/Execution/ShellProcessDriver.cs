using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Workspace;

namespace VibeDream.Core.Execution;

/// <summary>
/// 原生执行节点驱动：通过本机 .bat (GBK) 或 .ps1 (UTF-8) 进行标准文件与环境变量 IO：
/// - 注入 VIBEDREAM_INPUT_JSON / VIBEDREAM_OUTPUT_DIR / VIBEDREAM_NODE_ID / VIBEDREAM_WORKSPACE_ROOT / VIBEDREAM_MOD_DIR；
/// - 支持长耗时任务超时配置（TimeoutMs == 0 表示不限时，正数最高支持 7_200_000 ms 即 2 小时）与外部取消；
/// - 实时解析 stdout 结构化进度协议行 VIBEDREAM_PROGRESS:{...} 并回调前端进度条；
/// - 完成后自动生成“小尾巴” (<see cref="TailAttachmentIR"/>)，自动识别图片/视频/音频文件类型。
/// </summary>
public sealed class ShellProcessDriver : IExecutionDriver {
    public const string ProgressLinePrefix = "VIBEDREAM_PROGRESS:";
    public const int DefaultTimeoutMs = 30_000;
    public const int MaxTimeoutMs = 7_200_000; // 2 小时（覆盖 >= 3_600_000 ms 长耗时视频生成）

    private static readonly HashSet<string> BlockedModEnvVars = new(StringComparer.OrdinalIgnoreCase) {
        "PATH",
        "PYTHONPATH",
        "PYTHONHOME",
        "DOTNET_STARTUP_HOOKS",
        "CORECLR_PROFILER",
        "CORECLR_PROFILER_PATH",
        "LD_PRELOAD",
        "LD_LIBRARY_PATH",
        "COMSPEC",
        "PATHEXT",
        "VIBEDREAM_PYTHON_EXE"
    };

    public async Task<ExecutionRunResult> ExecuteAsync(
        CanvasNodeIR node,
        ExecutionInputPayload payload,
        string runWorkingDir,
        Action<string>? onLogLine,
        CancellationToken ct,
        Action<ExecutionProgressEvent>? onProgress = null) {
        ExecutionSpecIR spec = node.Execution ?? new ExecutionSpecIR();
        Directory.CreateDirectory(runWorkingDir);

        string outputDir = Path.Combine(runWorkingDir, "out");
        Directory.CreateDirectory(outputDir);

        string inputJsonPath = Path.Combine(runWorkingDir, "run_input.json");
        VibeJsonDefaults.WriteTextAtomic(inputJsonPath, VibeJsonDefaults.Serialize(payload));

        string? resolvedExternalScript = !string.IsNullOrWhiteSpace(spec.ScriptFilePath)
            ? ResolveScriptPath(spec.ScriptFilePath, payload.ModDirectory, payload.WorkspaceRoot)
            : null;
        string scriptText = spec.ScriptContent ?? string.Empty;
        if (string.IsNullOrWhiteSpace(scriptText)
            && !string.IsNullOrEmpty(resolvedExternalScript)
            && !resolvedExternalScript.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            && !resolvedExternalScript.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !resolvedExternalScript.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) {
            scriptText = VibeJsonDefaults.ReadTextUtf8(resolvedExternalScript);
        }

        if (string.IsNullOrWhiteSpace(scriptText) && string.IsNullOrEmpty(resolvedExternalScript)) {
            return new ExecutionRunResult(false, -1, string.Empty, "执行节点尚未配置 Python / .NET / PowerShell / Batch 执行脚本。", null);
        }

        ProcessStartInfo psi;
        if (spec.ScriptKind == ExecutionScriptKind.Python) {
            string pyPath;
            if (!string.IsNullOrWhiteSpace(scriptText)) {
                pyPath = Path.Combine(runWorkingDir, "run_node.py");
                File.WriteAllText(pyPath, scriptText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            else {
                pyPath = resolvedExternalScript!;
            }

            string pythonExe = ResolvePythonExecutable();
            psi = new ProcessStartInfo {
                FileName = pythonExe,
                WorkingDirectory = runWorkingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(pyPath);
        }
        else if (spec.ScriptKind == ExecutionScriptKind.DotNet) {
            psi = BuildDotNetProcessStartInfo(resolvedExternalScript, scriptText, runWorkingDir);
        }
        else if (spec.ScriptKind == ExecutionScriptKind.Batch) {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Encoding gbk = Encoding.GetEncoding(936);
            string batPath = Path.Combine(runWorkingDir, "run_node.bat");
            File.WriteAllText(batPath, scriptText, gbk);

            psi = new ProcessStartInfo {
                FileName = "cmd.exe",
                WorkingDirectory = runWorkingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = gbk,
                StandardErrorEncoding = gbk
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(batPath);
        }
        else {
            string ps1Path = Path.Combine(runWorkingDir, "run_node.ps1");
            string header = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\r\n$ErrorActionPreference = 'Stop'\r\n";
            string fullScript = scriptText.Contains("OutputEncoding", StringComparison.Ordinal)
                ? scriptText
                : header + scriptText;
            // Windows PowerShell 5.1 读取 -File 时仅在带 UTF-8 BOM 时按 UTF-8 解析中文源码字面量，
            // 因此仅对临时运行副本写入 UTF-8 BOM（仓库内源码 .ps1 依然保持无 BOM）
            File.WriteAllText(ps1Path, fullScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            psi = new ProcessStartInfo {
                FileName = "powershell.exe",
                WorkingDirectory = runWorkingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(ps1Path);
        }

        // 强制 Python 子进程无缓冲 UTF-8 实时输出，确保 VIBEDREAM_PROGRESS 零延迟到达前端
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["VIBEDREAM_INPUT_JSON"] = inputJsonPath;
        psi.Environment["VIBEDREAM_OUTPUT_DIR"] = outputDir;
        psi.Environment["VIBEDREAM_NODE_ID"] = node.NodeId;
        psi.Environment["VIBEDREAM_WORKSPACE_ROOT"] = payload.WorkspaceRoot;
        if (!string.IsNullOrWhiteSpace(payload.ModDirectory)) {
            psi.Environment["VIBEDREAM_MOD_DIR"] = payload.ModDirectory;
        }

        if (!string.IsNullOrWhiteSpace(payload.ModConfigPath)) {
            psi.Environment["VIBEDREAM_MOD_CONFIG_JSON"] = payload.ModConfigPath;
        }

        if (payload.ModEnvOverrides != null) {
            foreach (KeyValuePair<string, string> kv in payload.ModEnvOverrides) {
                if (!string.IsNullOrWhiteSpace(kv.Key)
                    && !string.IsNullOrWhiteSpace(kv.Value)
                    && !BlockedModEnvVars.Contains(kv.Key.Trim())) {
                    psi.Environment[kv.Key.Trim()] = kv.Value;
                }
            }
        }

        StringBuilder stdoutSb = new();
        StringBuilder stderrSb = new();
        Stopwatch sw = Stopwatch.StartNew();

        // 硬件遥测峰值追踪 & WDDM 爆显存回落内存卡死看门狗状态
        double? peakVramMb = null;
        double? peakWddmSharedMb = null;
        double? peakTempC = null;
        bool observedVramCleaned = false;
        string? observedJobId = null;
        int? lastObservedStep = null;
        DateTimeOffset lastProgressAdvanceUtc = DateTimeOffset.UtcNow;

        TaskCompletionSource<bool> stdoutEof = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> stderrEof = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using Process proc = new() { StartInfo = psi };
        proc.OutputDataReceived += (_, e) => {
            if (e.Data == null) {
                stdoutEof.TrySetResult(true);
                return;
            }
            stdoutSb.AppendLine(e.Data);
            onLogLine?.Invoke(e.Data);
            if (TryParseProgressLine(e.Data, node.NodeId, out ExecutionProgressEvent? prog) && prog != null) {
                if (prog.VramUsedMb.HasValue) {
                    peakVramMb = peakVramMb.HasValue ? Math.Max(peakVramMb.Value, prog.VramUsedMb.Value) : prog.VramUsedMb.Value;
                }
                if (prog.WddmSharedMb.HasValue) {
                    peakWddmSharedMb = peakWddmSharedMb.HasValue ? Math.Max(peakWddmSharedMb.Value, prog.WddmSharedMb.Value) : prog.WddmSharedMb.Value;
                }
                if (prog.TempC.HasValue) {
                    peakTempC = peakTempC.HasValue ? Math.Max(peakTempC.Value, prog.TempC.Value) : prog.TempC.Value;
                }
                if (string.Equals(prog.Stage, "vram_cleaned", StringComparison.OrdinalIgnoreCase)) {
                    observedVramCleaned = true;
                }
                if (!string.IsNullOrWhiteSpace(prog.JobId)) observedJobId = prog.JobId;

                if (prog.Step.HasValue && prog.Step != lastObservedStep) {
                    lastObservedStep = prog.Step;
                    lastProgressAdvanceUtc = DateTimeOffset.UtcNow;
                }

                // WDDM 爆显存卡死判定：WDDM Shared >= 900MB 且 (低功耗 <=120W 或低温 <=63C) 且超过 120s 无步数推进
                double stagnantSec = (DateTimeOffset.UtcNow - lastProgressAdvanceUtc).TotalSeconds;
                if (prog.WddmSharedMb >= 900
                    && ((prog.PowerW.HasValue && prog.PowerW <= 120) || (prog.TempC.HasValue && prog.TempC <= 63))
                    && stagnantSec >= 120) {
                    prog.SpillWarning = true;
                    prog.SpillReason = $"疑似爆显存回落系统内存（WDDM Shared {prog.WddmSharedMb:F0}MB，已停滞 {stagnantSec:F0}s），建议中止任务释放显存";
                }

                onProgress?.Invoke(prog);
            }
        };
        proc.ErrorDataReceived += (_, e) => {
            if (e.Data == null) {
                stderrEof.TrySetResult(true);
                return;
            }
            stderrSb.AppendLine(e.Data);
            onLogLine?.Invoke("[ERR] " + e.Data);
        };

        if (!proc.Start()) {
            return new ExecutionRunResult(false, -1, string.Empty, "无法启动系统脚本进程。", null);
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        // TimeoutMs == 0 表示不限时（仅响应手动取消）；正数按 [1000, MaxTimeoutMs] 约束；负数回退 30s
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (spec.TimeoutMs > 0) {
            int clampedMs = Math.Clamp(spec.TimeoutMs, 1000, MaxTimeoutMs);
            linked.CancelAfter(clampedMs);
        }
        else if (spec.TimeoutMs < 0) {
            linked.CancelAfter(DefaultTimeoutMs);
        }

        try {
            await proc.WaitForExitAsync(linked.Token);
            // 确保异步 stdout / stderr 回调排空（防止末尾日志或 VIBEDREAM_PROGRESS 丢失）
            await Task.WhenAny(Task.WhenAll(stdoutEof.Task, stderrEof.Task), Task.Delay(2000));
        }
        catch (OperationCanceledException) {
            try { proc.Kill(entireProcessTree: true); } catch { }
            string reason = ct.IsCancellationRequested
                ? "脚本执行已由用户手动停止。"
                : $"脚本执行超时（上限 {spec.TimeoutMs} ms）。";
            return new ExecutionRunResult(false, -2, stdoutSb.ToString().Trim(), reason, null);
        }

        sw.Stop();
        string stdout = stdoutSb.ToString().Trim();
        string stderr = stderrSb.ToString().Trim();
        bool ok = proc.ExitCode == 0;

        TailReceiptIR autoReceipt = new() {
            ElapsedSec = Math.Round(sw.Elapsed.TotalSeconds, 1),
            PeakVramMb = peakVramMb,
            WddmSharedMb = peakWddmSharedMb,
            PeakTempC = peakTempC,
            VramCleaned = observedVramCleaned ? true : null,
            JobId = observedJobId
        };

        Dictionary<string, string>? blackboardWrites = ReadBlackboardWritesFromOutput(outputDir);
        string? graphPatchPath = ReadGraphPatchPathFromOutput(outputDir, runWorkingDir, payload.WorkspaceRoot, onLogLine);
        TailAttachmentIR? tail = ok
            ? BuildTailFromOutput(outputDir, payload.WorkspaceRoot, node, stdout, proc.ExitCode, autoReceipt)
            : null;
        return new ExecutionRunResult(ok, proc.ExitCode, stdout, stderr, tail, blackboardWrites, graphPatchPath);
    }

    /// <summary> 解析 stdout 中的标准结构化进度行：VIBEDREAM_PROGRESS:{"percent":42,"stage":"sampling",...} </summary>
    public static bool TryParseProgressLine(string line, string nodeId, out ExecutionProgressEvent? progress) {
        progress = null;
        if (string.IsNullOrWhiteSpace(line)) {
            return false;
        }

        string trimmed = line.Trim();
        if (!trimmed.StartsWith(ProgressLinePrefix, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        string json = trimmed[ProgressLinePrefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(json)) {
            return false;
        }

        try {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) {
                return false;
            }

            double percent = 0;
            if (root.TryGetProperty("percent", out JsonElement pEl) && pEl.TryGetDouble(out double pv)) {
                percent = Math.Clamp(pv, 0, 100);
            }

            string stage = root.TryGetProperty("stage", out JsonElement sEl) ? (sEl.GetString() ?? string.Empty) : string.Empty;
            string message = root.TryGetProperty("message", out JsonElement mEl) ? (mEl.GetString() ?? string.Empty) : string.Empty;
            string? jobId = root.TryGetProperty("jobId", out JsonElement jEl) ? jEl.GetString() : null;

            int? step = null;
            if (root.TryGetProperty("step", out JsonElement stEl) && stEl.TryGetInt32(out int stVal)) {
                step = stVal;
            }

            int? totalSteps = null;
            if (root.TryGetProperty("totalSteps", out JsonElement tsEl) && tsEl.TryGetInt32(out int tsVal)) {
                totalSteps = tsVal;
            }

            double? vramUsedMb = TryGetJsonDouble(root, "vramUsedMb");
            double? vramTotalMb = TryGetJsonDouble(root, "vramTotalMb");
            double? wddmSharedMb = TryGetJsonDouble(root, "wddmSharedMb");
            double? powerW = TryGetJsonDouble(root, "powerW");
            double? tempC = TryGetJsonDouble(root, "tempC");

            // 兼容从 message 提取 "VRAM 5378/8192MiB 73C 200.3W" 硬件遥测
            if (!vramUsedMb.HasValue && !string.IsNullOrWhiteSpace(message)) {
                Match m = VramTelemetryRegex.Match(message);
                if (m.Success) {
                    if (double.TryParse(m.Groups[1].Value, out double vu)) vramUsedMb = vu;
                    if (double.TryParse(m.Groups[2].Value, out double vt)) vramTotalMb = vt;
                    if (m.Groups[3].Success && double.TryParse(m.Groups[3].Value, out double tc)) tempC ??= tc;
                    if (m.Groups[4].Success && double.TryParse(m.Groups[4].Value, out double pw)) powerW ??= pw;
                }
            }

            progress = new ExecutionProgressEvent {
                NodeId = nodeId,
                Percent = percent,
                Stage = stage,
                Step = step,
                TotalSteps = totalSteps,
                Message = message,
                JobId = jobId,
                VramUsedMb = vramUsedMb,
                VramTotalMb = vramTotalMb,
                WddmSharedMb = wddmSharedMb,
                PowerW = powerW,
                TempC = tempC,
                UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            return true;
        }
        catch {
            return false;
        }
    }

    private static readonly Regex VramTelemetryRegex = new(
        @"VRAM\s+(\d+(?:\.\d+)?)\s*/\s*(\d+(?:\.\d+)?)\s*MiB(?:\s+(\d+(?:\.\d+)?)C)?(?:\s+(\d+(?:\.\d+)?)W)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static double? TryGetJsonDouble(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.TryGetDouble(out double v) ? v : null;

    private static int? TryGetJsonInt(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.TryGetInt32(out int v) ? v : null;

    private static bool? TryGetJsonBool(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
            ? el.GetBoolean()
            : null;

    private static string ResolvePythonExecutable() {
        // 仅允许宿主环境级 VIBEDREAM_PYTHON_EXE 覆写，禁止模组/工作区注入任意可执行路径
        string? globalPy = Environment.GetEnvironmentVariable("VIBEDREAM_PYTHON_EXE");
        if (!string.IsNullOrWhiteSpace(globalPy)) {
            string trimmed = globalPy.Trim().Trim('"');
            if (File.Exists(trimmed) || !trimmed.Contains(Path.DirectorySeparatorChar)) {
                return trimmed;
            }
        }

        return "python";
    }

    private static ProcessStartInfo BuildDotNetProcessStartInfo(
        string? resolvedExternalScript,
        string scriptText,
        string runWorkingDir) {
        if (!string.IsNullOrEmpty(resolvedExternalScript)) {
            if (resolvedExternalScript.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) {
                return new ProcessStartInfo {
                    FileName = resolvedExternalScript,
                    WorkingDirectory = runWorkingDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
            }

            if (resolvedExternalScript.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) {
                ProcessStartInfo dllPsi = new() {
                    FileName = "dotnet",
                    WorkingDirectory = runWorkingDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                dllPsi.ArgumentList.Add(resolvedExternalScript);
                return dllPsi;
            }

            if (resolvedExternalScript.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) {
                ProcessStartInfo csprojPsi = new() {
                    FileName = "dotnet",
                    WorkingDirectory = runWorkingDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                csprojPsi.ArgumentList.Add("run");
                csprojPsi.ArgumentList.Add("--project");
                csprojPsi.ArgumentList.Add(resolvedExternalScript);
                return csprojPsi;
            }
        }

        // 内联 C# 顶级语句：自动生成轻量 .NET 8 控制台工程并执行
        string runnerDir = Path.Combine(runWorkingDir, "dotnet_runner");
        Directory.CreateDirectory(runnerDir);
        string csprojPath = Path.Combine(runnerDir, "NodeRunner.csproj");
        if (!File.Exists(csprojPath)) {
            File.WriteAllText(csprojPath, """
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
""", new UTF8Encoding(false));
        }

        string programCs = Path.Combine(runnerDir, "Program.cs");
        string code = string.IsNullOrWhiteSpace(scriptText)
            ? "Console.WriteLine(\"DotNet execution completed.\");"
            : scriptText;
        File.WriteAllText(programCs, code, new UTF8Encoding(false));

        ProcessStartInfo inlinePsi = new() {
            FileName = "dotnet",
            WorkingDirectory = runWorkingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        inlinePsi.ArgumentList.Add("run");
        inlinePsi.ArgumentList.Add("--project");
        inlinePsi.ArgumentList.Add(csprojPath);
        inlinePsi.ArgumentList.Add("--nologo");
        return inlinePsi;
    }

    private static string? ResolveScriptPath(string scriptFilePath, string? modDir, string workspaceRoot) {
        if (Path.IsPathRooted(scriptFilePath)) {
            string full = Path.GetFullPath(scriptFilePath);
            bool inMod = !string.IsNullOrWhiteSpace(modDir) && FileHashWatchHelper.IsPathInsideRoot(modDir, full);
            bool inWs = !string.IsNullOrWhiteSpace(workspaceRoot) && FileHashWatchHelper.IsPathInsideRoot(workspaceRoot, full);
            if (!inMod && !inWs) {
                throw new UnauthorizedAccessException($"拒绝执行工作区与模组目录外的外部脚本: {scriptFilePath}");
            }

            return File.Exists(full) ? full : null;
        }

        if (!string.IsNullOrWhiteSpace(modDir)) {
            string modCandidate = Path.GetFullPath(Path.Combine(modDir, scriptFilePath));
            if (FileHashWatchHelper.IsPathInsideRoot(modDir, modCandidate) && File.Exists(modCandidate)) {
                return modCandidate;
            }
        }

        if (!string.IsNullOrWhiteSpace(workspaceRoot)) {
            string wsCandidate = Path.GetFullPath(Path.Combine(workspaceRoot, scriptFilePath));
            if (FileHashWatchHelper.IsPathInsideRoot(workspaceRoot, wsCandidate) && File.Exists(wsCandidate)) {
                return wsCandidate;
            }
        }

        // 若相对路径试图通过 .. 越界，同样明确拒绝
        if (scriptFilePath.Contains("..", StringComparison.Ordinal)) {
            throw new UnauthorizedAccessException($"拒绝执行越界相对脚本路径: {scriptFilePath}");
        }

        return null;
    }

    private static string InferOutputKindFromPath(string? filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return "file";
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch {
            ".mp4" or ".webm" or ".mov" or ".mkv" => "video",
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" => "image",
            ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" => "audio",
            _ => "file"
        };
    }

    private static TailAttachmentIR BuildTailFromOutput(
        string outputDir,
        string workspaceRoot,
        CanvasNodeIR node,
        string stdout,
        int exitCode,
        TailReceiptIR autoReceipt) {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string manifestPath = Path.Combine(outputDir, "run_output.json");

        if (File.Exists(manifestPath)) {
            try {
                using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(manifestPath));
                JsonElement root = doc.RootElement;
                string? fileRel = root.TryGetProperty("fileRelativePath", out JsonElement fEl) ? fEl.GetString() : null;
                string outputKind = root.TryGetProperty("outputKind", out JsonElement kEl)
                    ? (kEl.GetString() ?? "text")
                    : (!string.IsNullOrWhiteSpace(fileRel) ? InferOutputKindFromPath(fileRel) : "text");
                string title = root.TryGetProperty("title", out JsonElement tEl) ? (tEl.GetString() ?? $"{node.Title} 产物") : $"{node.Title} 产物";
                string? preview = root.TryGetProperty("textPreview", out JsonElement pEl) ? pEl.GetString() : stdout;
                string? mime = root.TryGetProperty("mimeType", out JsonElement mEl) ? mEl.GetString() : null;
                string? cmpLeft = root.TryGetProperty("compareLeftPath", out JsonElement clEl) ? clEl.GetString() : null;
                string? cmpRight = root.TryGetProperty("compareRightPath", out JsonElement crEl) ? crEl.GetString() : null;
                string? heatmap = root.TryGetProperty("heatmapPath", out JsonElement hmEl) ? hmEl.GetString() : null;
                string? sheetMeta = root.TryGetProperty("sheetMetaPath", out JsonElement smEl) ? smEl.GetString() : null;

                TailReceiptIR receipt = MergeReceipt(root, autoReceipt);
                List<TailOutputItemIR> outputs = ParseTailOutputs(root);

                return new TailAttachmentIR {
                    TailId = "tail_" + node.NodeId + "_" + now,
                    Title = title,
                    OutputKind = outputKind,
                    TextPreview = preview,
                    FileRelativePath = fileRel,
                    MimeType = mime,
                    CompareLeftPath = cmpLeft,
                    CompareRightPath = cmpRight,
                    HeatmapPath = heatmap,
                    SheetMetaPath = sheetMeta,
                    ExitCode = exitCode,
                    UpdatedAtMs = now,
                    Receipt = receipt,
                    Outputs = outputs,
                    ActiveOutputIndex = 0
                };
            }
            catch {
                // 解析失败回退至 stdout 小尾巴
            }
        }

        // 若输出目录有除 run_output.json 外的生成文件，优先挂接为文件/媒体小尾巴
        string? firstFile = Directory.GetFiles(outputDir)
            .FirstOrDefault(f => !string.Equals(Path.GetFileName(f), "run_output.json", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(firstFile)) {
            string rel = Path.GetRelativePath(workspaceRoot, firstFile).Replace('\\', '/');
            return new TailAttachmentIR {
                TailId = "tail_" + node.NodeId + "_" + now,
                Title = Path.GetFileName(firstFile),
                OutputKind = InferOutputKindFromPath(firstFile),
                FileRelativePath = rel,
                TextPreview = stdout,
                ExitCode = exitCode,
                UpdatedAtMs = now,
                Receipt = autoReceipt
            };
        }

        return new TailAttachmentIR {
            TailId = "tail_" + node.NodeId + "_" + now,
            Title = $"{node.Title} 输出",
            OutputKind = "text",
            TextPreview = string.IsNullOrWhiteSpace(stdout) ? "(执行完成，无标准输出)" : stdout,
            ExitCode = exitCode,
            UpdatedAtMs = now,
            Receipt = autoReceipt
        };
    }

    private static List<TailOutputItemIR> ParseTailOutputs(JsonElement root) {
        List<TailOutputItemIR> list = new();
        if (!root.TryGetProperty("outputs", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) {
            return list;
        }
        int idx = 0;
        foreach (JsonElement item in arr.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.Object) continue;
            idx++;
            string? fileRel = item.TryGetProperty("fileRelativePath", out JsonElement fEl) ? fEl.GetString() : null;
            string kind = item.TryGetProperty("outputKind", out JsonElement kEl)
                ? (kEl.GetString() ?? "file")
                : (!string.IsNullOrWhiteSpace(fileRel) ? InferOutputKindFromPath(fileRel) : "text");
            string outId = item.TryGetProperty("outputId", out JsonElement idEl)
                ? (idEl.GetString() ?? $"out_{idx}")
                : $"out_{idx}";
            string label = item.TryGetProperty("label", out JsonElement lbEl)
                ? (lbEl.GetString() ?? outId)
                : outId;
            string? mime = item.TryGetProperty("mimeType", out JsonElement mEl) ? mEl.GetString() : null;
            string? preview = item.TryGetProperty("textPreview", out JsonElement pEl) ? pEl.GetString() : null;
            string? cmpLeft = item.TryGetProperty("compareLeftPath", out JsonElement clEl) ? clEl.GetString() : null;
            string? cmpRight = item.TryGetProperty("compareRightPath", out JsonElement crEl) ? crEl.GetString() : null;
            string? heatmap = item.TryGetProperty("heatmapPath", out JsonElement hmEl) ? hmEl.GetString() : null;
            string? sheetMeta = item.TryGetProperty("sheetMetaPath", out JsonElement smEl) ? smEl.GetString() : null;
            list.Add(new TailOutputItemIR {
                OutputId = outId,
                Label = label,
                OutputKind = kind,
                FileRelativePath = fileRel,
                MimeType = mime,
                TextPreview = preview,
                CompareLeftPath = cmpLeft,
                CompareRightPath = cmpRight,
                HeatmapPath = heatmap,
                SheetMetaPath = sheetMeta
            });
        }
        return list;
    }

    private static Dictionary<string, string>? ReadBlackboardWritesFromOutput(string outputDir) {
        string manifestPath = Path.Combine(outputDir, "run_output.json");
        if (!File.Exists(manifestPath)) return null;
        try {
            using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(manifestPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("blackboardWrites", out JsonElement bbEl)
                || bbEl.ValueKind != JsonValueKind.Object) {
                return null;
            }
            Dictionary<string, string> writes = new(StringComparer.Ordinal);
            foreach (JsonProperty prop in bbEl.EnumerateObject()) {
                writes[prop.Name] = prop.Value.ValueKind switch {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText()
                };
            }
            return writes.Count > 0 ? writes : null;
        }
        catch {
            return null;
        }
    }

    private static string? ReadGraphPatchPathFromOutput(
        string outputDir,
        string runWorkingDir,
        string workspaceRoot,
        Action<string>? onLogLine) {
        string manifestPath = Path.Combine(outputDir, "run_output.json");
        if (!File.Exists(manifestPath)) return null;
        try {
            using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(manifestPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("graphPatchPath", out JsonElement gpEl)
                || gpEl.ValueKind != JsonValueKind.String) {
                return null;
            }

            string? rawPath = gpEl.GetString();
            if (string.IsNullOrWhiteSpace(rawPath)) return null;

            string candidate;
            if (Path.IsPathRooted(rawPath)) {
                candidate = Path.GetFullPath(rawPath);
            }
            else {
                string outCandidate = Path.GetFullPath(Path.Combine(outputDir, rawPath));
                string runCandidate = Path.GetFullPath(Path.Combine(runWorkingDir, rawPath));
                string wsCandidate = Path.GetFullPath(Path.Combine(workspaceRoot, rawPath));
                candidate = File.Exists(outCandidate) ? outCandidate : (File.Exists(runCandidate) ? runCandidate : wsCandidate);
            }

            if (!FileHashWatchHelper.IsPathInsideRoot(workspaceRoot, candidate)) {
                onLogLine?.Invoke($"[警告] 忽略越界 graphPatchPath: {rawPath}");
                return null;
            }

            return File.Exists(candidate) ? candidate : null;
        }
        catch {
            return null;
        }
    }

    private static TailReceiptIR MergeReceipt(JsonElement root, TailReceiptIR auto) {
        TailReceiptIR merged = new() {
            ElapsedSec = auto.ElapsedSec,
            PeakVramMb = auto.PeakVramMb,
            WddmSharedMb = auto.WddmSharedMb,
            PeakTempC = auto.PeakTempC,
            VramCleaned = auto.VramCleaned,
            ProviderId = auto.ProviderId,
            JobId = auto.JobId
        };
        if (!root.TryGetProperty("receipt", out JsonElement rEl) || rEl.ValueKind != JsonValueKind.Object) {
            return merged;
        }

        merged.ElapsedSec = TryGetJsonDouble(rEl, "elapsedSec") ?? merged.ElapsedSec;
        merged.Resolution = rEl.TryGetProperty("resolution", out JsonElement resEl) ? resEl.GetString() : merged.Resolution;
        merged.Frames = TryGetJsonInt(rEl, "frames") ?? merged.Frames;
        merged.PeakVramMb = TryGetJsonDouble(rEl, "peakVramMb") ?? merged.PeakVramMb;
        merged.WddmSharedMb = TryGetJsonDouble(rEl, "wddmSharedMb") ?? merged.WddmSharedMb;
        merged.PeakTempC = TryGetJsonDouble(rEl, "peakTempC") ?? merged.PeakTempC;
        merged.VramCleaned = TryGetJsonBool(rEl, "vramCleaned") ?? merged.VramCleaned;
        merged.ProviderId = rEl.TryGetProperty("providerId", out JsonElement prEl) ? prEl.GetString() : merged.ProviderId;
        merged.JobId = rEl.TryGetProperty("jobId", out JsonElement jbEl) ? jbEl.GetString() : merged.JobId;
        merged.CloudCost = TryGetJsonDouble(rEl, "cloudCost");
        merged.RemainingQuota = TryGetJsonDouble(rEl, "remainingQuota");
        merged.QuotaCurrency = rEl.TryGetProperty("quotaCurrency", out JsonElement qcEl) ? qcEl.GetString() : null;
        merged.QuotaNote = rEl.TryGetProperty("quotaNote", out JsonElement qnEl) ? qnEl.GetString() : null;
        return merged;
    }
}
