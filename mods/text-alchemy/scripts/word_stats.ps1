[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$raw = Get-Content -LiteralPath $env:VIBEDREAM_INPUT_JSON -Raw -Encoding UTF8 | ConvertFrom-Json
$texts = @()
foreach ($item in $raw.inputs) {
    if ($null -ne $item.textValue -and $item.textValue.Length -gt 0) {
        $texts += [string]$item.textValue
    }
}
$joined = ($texts -join "`n").Trim()
if ($joined.Length -eq 0) {
    $joined = "(未接收到上游文本，使用默认测试样本)"
}

$charCount = $joined.Length
$lineCount = ($joined -split "`r?`n").Count
$wordCount = ([regex]::Matches($joined, '[\p{L}\p{N}]+')).Count

$report = "【文本炼金分析报告】`n字符总数: $charCount | 行数: $lineCount | 词元数: $wordCount`n预览: $($joined.Substring(0, [Math]::Min(60, $joined.Length)))"

$outObj = @{
    outputKind = 'text'
    title = "分析报告 ($charCount 字)"
    textPreview = $report
}
$outPath = Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'
[System.IO.File]::WriteAllText($outPath, ($outObj | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
Write-Output $report
