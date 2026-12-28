#requires -Version 7.4
# Подпись пакета обновления после ./src/build.ps1 -ReleaseTag X.Y.Z.
# Закрытая часть ключа хранится вне проекта и зашифрована DPAPI текущего пользователя Windows.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'GTAOptimazer.csproj') -Raw)).Project.PropertyGroup[0].Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Нужен номер выпуска X.Y.Z' }
$exe = Join-Path $root "release/GTATweaker-$version.exe"
$built = Join-Path $root 'out/gtatweaker-win-x64/GTATweaker.exe'
$sha = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($sha -ne (Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash -or (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -ne $version) {
    throw 'EXE не совпадает с текущей сборкой.'
}
$keyPath = Join-Path $env:USERPROFILE '.gtatweaker/release-signing.key'
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $data = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    try { $key.ImportPkcs8PrivateKey($data, [ref]$null) }
    finally { [Array]::Clear($data, 0, $data.Length) }
    $public = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
    if (!(Select-String -LiteralPath (Join-Path $PSScriptRoot 'Services/AppUpdates.cs') -Pattern $public -SimpleMatch -Quiet -CaseSensitive)) {
        throw 'Открытый ключ не совпадает с ключом проверки GTATweaker.'
    }
    $message = [Text.Encoding]::UTF8.GetBytes("GTATweaker`n$version`n$sha")
    $signature = $key.SignData($message, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    [IO.File]::WriteAllText("$exe.sig", [Convert]::ToBase64String($signature), [Text.Encoding]::ASCII)
    Write-Host "$exe.sig"
}
finally { $key.Dispose() }
