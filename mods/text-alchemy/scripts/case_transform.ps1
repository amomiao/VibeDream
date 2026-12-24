[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$raw = Get-Content -LiteralPath $env:VIBEDREAM_INPUT_JSON -Raw -Encoding UTF8 | ConvertFrom-Json
$parts = @()
foreach ($item in $raw.inputs) {
    if ($null -ne $item.textValue -and $item.textValue.Length -gt 0) {
        $parts += [string]$item.textValue
    }
}
$joined = ($parts -join " | ").Trim()
$transformed = ">>> [VIBEDREAM] " + $joined.ToUpperInvariant() + " <<<"

$outObj = @{
    outputKind = 'text'
    title = '格式转换产物'
    textPreview = $transformed
}
$outPath = Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'
[System.IO.File]::WriteAllText($outPath, ($outObj | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
Write-Output $transformed
