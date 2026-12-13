# Stop: kaynak değiştiyse testleri çalıştırır. Başarısızsa exit 2 ile Claude'u düzeltmeye geri gönderir.
# - Test projesi yoksa hiçbir şey yapmaz.
# - Kaynaklar son başarılı koşudan beri değişmediyse atlar (her turda gereksiz test koşmasın).
# - stop_hook_active ise tekrar engellemez (sonsuz döngü koruması).
[Console]::InputEncoding = [System.Text.Encoding]::UTF8; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$data = $null
try { $data = [Console]::In.ReadToEnd() | ConvertFrom-Json } catch { }

$root = $env:CLAUDE_PROJECT_DIR
if (-not $root) { $root = (Get-Location).Path }
Set-Location $root

$excl = '[\\/](bin|obj|\.vs|\.git|TestResults)[\\/]'
$tests = Get-ChildItem -Recurse -Filter *.csproj -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch $excl -and $_.BaseName -match 'Test' }
if (-not $tests) { exit 0 }

# Kaynak parmak izi: .cs/.xaml/.csproj dosyalarının yol + değişiklik zamanı
$src = Get-ChildItem -Recurse -File -Include *.cs, *.xaml, *.csproj, *.slnx, *.sln -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch $excl } | Sort-Object FullName |
    ForEach-Object { "$($_.FullName)|$($_.LastWriteTimeUtc.Ticks)" }
$sha = [System.Security.Cryptography.SHA1]::Create()
$stamp = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($src -join "`n"))))
$stampFile = Join-Path $root '.claude/.last-green-tests'
if ((Test-Path $stampFile) -and ((Get-Content $stampFile -Raw).Trim() -eq $stamp)) { exit 0 }

$sln = Get-ChildItem -File -Include *.slnx, *.sln -Path (Join-Path $root '*') | Select-Object -First 1
$target = if ($sln) { $sln.FullName } else { $tests[0].FullName }

$out = cmd /c "dotnet test `"$target`" --nologo -v q 2>&1" | Out-String
if ($LASTEXITCODE -eq 0) {
    Set-Content -Path $stampFile -Value $stamp -Encoding ascii
    exit 0
}

if ($data -and $data.stop_hook_active) {
    # Zaten bir kez geri gönderildi; kullanıcıya bırak.
    Write-Output '{"systemMessage":"Uyarı: dotnet test hâlâ başarısız."}'
    exit 0
}
$tail = ($out -split "`r?`n" | Where-Object { $_ -ne '' } | Select-Object -Last 40) -join "`n"
[Console]::Error.WriteLine("dotnet test BAŞARISIZ. Excel paritesi bozulmuş olabilir; düzeltmeden bitirme.`n$tail")
exit 2
