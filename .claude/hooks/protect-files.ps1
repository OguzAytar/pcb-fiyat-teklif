# PreToolUse (Edit|Write): referans Excel dosyalarını ve derleme çıktılarını korur.
# exit 2 => araç çağrısı engellenir, stderr Claude'a iletilir.
[Console]::InputEncoding = [System.Text.Encoding]::UTF8; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$data = [Console]::In.ReadToEnd() | ConvertFrom-Json
$path = $data.tool_input.file_path
if (-not $path) { exit 0 }

$p = $path -replace '\\', '/'
$rules = @(
    @{ Pattern = '\.(xlsx|xlsm|xls)$';         Why = 'Excel dosyaları referans/doğruluk kaynağıdır, düzenlenmez.' },
    @{ Pattern = '/(bin|obj|\.vs|TestResults)/'; Why = 'Derleme çıktısı/IDE klasörü; elle düzenlenmez.' }
)
foreach ($r in $rules) {
    if ($p -match $r.Pattern) {
        [Console]::Error.WriteLine("ENGELLENDİ: $path - $($r.Why)")
        exit 2
    }
}
exit 0
