param(
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.-]*$')]
    [string]$ReleaseTag
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $root '.sdk\dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$dest = Join-Path $root 'out\gtatweaker-win-x64'
& $dotnet publish (Join-Path $PSScriptRoot 'GTAOptimazer.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:NuGetAudit=false -p:TreatWarningsAsErrors=true -p:UseSharedCompilation=false -o $dest
if ($LASTEXITCODE) { throw 'Не удалось собрать GTATweaker' }
$candidate = Join-Path $dest 'GTATweaker.exe'
# Запускаем проверки через SDK на той же сборке до упаковки. Сам EXE требует повышения прав.
$testAssembly = Join-Path $root 'out\bin\GTAOptimazer\release_win-x64\GTATweaker.dll'
# Все записи выполняются в отдельной папке, на том же диске, что и сборка.
$beforeTmp, $beforeTemp, $beforeData, $beforeShots = $env:TMP, $env:TEMP, $env:GTAOPTIMAZER_DATA, $env:GTATWEAKER_PREVIEWS
$totalChecks = 0
try {
    $testDir = Join-Path $root ('out\test-data\' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $testDir | Out-Null
    $env:TMP = $env:TEMP = $env:GTAOPTIMAZER_DATA = $testDir
    $env:GTATWEAKER_PREVIEWS = Join-Path $testDir 'screens'
    foreach ($feature in 'GtaProfile', 'GtaLag', 'NavigationChecks', 'StartupChecks', 'ToolChecks', 'AppUpdateChecks', 'UpdateFileChecks', 'DesktopChecks') {
        $report = Join-Path $root "out\check-$feature.txt"
        if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
        & $dotnet exec $testAssembly --feature-test $feature $report
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $report)) { throw "Не удалось запустить проверку $feature" }
        $lines = @(Get-Content -LiteralPath $report -Encoding UTF8)
        if (!$lines.Count -or ($lines | Where-Object { $_ -notmatch '^OK    ' })) { throw "Ошибка в проверке $feature. Отчёт в $report" }
        $totalChecks += $lines.Count
        Write-Host "$feature — пройдено проверок $($lines.Count)"
    }
}
finally {
    $env:TMP, $env:TEMP, $env:GTAOPTIMAZER_DATA, $env:GTATWEAKER_PREVIEWS = $beforeTmp, $beforeTemp, $beforeData, $beforeShots
}
$previewDir = Join-Path $root 'out\screens'
New-Item -ItemType Directory -Force -Path $previewDir | Out-Null
Get-ChildItem -LiteralPath (Join-Path $testDir 'screens') -Filter '*.png' -File | Copy-Item -Destination $previewDir -Force

# Архивируем именно текущее дерево исходников, включая новые файлы вне индекса Git.
# Не добавляем старые выпуски, локальный SDK, настройки, сертификаты и каталоги сборки.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = Join-Path $testDir 'source.zip'
$files = @('LICENSE', 'COPYRIGHT.md', 'README.md', 'RELEASE.md', '.gitignore') | ForEach-Object { Get-Item -LiteralPath (Join-Path $root $_) -Force }
$files += Get-ChildItem -LiteralPath $PSScriptRoot -File -Recurse -Force | Where-Object {
    $relative = $_.FullName.Substring($PSScriptRoot.Length + 1)
    $relative -notmatch '(^|[\\/])(bin|obj|node_modules|artifacts|dist|\.git|\.vs|\.codex|\.agents)[\\/]' -and
    $_.Name -notlike '*_wpftmp.csproj' -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and (
        $_.Extension -in '.cs','.xaml','.ico','.manifest','.csproj','.props','.ps1','.md','.svg','.png','.jpg','.ttf','.woff2','.txt','.js','.css','.html','.gz','.json' -or
        $relative -eq 'third-party\PresentMon\PresentMon.exe')
}
$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files | Sort-Object FullName) {
        $entry = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry) | Out-Null
    }
}
finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($name in 'LICENSE','COPYRIGHT.md','README.md','RELEASE.md','src/build.ps1','src/GTAOptimazer.csproj','src/third-party/PresentMon/PresentMon.exe','src/Assets/studio-coupe-crimson.jpg',
        'src/Assets/city.png','src/Assets/fanti-majestic.jpg','src/Assets/fanti-russia.jpg') {
        if ($zip.GetEntry($name).Length -le 0) { throw "Missing source file: $name" }
    }
}
finally { $zip.Dispose() }

$release = Join-Path $root 'release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$fileName = if ($ReleaseTag) { "GTATweaker-$ReleaseTag.exe" } else { 'GTATweaker.exe' }
$exe = Join-Path $release $fileName
if (!(Test-Path -LiteralPath $exe) -or (Get-FileHash -LiteralPath $candidate).Hash -ne (Get-FileHash -LiteralPath $exe).Hash) {
    Copy-Item -LiteralPath $candidate -Destination $exe
}
$base = [IO.Path]::GetFileNameWithoutExtension($fileName)
$source = Join-Path $release "$base-source.zip"
Copy-Item -LiteralPath $archive -Destination $source -Force
Copy-Item -LiteralPath (Join-Path $previewDir 'overview.png') -Destination (Join-Path $release "$base.png") -Force
$hashes = foreach ($file in $exe, $source) {
    $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $([IO.Path]::GetFileName($file))"
}
Set-Content -LiteralPath (Join-Path $release "$base.sha256") -Value $hashes -Encoding Ascii
Write-Host "$totalChecks checks passed"
Write-Host $exe
Write-Host $source
