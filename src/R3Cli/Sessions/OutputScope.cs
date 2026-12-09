using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Owns the active presentation session in the current logical execution context.</summary>
public sealed class OutputScope : IDisposable
{
    /// <summary>Associates a presentation session with the enclosing scope to restore on disposal.</summary>
    internal OutputScope(OutputSession session, OutputScope? previous)
    {
        Session = session;
        Previous = previous;
    }

    /// <summary>Gets the presentation session active inside this scope.</summary>
    internal OutputSession Session { get; }
    /// <summary>Gets the enclosing scope to restore after this scope ends.</summary>
    internal OutputScope? Previous { get; }
    private bool _disposed;

    /// <summary>Ends this session and restores its enclosing scope. Nested scopes must be disposed first.</summary>
    /// <exception cref="InvalidOperationException">The scope is not the active scope for the current execution context.</exception>
    public void Dispose()
    {
        if (_disposed)
            return;
        Output.End(this);
        _disposed = true;
    }
}
