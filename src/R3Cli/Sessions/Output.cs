using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Creates output scopes, shows components and manages the resulting view handles.</summary>
public static class Output
{
    private static readonly AsyncLocal<OutputScope?> Current = new();

    /// <summary>Opens a scope for this logical execution context and uses it for subsequent Show calls.</summary>
    /// <param name="channel">The actual process standard stream to write to.</param>
    /// <returns>A scope that restores the enclosing output session when disposed.</returns>
    public static OutputScope Use(StandardChannel channel) => Use(channel, OutputConfiguration.Default);

    /// <summary>Opens a scope for this logical execution context and uses it for subsequent Show calls.</summary>
    /// <param name="writer">The destination writer. The caller retains ownership.</param>
    /// <returns>A scope that restores the enclosing output session when disposed.</returns>
    public static OutputScope Use(TextWriter writer) => Use(writer, OutputConfiguration.Default);

    /// <summary>Opens a scope for this logical execution context and uses it for subsequent Show calls.</summary>
    /// <param name="channel">The actual process standard stream to write to.</param>
    /// <param name="configuration">The preferences to use within the scope.</param>
    /// <returns>A scope that restores the enclosing output session when disposed.</returns>
    public static OutputScope Use(StandardChannel channel, OutputConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Push(OutputDestination.Open(channel, configuration, applyOuterSpacing: true));
    }

    /// <summary>Opens a scope for this logical execution context and uses it for subsequent Show calls.</summary>
    /// <param name="writer">The destination writer. The caller retains ownership.</param>
    /// <param name="configuration">The preferences to use within the scope.</param>
    /// <returns>A scope that restores the enclosing output session when disposed.</returns>
    public static OutputScope Use(TextWriter writer, OutputConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(configuration);
        return Push(new(writer, configuration, applyOuterSpacing: true));
    }

    /// <summary>Opens a standard-stream session for an adapter that supplies its own outer response spacing.</summary>
    internal static OutputScope UseAdapter(StandardChannel channel, OutputConfiguration configuration) =>
        Push(OutputDestination.Open(channel, configuration, applyOuterSpacing: false));

    /// <summary>Writes a response in the current output scope and mounts any contained views.</summary>
    /// <param name="content">The components, in the order they are written.</param>
    /// <returns>The handle of the mounted response.</returns>
    /// <exception cref="InvalidOperationException">There is no active output scope, or the content contains an invalid view placement.</exception>
    public static ViewHandle Show(params IEnumerable<ComponentInput> content) =>
        Show(ContentCapture.Blocks(content));

    /// <summary>Writes a response in the current output scope and mounts any contained views.</summary>
    /// <param name="content">The components, in the order they are written.</param>
    /// <returns>The handle of the mounted response.</returns>
    /// <exception cref="InvalidOperationException">There is no active output scope, or the content contains an invalid view placement.</exception>
    public static ViewHandle Show(IEnumerable<IComponent> content) =>
        (Current.Value?.Session ?? throw new InvalidOperationException("Open an output scope before showing content.")).Show(content);

    /// <summary>Replaces a mounted view while preserving its handle.</summary>
    /// <remarks>An interactive destination may repaint an owned region. A redirected destination writes the new snapshot after the previous one.</remarks>
    /// <param name="view">The handle of the mounted view.</param>
    /// <param name="content">The complete replacement content in presentation order.</param>
    /// <returns>The same mounted handle that was supplied.</returns>
    public static ViewHandle Update(this ViewHandle view, params IEnumerable<ComponentInput> content) =>
        Update(view, ContentCapture.Blocks(content));

    /// <summary>Replaces a mounted view while preserving its handle.</summary>
    /// <remarks>An interactive destination may repaint an owned region. A redirected destination writes the new snapshot after the previous one.</remarks>
    /// <param name="view">The handle of the mounted view.</param>
    /// <param name="content">The complete replacement content in presentation order.</param>
    /// <returns>The same mounted handle that was supplied.</returns>
    public static ViewHandle Update(this ViewHandle view, IEnumerable<IComponent> content) =>
        OwnerOf(view).Update(view, content);

    /// <summary>Freezes the view and its descendants, leaving their current presentation visible.</summary>
    /// <param name="view">The handle of the mounted view.</param>
    public static void Close(this ViewHandle view) => OwnerOf(view).Close(view);

    /// <summary>Removes a mounted view and invalidates its subtree. Erases its rows when the session still owns the terminal region.</summary>
    /// <remarks>Append-only destinations retain output already written.</remarks>
    /// <param name="view">The handle of the mounted view.</param>
    public static void Remove(this ViewHandle view) => OwnerOf(view).Remove(view);

    /// <summary>Writes a response in the current output scope and mounts any contained views.</summary>
    /// <param name="component">The component to display.</param>
    /// <returns>The handle of the mounted response.</returns>
    /// <exception cref="InvalidOperationException">There is no active output scope, or the content contains an invalid view placement.</exception>
    public static ViewHandle Show(this IComponent component) => Show(Enumerable.Repeat(component, 1));

    /// <summary>Shows a task in the current output scope with typed controls for updates and completion.</summary>
    /// <param name="task">The task display to mount.</param>
    /// <returns>The handle for the mounted task.</returns>
    public static TaskHandle Show(this TaskDisplay task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return new TaskHandle(Show((IComponent)task));
    }

    /// <summary>Serializes a component description in the versioned presentation JSON format.</summary>
    /// <remarks>This operation does not require an open output scope.</remarks>
    /// <param name="component">The component to describe and serialize.</param>
    /// <returns>The versioned presentation document as JSON text.</returns>
    public static string ToJson(this IComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var description = component.ToDescription();
        return BoundDescriptions.RefreshStale(description).ToJson();
    }

    /// <summary>Serializes a component description in the versioned presentation JSON format.</summary>
    /// <remarks>This operation does not require an open output scope.</remarks>
    /// <param name="description">The captured component description to serialize.</param>
    /// <returns>The versioned presentation document as JSON text.</returns>
    public static string ToJson(this ComponentDescription description) => Description.ToJson(description);

    private static OutputSession OwnerOf(ViewHandle view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Owner ?? throw new InvalidOperationException("The view has not been mounted.");
    }

    private static OutputScope Push(OutputSession session)
    {
        var scope = new OutputScope(session, Current.Value);
        Current.Value = scope;
        return scope;
    }

    /// <summary>Disposes the active presentation session and restores its enclosing scope.</summary>
    internal static void End(OutputScope scope)
    {
        if (Current.Value != scope)
            throw new InvalidOperationException("Output scopes must be disposed in reverse order.");
        scope.Session.Dispose();
        Current.Value = scope.Previous;
    }
}
