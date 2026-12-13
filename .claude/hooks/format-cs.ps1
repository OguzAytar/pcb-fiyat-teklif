# PostToolUse (Edit|Write): düzenlenen .cs dosyasına dotnet format (whitespace) uygular.
# Engelleyici değildir; hata olursa sessizce geçer.
[Console]::InputEncoding = [System.Text.Encoding]::UTF8; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
try {
    $data = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $path = $data.tool_input.file_path
    if (-not $path -or $path -notmatch '\.cs$' -or -not (Test-Path $path)) { exit 0 }
    $root = $env:CLAUDE_PROJECT_DIR
    if (-not $root) { $root = (Get-Location).Path }
    $full = (Resolve-Path $path).Path
    $rel = $full.Substring($root.Length).TrimStart('\', '/')
    Push-Location $root
    dotnet format whitespace . --folder --include "$rel" *> $null
    Pop-Location
} catch { }
exit 0
