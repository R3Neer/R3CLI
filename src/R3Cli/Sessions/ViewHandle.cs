using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Identifies a reserved or mounted view. The mounting session owns its updates and lifetime.</summary>
public sealed class ViewHandle : IPresentationHandle
{
    private OutputSession? _owner;

    /// <summary>Creates an unbound handle that will be assigned to its owning output session at commit.</summary>
    internal ViewHandle() { }

    /// <summary>Gets the session which owns the handle, or null before it has been mounted.</summary>
    internal OutputSession? Owner => Volatile.Read(ref _owner);
    /// <summary>Gets or sets the lifecycle state maintained by the owning session.</summary>
    internal ViewState State { get; set; }
    /// <summary>Associates the reserved handle with its owning session at commit.</summary>
    internal void Bind(OutputSession owner) => Volatile.Write(ref _owner, owner);

    /// <inheritdoc />
    void IPresentationHandle.Close() => Output.Close(this);

    /// <inheritdoc />
    void IPresentationHandle.Remove() => Output.Remove(this);
}

/// <summary>Identifies the lifecycle state of a mounted handle.</summary>
internal enum ViewState
{
    /// <summary>Accepts updates while the handle has no closed ancestor.</summary>
    Active,

    /// <summary>Retains the current content and prevents updates within the closed group.</summary>
    Closed,

    /// <summary>Has no mounted content and cannot be mounted again.</summary>
    Removed
}
