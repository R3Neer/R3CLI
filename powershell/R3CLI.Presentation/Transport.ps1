function Get-R3CliLaunchSpec {
    param([string] $BridgePath, [string] $DotNetPath)

    if (-not $BridgePath) { $BridgePath = [Environment]::GetEnvironmentVariable('R3CLI_BRIDGE') }
    if (-not $BridgePath) {
        $candidate = Join-Path $PSScriptRoot '../../src/R3Cli.Bridge/bin/Debug/net11.0/R3Cli.Bridge.dll'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $BridgePath = $candidate }
    }
    if (-not $BridgePath) {
        throw 'Set R3CLI_BRIDGE or pass -BridgePath with the R3Cli.Bridge executable or DLL.'
    }
    $BridgePath = (Resolve-Path -LiteralPath $BridgePath -ErrorAction Stop).ProviderPath
    if (-not (Test-Path -LiteralPath $BridgePath -PathType Leaf)) { throw "Bridge is not a file: $BridgePath" }

    if (-not $DotNetPath) { $DotNetPath = [Environment]::GetEnvironmentVariable('R3CLI_DOTNET') }
    if (-not $DotNetPath) { $DotNetPath = 'dotnet' }
    if ($DotNetPath.Contains([IO.Path]::DirectorySeparatorChar) -or $DotNetPath.Contains([IO.Path]::AltDirectorySeparatorChar)) {
        $DotNetPath = (Resolve-Path -LiteralPath $DotNetPath -ErrorAction Stop).ProviderPath
    }
    [pscustomobject]@{ BridgePath = $BridgePath; DotNetPath = $DotNetPath }
}

function New-R3CliProcess {
    param([object] $Launch, [string[]] $Arguments)

    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $false
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false, $true)
    $start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false, $true)

    if ([IO.Path]::GetExtension($Launch.BridgePath) -ieq '.dll') {
        $start.FileName = $Launch.DotNetPath
        $start.ArgumentList.Add($Launch.BridgePath)
    } else {
        $start.FileName = $Launch.BridgePath
    }
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }

    $process = [Diagnostics.Process]::Start($start)
    $process.StandardInput.NewLine = [string][char]10
    $process
}

function Stop-R3CliProcess {
    param([Diagnostics.Process] $Process)

    try {
        $Process.StandardInput.Close()
        if (-not $Process.WaitForExit(3000)) {
            $Process.Kill()
            $Process.WaitForExit()
        }
    } finally {
        $Process.Dispose()
    }
}

function Close-R3CliTransport {
    param([object] $State)

    if ($State.Closed) { return }
    $State.Closed = $true
    [void] $script:Sessions.Remove($State.Id)
    if ($script:CurrentSessionId -eq $State.Id) { $script:CurrentSessionId = $null }
    Stop-R3CliProcess $State.Process
}

function ConvertTo-R3CliWireJson {
    param([AllowNull()][object] $InputObject)
    ConvertTo-Json -InputObject $InputObject -Depth 100 -Compress -WarningAction Stop
}

function Invoke-R3CliOneShot {
    param([string] $Operation, [string] $Json, [object] $Launch = $null, [string[]] $Arguments = @())

    if ($null -eq $Launch) {
        if ($script:CurrentSessionId -and $script:Sessions.ContainsKey($script:CurrentSessionId)) {
            $Launch = $script:Sessions[$script:CurrentSessionId].Launch
        } else {
            $Launch = Get-R3CliLaunchSpec
        }
    }

    $process = New-R3CliProcess $Launch (@($Operation) + @($Arguments | Where-Object { $null -ne $_ }))
    try {
        $process.StandardInput.Write($Json)
        $process.StandardInput.Close()
        $response = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "R3CLI bridge $Operation failed with exit code $($process.ExitCode)."
        }
        if ([string]::IsNullOrWhiteSpace($response)) {
            throw "R3CLI bridge $Operation returned no response."
        }
        $response.Trim()
    } finally {
        Stop-R3CliProcess $process
    }
}

function Invoke-R3CliRequest {
    param([object] $State, [string] $Operation, [System.Collections.IDictionary] $Fields = @{})

    if ($State.Closed -or $State.Process.HasExited) { throw 'The R3CLI session is closed.' }

    $State.NextId++
    $request = [ordered]@{ version = 1; id = $State.NextId; op = $Operation }
    foreach ($key in $Fields.Keys) { $request[$key] = $Fields[$key] }
    $json = ConvertTo-R3CliWireJson $request
    try {
        $State.Process.StandardInput.WriteLine($json)
        $State.Process.StandardInput.Flush()
        $line = $State.Process.StandardOutput.ReadLine()
        if ($null -eq $line) { throw 'The R3CLI bridge closed without a response.' }
        $reply = ConvertFrom-Json -InputObject $line -AsHashtable -ErrorAction Stop
        if ($reply['version'] -ne 1 -or $reply['id'] -ne $State.NextId -or $reply['ok'] -isnot [bool] -or
            ($reply['ok'] -and $reply['op'] -cne $Operation)) {
            throw 'The R3CLI bridge returned an invalid response.'
        }
    } catch {
        Close-R3CliTransport $State
        throw
    }

    if (-not $reply['ok']) {
        $failure = $reply['error']
        $code = $failure['code']
        $message = $failure['message']
        throw [System.Management.Automation.ErrorRecord]::new(
            [ArgumentException]::new($message), $code, 'InvalidData', $failure['path'])
    }
    $reply
}

function Start-R3CliSession {
    [CmdletBinding()]
    param([string] $BridgePath, [string] $DotNetPath, [string] $ConfigPath)

    $launch = Get-R3CliLaunchSpec $BridgePath $DotNetPath
    if (-not $ConfigPath) { $ConfigPath = [Environment]::GetEnvironmentVariable('R3CLI_CONFIG') }
    $arguments = @('--session')
    if ($ConfigPath) { $arguments += @('--config', (Resolve-Path -LiteralPath $ConfigPath -ErrorAction Stop).ProviderPath) }
    $state = [pscustomobject]@{
        Id = [Guid]::NewGuid().ToString()
        Process = New-R3CliProcess $launch $arguments
        Launch = $launch
        NextId = [long]0
        Closed = $false
    }
    try {
        $null = Invoke-R3CliRequest $state 'open' @{ output = 'stderr' }
    } catch {
        Close-R3CliTransport $state
        throw
    }
    $script:Sessions.Add($state.Id, $state)
    $script:CurrentSessionId = $state.Id
    [pscustomobject]@{ PSTypeName = 'R3Cli.Presentation.Session'; Id = $state.Id }
}

function Get-R3CliSessionState {
    param([AllowNull()][object] $Session)

    if ($null -ne $Session) {
        if ($Session.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Session') { throw 'Expected an R3CLI session.' }
        $id = $Session.Id
    } else {
        if ($script:CurrentSessionId -and $script:Sessions[$script:CurrentSessionId].Process.HasExited) {
            Close-R3CliTransport $script:Sessions[$script:CurrentSessionId]
        }
        if (-not $script:CurrentSessionId) { $null = Start-R3CliSession }
        $id = $script:CurrentSessionId
    }
    if (-not $script:Sessions.ContainsKey($id)) { throw 'The R3CLI session is closed.' }
    $script:Sessions[$id]
}

function Get-R3CliHandleState {
    param([object] $Handle)

    if ($Handle.PSObject.TypeNames -notcontains 'R3Cli.Presentation.ViewHandle') { throw 'Expected an R3CLI view handle.' }
    if (-not $script:Sessions.ContainsKey($Handle.SessionId)) { throw 'The session that owns this R3CLI view is closed.' }
    $script:Sessions[$Handle.SessionId]
}

function Stop-R3CliSession {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromPipeline)][object] $Session)

    process {
        if ($null -ne $Session -or $script:CurrentSessionId) {
            if ($null -ne $Session -and $Session.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Session') {
                throw 'Expected an R3CLI session.'
            }
            $id = if ($null -ne $Session) { $Session.Id } else { $script:CurrentSessionId }
            if ($script:Sessions.ContainsKey($id)) {
                $state = $script:Sessions[$id]
                try {
                    if (-not $state.Process.HasExited) { $null = Invoke-R3CliRequest $state 'close-session' }
                } finally {
                    Close-R3CliTransport $state
                }
            }
        }
    }
}

function Show-R3Cli {
    [CmdletBinding()]
    param(
        [Parameter(Position = 0, ValueFromPipeline, ValueFromRemainingArguments)]
        [AllowEmptyCollection()][object[]] $InputObject = @(),
        [object] $Session
    )
    begin { $content = [Collections.Generic.List[object]]::new() }
    process { foreach ($item in $InputObject) { $content.Add($item) } }
    end {
        $state = Get-R3CliSessionState $Session
        $inputs = @($content | ForEach-Object { ConvertTo-R3CliInput $_ $state.Launch })
        $reply = Invoke-R3CliRequest $state 'show' @{ inputs = $inputs }
        [pscustomobject]@{ PSTypeName = 'R3Cli.Presentation.ViewHandle'; Id = $reply['handle']; SessionId = $state.Id }
    }
}

function Update-R3Cli {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Handle,
        [Parameter(Position = 1, ValueFromPipeline, ValueFromRemainingArguments)]
        [AllowEmptyCollection()][object[]] $InputObject = @()
    )
    begin { $content = [Collections.Generic.List[object]]::new() }
    process { foreach ($item in $InputObject) { $content.Add($item) } }
    end {
        $state = Get-R3CliHandleState $Handle
        $inputs = @($content | ForEach-Object { ConvertTo-R3CliInput $_ $state.Launch })
        $reply = Invoke-R3CliRequest $state 'update' @{ handle = $Handle.Id; inputs = $inputs }
        if ($reply['handle'] -cne $Handle.Id) { throw 'The R3CLI bridge changed a view handle during update.' }
        $Handle
    }
}

function Close-R3Cli {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $Handle)
    process { $null = Invoke-R3CliRequest (Get-R3CliHandleState $Handle) 'close' @{ handle = $Handle.Id } }
}

function Remove-R3Cli {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $Handle)
    process { $null = Invoke-R3CliRequest (Get-R3CliHandleState $Handle) 'remove' @{ handle = $Handle.Id } }
}

function ConvertTo-R3CliJson {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $InputObject,
        [string] $BridgePath,
        [string] $DotNetPath
    )
    process {
        $launch = if ($BridgePath -or $DotNetPath) { Get-R3CliLaunchSpec $BridgePath $DotNetPath }
        $inputValue = ConvertTo-R3CliInput $InputObject $launch
        Invoke-R3CliOneShot '--normalize-component' (ConvertTo-R3CliWireJson $inputValue) $launch
    }
}
