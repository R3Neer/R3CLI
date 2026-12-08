using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Identifies a reserved or mounted view. The mounting session owns its updates and lifetime.</summary>
public sealed class ViewHandle
{
    private OutputSession? _owner;

    internal ViewHandle() { }

    internal OutputSession? Owner => Volatile.Read(ref _owner);
    internal ViewState State { get; set; }
    internal void Bind(OutputSession owner) => Volatile.Write(ref _owner, owner);
}

internal enum ViewState { Active, Closed, Removed }
