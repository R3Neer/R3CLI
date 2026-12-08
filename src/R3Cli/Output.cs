using System.Text;

namespace R3Cli;

public enum StandardChannel { Stdout, Stderr }

public static class Output
{
    private static readonly AsyncLocal<OutputScope?> Current = new();

    public static OutputScope Use(StandardChannel channel) => Push(OutputSession.For(channel));
    public static OutputScope Use(TextWriter writer) => Push(new(writer ?? throw new ArgumentNullException(nameof(writer))));

    public static ViewHandle Show(params IEnumerable<ComponentInput> content) =>
        Show(content.Select(Normalize));

    public static ViewHandle Show(IEnumerable<IComponent> content) =>
        (Current.Value?.Session ?? throw new InvalidOperationException("Open an output scope before showing content.")).Show(content);

    public static ViewHandle Update(this ViewHandle view, params IEnumerable<ComponentInput> content) =>
        Update(view, content.Select(Normalize));

    public static ViewHandle Update(this ViewHandle view, IEnumerable<IComponent> content) =>
        view.Session.Update(view, content);

    public static void Close(this ViewHandle view) => view.Session.Close(view);
    public static void Remove(this ViewHandle view) => view.Session.Remove(view);

    public static ViewHandle Show(this IComponent component) => Show(Enumerable.Repeat(component, 1));
    public static string ToJson(this IComponent component) => component.ToDescription().ToJson();
    public static string ToJson(this ComponentDescription description) => Description.ToJson(description);

    private static IComponent Normalize(ComponentInput input) => input.Value switch
    {
        IComponent component => component,
        string text => new Text(text),
        _ => throw new ArgumentException("Expected a component or string.")
    };

    private static OutputScope Push(OutputSession session)
    {
        var scope = new OutputScope(session, Current.Value);
        Current.Value = scope;
        return scope;
    }

    internal static void End(OutputScope scope)
    {
        if (Current.Value != scope)
            throw new InvalidOperationException("Output scopes must be disposed in reverse order.");
        scope.Session.Dispose();
        Current.Value = scope.Previous;
    }
}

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

    public void Dispose()
    {
        if (_disposed)
            return;
        Output.End(this);
        _disposed = true;
    }
}

public sealed class ViewHandle
{
    internal ViewHandle(OutputSession session) => Session = session;
    internal OutputSession Session { get; }
    internal ViewState State { get; set; }
}

internal enum ViewState { Active, Closed, Removed }

internal sealed class OutputSession(TextWriter writer, bool color = false, bool ownsWriter = false) : IDisposable
{
    private readonly object _gate = new();
    private readonly PresentationRenderer _renderer = new(writer, color);
    private bool _disposed;

    internal static OutputSession For(StandardChannel channel)
    {
        var (stream, redirected) = channel switch
        {
            StandardChannel.Stdout => (Console.OpenStandardOutput(), Console.IsOutputRedirected),
            StandardChannel.Stderr => (Console.OpenStandardError(), Console.IsErrorRedirected),
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };

        var encoding = new UTF8Encoding(false);
        var writer = new StreamWriter(stream, encoding, leaveOpen: true) { NewLine = "\n" };
        bool color = !redirected && Environment.GetEnvironmentVariable("NO_COLOR") is null
            && Environment.GetEnvironmentVariable("TERM") != "dumb";
        return new OutputSession(writer, color, ownsWriter: true);
    }

    internal ViewHandle Show(IEnumerable<IComponent> content)
    {
        lock (_gate)
        {
            CheckAlive();
            _renderer.Write(Capture(content));
            return new ViewHandle(this);
        }
    }

    internal ViewHandle Update(ViewHandle view, IEnumerable<IComponent> content)
    {
        lock (_gate)
        {
            CheckAlive();
            if (view.State != ViewState.Active)
                throw new InvalidOperationException(view.State == ViewState.Closed
                    ? "The view is closed." : "The view was removed.");
            _renderer.Write(Capture(content));
            return view;
        }
    }

    internal void Close(ViewHandle view)
    {
        lock (_gate)
        {
            CheckAlive();
            if (view.State == ViewState.Active)
                view.State = ViewState.Closed;
        }
    }

    internal void Remove(ViewHandle view)
    {
        lock (_gate)
        {
            CheckAlive();
            view.State = ViewState.Removed;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            writer.Flush();
            if (ownsWriter)
                writer.Dispose();
            _disposed = true;
        }
    }

    private void CheckAlive() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static ComponentDescription[] Capture(IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Select(component => component.ToDescription())];
    }
}
