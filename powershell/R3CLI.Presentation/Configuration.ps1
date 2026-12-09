function Resolve-R3CliFileSystemPath {
    param([string] $Path)

    $provider = $null
    $drive = $null
    $absolutePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath(
        $Path, [ref] $provider, [ref] $drive)
    if ($provider.Name -cne 'FileSystem') { throw "Expected a file system path: $Path" }
    $absolutePath
}

function New-R3CliOutputConfiguration {
    [CmdletBinding(DefaultParameterSetName = 'Default')]
    param(
        [Parameter(Mandatory, Position = 0, ParameterSetName = 'Path')][ValidateNotNullOrWhiteSpace()][string] $Path,
        [Parameter(Mandatory, ParameterSetName = 'Environment')][switch] $FromEnvironment,
        [ValidatePattern('^#[0-9A-Fa-f]{6}$')][string] $TerminalBackground
    )

    $selection = if ($FromEnvironment) { [Environment]::GetEnvironmentVariable('R3CLI_CONFIG') } else { $Path }
    $absolutePath = $null
    if (-not [string]::IsNullOrWhiteSpace($selection)) {
        try {
            $absolutePath = Resolve-R3CliFileSystemPath $selection
        } catch {
            $PSCmdlet.ThrowTerminatingError([Management.Automation.ErrorRecord]::new(
                $_.Exception, 'Configuration.Invalid', 'InvalidArgument', $selection))
        }
    }

    [pscustomobject]@{
        PSTypeName = 'R3Cli.Presentation.OutputConfiguration'
        Path = $absolutePath
        TerminalBackground = if ($PSBoundParameters.ContainsKey('TerminalBackground')) { $TerminalBackground }
    }
}
