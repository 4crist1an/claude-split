#Requires -Version 5.1
param([string]$ProfileFile, [switch]$Elevated)
$ErrorActionPreference = 'Stop'
$name = 'ClaudeSplit'
$root = Join-Path $env:ProgramFiles $name
if (-not $Elevated) {
    $ProfileFile = Join-Path $env:LOCALAPPDATA 'ClaudeSplitDesktop\profile.json'
    if (-not (Test-Path -LiteralPath $ProfileFile)) {
        New-Item -ItemType Directory -Force (Split-Path $ProfileFile) | Out-Null
        [IO.File]::WriteAllText($ProfileFile, '{"Enabled":false,"Server":"socks5://127.0.0.1:10808","Apps":[],"Domains":["claude.ai","anthropic.com"]}')
    }
    $result = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList (
        '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Elevated -ProfileFile "{1}"' -f $PSCommandPath,$ProfileFile)
    if ($result.ExitCode -ne 0) { throw 'Службу установить не удалось.' }
    $exe = Join-Path $root 'app\ClaudeSplit.exe'
    $shell = New-Object -ComObject WScript.Shell
    foreach ($dir in 'Programs','Startup') {
        $link = $shell.CreateShortcut((Join-Path $shell.SpecialFolders.Item($dir) 'Claude Split.lnk'))
        $link.TargetPath = $exe
        if ($dir -eq 'Startup') { $link.Arguments = '--tray' }
        $link.Save()
    }
    Start-Process -FilePath $exe
    return
}
if (Get-Service $name -ErrorAction SilentlyContinue) { throw 'Служба ClaudeSplit уже установлена. Удалите её перед переустановкой.' }
if (Test-Path $root) { throw "Каталог уже существует: $root" }
New-Item -ItemType Directory -Path $root | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'app') -Destination $root -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'sing-box.exe') -Destination $root
$private = New-Item -ItemType Directory -Path (Join-Path $root 'private')
& icacls.exe $private.FullName /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Не удалось защитить настройки службы.' }
[IO.File]::WriteAllText((Join-Path $root 'profile-path.txt'), $ProfileFile)
New-Service -Name $name -DisplayName 'Claude Split routing' -StartupType Automatic -BinaryPathName ('"{0}\app\ClaudeSplit.exe" --service' -f $root) | Out-Null
Start-Service $name
