$script:R3CliFrameLimit = 8 * 1024 * 1024
$script:R3CliUtf8 = [Text.UTF8Encoding]::new($false, $true)

function Read-R3CliFrame {
    param([object] $Connection, [Diagnostics.Stopwatch] $Startup)

    $line = [IO.MemoryStream]::new()
    try {
        while ($true) {
            if ($Connection.Offset -eq $Connection.Length) {
                if ($null -ne $Startup) {
                    $remaining = 10000 - $Startup.ElapsedMilliseconds
                    if ($remaining -le 0) { throw 'The R3CLI bridge did not authenticate within ten seconds.' }
                    $Connection.Stream.ReadTimeout = [int] $remaining
                }
                $Connection.Length = $Connection.Stream.Read($Connection.Buffer, 0, $Connection.Buffer.Length)
                $Connection.Offset = 0
                if ($Connection.Length -eq 0) { throw 'The R3CLI bridge closed without a complete response.' }
            }
            $length = $Connection.Length - $Connection.Offset
            $separator = [Array]::IndexOf($Connection.Buffer, [byte] 10, $Connection.Offset, $length)
            if ($separator -ge 0) { $length = $separator - $Connection.Offset }
            if ($line.Length + $length -gt $script:R3CliFrameLimit + 1) { throw 'The R3CLI response exceeds the frame limit.' }
            $line.Write($Connection.Buffer, $Connection.Offset, $length)
            $Connection.Offset += $length
            if ($separator -lt 0) { continue }

            $Connection.Offset++
            $length = [int] $line.Length
            $buffer = $line.GetBuffer()
            if ($length -gt 0 -and $buffer[$length - 1] -eq 13) { $length-- }
            if ($length -gt $script:R3CliFrameLimit) { throw 'The R3CLI response exceeds the frame limit.' }
            return $script:R3CliUtf8.GetString($buffer, 0, $length)
        }
    } finally { $line.Dispose() }
}

function Open-R3CliLocalConnection {
    param([object] $Launch)

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $startup = [Diagnostics.Stopwatch]::StartNew()
    $process = $null
    $connected = $false
    try {
        $listener.Start()
        $token = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
        $process = New-R3CliProcess $Launch @('--session-v2') -InheritOutput
        $process.StandardInput.WriteLine((ConvertTo-R3CliWireJson @{
            version = 2; port = $listener.LocalEndpoint.Port; token = $token
        }))
        $process.StandardInput.Close()

        while ($startup.ElapsedMilliseconds -lt 10000) {
            if ($process.HasExited) { throw 'The R3CLI bridge exited during session startup.' }
            if (-not $listener.Pending()) {
                Start-Sleep -Milliseconds 20
                continue
            }
            $client = $listener.AcceptTcpClient()
            try {
                $client.NoDelay = $true
                $connection = [pscustomobject]@{
                    Client = $client; Stream = $client.GetStream(); Buffer = [byte[]]::new(8192); Offset = 0; Length = 0
                }
                $hello = ConvertFrom-Json -AsHashtable -InputObject (Read-R3CliFrame $connection $startup)
                if ($hello -is [Collections.IDictionary] -and $hello['version'] -eq 2 -and
                    $hello['op'] -ceq 'hello' -and $hello['token'] -ceq $token) {
                    $connection.Stream.ReadTimeout = -1
                    $connected = $true
                    return @{ Process = $process; Connection = $connection }
                }
            } catch {
                if ($process.HasExited) { throw }
            } finally {
                if (-not $connected) { $client.Dispose() }
            }
        }
        throw 'The R3CLI bridge did not authenticate within ten seconds.'
    } finally {
        $listener.Stop()
        if (-not $connected -and $null -ne $process) { Stop-R3CliProcess $process }
    }
}
