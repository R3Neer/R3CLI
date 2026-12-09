namespace R3Cli;

/// <summary>Controls the lifetime of a mounted presentation.</summary>
public interface IPresentationHandle
{
    /// <summary>Freezes the presentation at its current state and leaves it visible.</summary>
    void Close();

    /// <summary>Removes the presentation from its group and erases its rows when the session can repaint them.</summary>
    void Remove();
}
