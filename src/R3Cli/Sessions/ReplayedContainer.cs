namespace R3Cli.Sessions;

/// <summary>Replays a validated composition while exposing its addressable child views to the session.</summary>
/// <param name="Shell">The validated component description.</param>
/// <param name="ChildField">The description field filled with mounted children.</param>
/// <param name="Children">The components or views at that field.</param>
internal sealed record ReplayedContainer(ComponentDescription Shell, string ChildField, IComponent[] Children) : IComponent
{
    /// <inheritdoc />
    public ComponentDescription ToDescription() => Shell;
}
