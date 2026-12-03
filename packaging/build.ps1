#requires -Version 7.0
param([ValidateSet('win-x64','osx-arm64','osx-x64')][string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$stage = Join-Path $artifacts "ClaudeSplit-$Runtime"
$windows = $Runtime.StartsWith('win')
$platform = @{ 'win-x64'='windows-amd64'; 'osx-arm64'='darwin-arm64'; 'osx-x64'='darwin-amd64' }[$Runtime]
$sha = @{
    'win-x64'='352C69526B76CD199539C0E02B4042D1ACC109CDE3A0A671A40AF4E24290FAA4'
    'osx-arm64'='B85881FDB9A10FBE2BC0DEDB6C36A03AF9C31AEC870654D0BB49BAB2B8E1F58A'
    'osx-x64'='D01EBFD7C1AD3EA559B89451A3643B662EB90ED4C78BCA93BB4DDECDEB2BB01A'
}[$Runtime]
$base = "sing-box-1.12.12-$platform"
$name = if ($windows) { "$base.zip" } else { "$base.tar.gz" }
New-Item -ItemType Directory -Force $stage | Out-Null
$archive = Join-Path $artifacts $name
if (!(Test-Path $archive)) {
    Invoke-WebRequest "https://github.com/SagerNet/sing-box/releases/download/v1.12.12/$name" -OutFile $archive
}
if ((Get-FileHash $archive).Hash -ne $sha) { throw 'Ошибка SHA-256 архива sing-box.' }
tar -xf $archive -C $artifacts
if ($LASTEXITCODE) { throw 'Ошибка распаковки sing-box.' }
$app = Join-Path $stage $(if ($windows) { 'app' } else { 'Claude Split.app/Contents/MacOS' })
dotnet publish "$repo/desktop/ClaudeSplit.csproj" -c Release -r $Runtime --self-contained true -o $app -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE) { throw 'Ошибка публикации .NET.' }
Copy-Item "$artifacts/$base/LICENSE" "$stage/LICENSE-sing-box"
Copy-Item "$repo/LICENSE" "$stage/LICENSE-ClaudeSplit"
Copy-Item "$repo/desktop/README.md" "$stage/README.md"
if ($windows) {
    Copy-Item "$artifacts/$base/sing-box.exe" $stage
    Copy-Item "$PSScriptRoot/install-windows.ps1","$PSScriptRoot/Install.cmd" $stage
    tar -a -cf "$artifacts/ClaudeSplit-$Runtime.zip" -C $stage .
} else {
    Copy-Item "$PSScriptRoot/Info.plist" "$stage/Claude Split.app/Contents"
    Copy-Item "$artifacts/$base/sing-box" $stage
    Copy-Item "$PSScriptRoot/install-mac.sh","$PSScriptRoot/service.plist","$PSScriptRoot/tray.plist" $stage
    if ($IsWindows) {
        # BSD tar on Windows doesn't preserve Unix execute bits. Use GNU tar from Git.
        $tar = Join-Path $env:ProgramFiles 'Git/usr/bin/tar.exe'
        if (!(Test-Path $tar)) { throw "GNU tar из Git for Windows не найден." }
        $originalPath = $env:PATH
        $env:PATH = (Split-Path $tar) + ";" + $originalPath
        Push-Location $artifacts
        try { & $tar --mode='a+rX,u+w,a+x' -czf "ClaudeSplit-$Runtime.tar.gz" -C "ClaudeSplit-$Runtime" . }
        finally { Pop-Location; $env:PATH = $originalPath }
    } else {
        chmod 755 "$app/ClaudeSplit" "$stage/sing-box" "$stage/install-mac.sh"
        tar -czf "$artifacts/ClaudeSplit-$Runtime.tar.gz" -C $stage .
    }
}
if ($LASTEXITCODE) { throw 'Ошибка упаковки клиента.' }
