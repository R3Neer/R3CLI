using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Owns the active presentation session in the current logical execution context.</summary>
public sealed class OutputScope : IDisposable
{
    internal OutputScope(OutputSession session, OutputScope? previous)
    {
        Session = session;
        Previous = previous;
    }

    internal OutputSession Session { get; }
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
