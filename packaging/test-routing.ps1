#requires -Version 7.0
# Integration test uses loopback sockets only; never creates a TUN or installs a service.
param([Parameter(Mandatory)][string]$DesktopExe,
      [Parameter(Mandatory)][string]$EngineExe)
$ErrorActionPreference = 'Stop'
$DesktopExe = (Resolve-Path $DesktopExe).Path
$EngineExe = (Resolve-Path $EngineExe).Path
$tempDir = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))
function Listener {
    $socket = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $socket.Start()
    return $socket
}
function Await-Connection($listener) {
    $until = [DateTime]::UtcNow.AddSeconds(4)
    while (!$listener.Pending() -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 20 }
    if (!$listener.Pending()) { throw 'Expected loopback connection did not arrive.' }
    return $listener.AcceptTcpClient()
}
function Send-Request($proxyPort, $destination) {
    $client = [Net.Sockets.TcpClient]::new('127.0.0.1', $proxyPort)
    $stream = $client.GetStream()
    $stream.ReadTimeout = 4000
    $stream.Write([Text.Encoding]::ASCII.GetBytes("GET http://$destination/ HTTP/1.1" + [char]13 + [char]10 +
        "Host: $destination" + [char]13 + [char]10 + "Connection: close" + [char]13 + [char]10 + [char]13 + [char]10))
    return $client
}
$upstream = Listener
$direct = Listener
try {
    foreach ($enabled in $true,$false) {
        $profile = @{ Enabled=$enabled; Server="socks5://127.0.0.1:$($upstream.LocalEndpoint.Port)"
            Apps=@('C:\Example\App With Spaces.exe'); Domains=@('Selected.Test','*.selected.test','пример.рф') }
        $source = Join-Path $tempDir 'profile.json'
        $config = Join-Path $tempDir 'config.json'
        $profile | ConvertTo-Json | Set-Content $source
        $build = Start-Process $DesktopExe -ArgumentList ('--check-profile "{0}" "{1}"' -f $source,$config) -Wait -PassThru
        if ($build.ExitCode -ne 0) { throw 'Cannot generate profile.' }
        & $EngineExe check -c $config
        if ($LASTEXITCODE) { throw 'Production TUN configuration rejected.' }
        $j = Get-Content $config -Raw | ConvertFrom-Json -AsHashtable
        $rule = @($j.route.rules | Where-Object { $_.Contains('process_path_regex') })[0]
        if (!('C:\Example\App With Spaces.exe' -match $rule.process_path_regex[0]) -or
            ('C:\Example\App With Spaces.exe.old' -match $rule.process_path_regex[0])) { throw 'Invalid process matcher.' }
        $domainRule = @($j.route.rules | Where-Object { $_.Contains('domain_suffix') })[0]
        if ($domainRule.domain_suffix.Count -ne 2 -or $domainRule.domain_suffix -notcontains 'xn--e1afmkfd.xn--p1ai') {
            throw 'Domain normalization failed.'
        }
        $portReservation = Listener
        $port = $portReservation.LocalEndpoint.Port
        $portReservation.Stop()
        $j.inbounds = @(@{type='mixed'; listen='127.0.0.1'; listen_port=$port})
        $j.Remove('experimental')
        $j.dns.servers[0].server = '127.0.0.1'
        $j | ConvertTo-Json -Depth 16 | Set-Content $config
        $process = Start-Process $EngineExe -ArgumentList ('run -c "{0}"' -f $config) -PassThru -WindowStyle Hidden
        try {
            $ready = $false
            for ($i=0; $i -lt 60 -and !$ready; $i++) {
                try { ([Net.Sockets.TcpClient]::new('127.0.0.1', $port)).Dispose(); $ready = $true }
                catch { Start-Sleep -Milliseconds 50 }
            }
            if (!$ready) { throw 'Test engine failed to start.' }
            $client = Send-Request $port "127.0.0.1:$($direct.LocalEndpoint.Port)"
            $connection = Await-Connection $direct
            $connection.Dispose()
            $client.Dispose()
            $client = Send-Request $port 'sub.selected.test'
            if ($enabled) {
                $connection = Await-Connection $upstream
                $connection.GetStream().ReadTimeout = 4000
                if ($connection.GetStream().ReadByte() -ne 5) { throw 'Expected SOCKS5 handshake.' }
                $connection.Dispose()
            } else {
                $reader = [IO.StreamReader]::new($client.GetStream())
                $response = ''
                try { $response = $reader.ReadToEnd() }
                catch {
                    $cause = $_.Exception.GetBaseException()
                    if ($cause -isnot [Net.Sockets.SocketException] -or $cause.SocketErrorCode -ne 'ConnectionReset') { throw }
                }
                if ($response -match '^HTTP/\S+ 2' -or $upstream.Pending() -or $direct.Pending()) {
                    throw 'Blocked traffic reached an outbound.'
                }
            }
            $client.Dispose()
        } finally {
            if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
            $process.Dispose()
        }
    }
    Write-Output 'PASS: production configuration, app path, IDN, domain suffix, SOCKS5, direct and reject.'
} finally {
    $upstream.Stop()
    $direct.Stop()
    # Only remove the specific files produced above.
    foreach ($name in 'profile.json','config.json') { [IO.File]::Delete((Join-Path $tempDir $name)) }
    [IO.Directory]::Delete($tempDir.FullName)
}
