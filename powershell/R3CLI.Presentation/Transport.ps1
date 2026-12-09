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
    param([object] $Launch, [string[]] $Arguments, [switch] $InheritOutput)

    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = -not $InheritOutput
    $start.RedirectStandardError = -not $InheritOutput
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false, $true)
    if (-not $InheritOutput) {
        $start.StandardOutputEncoding = $script:R3CliUtf8
        $start.StandardErrorEncoding = $script:R3CliUtf8
    }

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
    [void] $script:SessionOrder.Remove($State.Id)
    if ($script:CurrentSessionId -eq $State.Id) {
        $script:CurrentSessionId = if ($script:SessionOrder.Count) { $script:SessionOrder[$script:SessionOrder.Count - 1] }
    }
    try { $State.Connection.Client.Dispose() } finally { Stop-R3CliProcess $State.Process }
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
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write($Json)
        $process.StandardInput.Close()
        if (-not $process.WaitForExit(30000)) {
            throw [Management.Automation.ErrorRecord]::new(
                [TimeoutException]::new("R3CLI bridge $Operation did not finish within 30 seconds."),
                'Bridge.Transport', 'OperationTimeout', $Operation)
        }
        $response = $stdout.GetAwaiter().GetResult()
        $details = $stderr.GetAwaiter().GetResult().Trim()
        if ($process.ExitCode -ne 0) {
            if (-not $details) { $details = "R3CLI bridge $Operation failed with exit code $($process.ExitCode)." }
            throw [Management.Automation.ErrorRecord]::new(
                [ArgumentException]::new($details), 'Bridge.InvalidInput', 'InvalidData', $Operation)
        }
        if ([string]::IsNullOrWhiteSpace($response)) {
            throw [Management.Automation.ErrorRecord]::new(
                [IO.InvalidDataException]::new("R3CLI bridge $Operation returned no response."),
                'Bridge.Protocol', 'InvalidData', $Operation)
        }
        $response.Trim()
    } finally {
        Stop-R3CliProcess $process
    }
}

function Invoke-R3CliRequest {
    param([object] $State, [string] $Operation, [System.Collections.IDictionary] $Fields = @{}, [hashtable] $PendingBindings)

    Assert-R3CliMutable
    if ($State.Closed) { throw 'The R3CLI session is closed.' }
    if ($State.Process.HasExited) {
        Close-R3CliTransport $State
        throw 'The R3CLI bridge process has exited.'
    }

    $nextId = $State.NextId + 1
    $request = [ordered]@{ version = 2; id = $nextId; op = $Operation }
    foreach ($key in $Fields.Keys) { $request[$key] = $Fields[$key] }
    $bytes = $script:R3CliUtf8.GetBytes((ConvertTo-R3CliWireJson $request) + "`n")
    if ($bytes.Length -gt $script:R3CliFrameLimit + 1) { throw 'The R3CLI request exceeds the frame limit.' }
    try {
        $State.Connection.Stream.Write($bytes, 0, $bytes.Length)
        $reply = ConvertFrom-Json -InputObject (Read-R3CliFrame $State.Connection) -AsHashtable -ErrorAction Stop
        if ($reply -isnot [Collections.IDictionary] -or $reply['version'] -ne 2 -or $reply['id'] -ne $nextId -or
            $reply['ok'] -isnot [bool] -or ($reply['ok'] -and $reply['op'] -cne $Operation) -or
            (-not $reply['ok'] -and $reply['error'] -isnot [Collections.IDictionary])) {
            throw 'The R3CLI bridge returned an invalid response.'
        }
    } catch {
        Close-R3CliTransport $State
        throw
    }

    $State.NextId = $nextId
    if (-not $reply['ok']) {
        $failure = $reply['error']
        $code = $failure['code']
        $message = $failure['message']
        throw [System.Management.Automation.ErrorRecord]::new(
            [ArgumentException]::new($message), $code, 'InvalidData', $failure['path'])
    }
    if ($Operation -cin @('show', 'update', 'close', 'remove', 'bind-update', 'finish-task')) {
        Sync-R3CliBindings $State $reply $PendingBindings
    }
    $reply
}

function Start-R3CliSession {
    [CmdletBinding()]
    param([string] $BridgePath, [string] $DotNetPath, [string] $ConfigPath,
        [object] $Configuration, [ValidateSet('stderr', 'stdout')][string] $Output = 'stderr',
        [ValidateNotNullOrWhiteSpace()][string] $OutputFile)

    Assert-R3CliMutable
    if ($PSBoundParameters.ContainsKey('Configuration')) {
        if ($PSBoundParameters.ContainsKey('ConfigPath')) { throw 'Choose Configuration or ConfigPath.' }
        if ($null -eq $Configuration -or
            $Configuration.PSObject.TypeNames -notcontains 'R3Cli.Presentation.OutputConfiguration') {
            throw 'Expected preferences created by New-R3CliOutputConfiguration.'
        }
    } elseif ($ConfigPath -and -not [string]::IsNullOrWhiteSpace($ConfigPath)) {
        $Configuration = New-R3CliOutputConfiguration -Path $ConfigPath
    } elseif (-not $ConfigPath) {
        $Configuration = New-R3CliOutputConfiguration -FromEnvironment
    } else {
        $Configuration = New-R3CliOutputConfiguration
    }

    $fields = @{ output = @{ kind = $Output.ToLowerInvariant() }; config = @{} }
    if ($OutputFile) {
        if ($Output -ieq 'stdout') { throw 'Choose stdout or an output file.' }
        $fields.output = @{ kind = 'file'; path = Resolve-R3CliFileSystemPath $OutputFile }
    }
    if ($Configuration.Path) { $fields.config.path = $Configuration.Path }
    if ($Configuration.TerminalBackground) { $fields.config.terminalBackground = $Configuration.TerminalBackground }

    $launch = Get-R3CliLaunchSpec $BridgePath $DotNetPath
    $local = Open-R3CliLocalConnection $launch
    $state = [pscustomobject]@{
        Id = [Guid]::NewGuid().ToString()
        Process = $local.Process
        Connection = $local.Connection
        Launch = $launch
        NextId = [long]0
        Bindings = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
        Closed = $false
    }
    try {
        $null = Invoke-R3CliRequest $state 'open' $fields
    } catch {
        Close-R3CliTransport $state
        throw
    }
    $script:Sessions.Add($state.Id, $state)
    $script:SessionOrder.Add($state.Id)
    $script:CurrentSessionId = $state.Id
    [pscustomobject]@{ PSTypeName = 'R3Cli.Presentation.Session'; Id = $state.Id }
}

function Get-R3CliSessionState {
    param([AllowNull()][object] $Session)

    if ($null -ne $Session) {
        if ($Session.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Session') { throw 'Expected an R3CLI session.' }
        $id = $Session.Id
    } else {
        while ($script:CurrentSessionId -and $script:Sessions[$script:CurrentSessionId].Process.HasExited) {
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
    if (-not $Handle.SessionId) { throw 'The R3CLI view handle has not been mounted.' }
    if (-not $script:Sessions.ContainsKey($Handle.SessionId)) { throw 'The session that owns this R3CLI view is closed.' }
    $script:Sessions[$Handle.SessionId]
}

function Stop-R3CliSession {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromPipeline)][object] $Session)

    process {
        Assert-R3CliMutable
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
        Assert-R3CliMutable
        $state = Get-R3CliSessionState $Session
        $kind = if ($content.Count -eq 1 -and $content[0] -is [Collections.IDictionary] -and
            $content[0]['kind'] -cin @('activity-display', 'progress-display')) { 'task' } else { 'view' }
        $reply = Set-R3CliPlacement $state 'show' $content @{ rootKind = $kind }
        $handle = New-R3CliReservedHandle $kind
        $handle.Id = $reply['handle']
        $handle.SessionId = $state.Id
        $handle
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
        Assert-R3CliMutable
        $state = Get-R3CliHandleState $Handle
        $null = Set-R3CliPlacement $state 'update' $content @{ handle = $Handle.Id }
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
