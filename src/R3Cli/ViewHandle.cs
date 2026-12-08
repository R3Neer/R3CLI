namespace R3Cli;

public sealed class ViewHandle
{
    private OutputSession? _owner;

    internal ViewHandle() { }

    internal OutputSession? Owner => Volatile.Read(ref _owner);
    internal ViewState State { get; set; }
    internal void Bind(OutputSession owner) => Volatile.Write(ref _owner, owner);
}

internal enum ViewState { Active, Closed, Removed }
