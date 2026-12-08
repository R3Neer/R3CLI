using System.Text;
using Spectre.Console;

namespace R3Cli;

public enum StandardChannel { Stdout, Stderr }

public static class Output
{
    private static readonly AsyncLocal<OutputScope?> Current = new();

    public static OutputScope Use(StandardChannel channel) => Use(channel, OutputConfiguration.Default);
    public static OutputScope Use(TextWriter writer) => Use(writer, OutputConfiguration.Default);

    public static OutputScope Use(StandardChannel channel, OutputConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Push(OutputSession.For(channel, configuration, applyOuterSpacing: true));
    }

    public static OutputScope Use(TextWriter writer, OutputConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(configuration);
        return Push(new(writer, configuration, applyOuterSpacing: true));
    }

    internal static OutputScope UseAdapter(StandardChannel channel, OutputConfiguration configuration) =>
        Push(OutputSession.For(channel, configuration, applyOuterSpacing: false));

    public static ViewHandle Show(params IEnumerable<ComponentInput> content) =>
        Show(ContentCapture.Blocks(content));

    public static ViewHandle Show(IEnumerable<IComponent> content) =>
        (Current.Value?.Session ?? throw new InvalidOperationException("Open an output scope before showing content.")).Show(content);

    public static ViewHandle Update(this ViewHandle view, params IEnumerable<ComponentInput> content) =>
        Update(view, ContentCapture.Blocks(content));

    public static ViewHandle Update(this ViewHandle view, IEnumerable<IComponent> content) =>
        OwnerOf(view).Update(view, content);

    public static void Close(this ViewHandle view) => OwnerOf(view).Close(view);
    public static void Remove(this ViewHandle view) => OwnerOf(view).Remove(view);

    public static ViewHandle Show(this IComponent component) => Show(Enumerable.Repeat(component, 1));
    public static string ToJson(this IComponent component) => component.ToDescription().ToJson();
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

internal sealed class OutputSession(
    TextWriter writer,
    OutputConfiguration configuration,
    bool applyOuterSpacing,
    StandardChannel? channel = null,
    bool ownsWriter = false) : IDisposable
{
    private readonly object _gate = new();
    private readonly PresentationRenderer _renderer = new(writer, MakeConsole(writer, configuration.Colour, channel),
        WidthProvider(channel), configuration, applyOuterSpacing);
    private bool _disposed;
    private bool _changingPlacement;
    private MountedViews? _mounted;
    private MountedViews Placements => _mounted ??= new MountedViews(this);

    internal static OutputSession For(StandardChannel channel, OutputConfiguration configuration, bool applyOuterSpacing)
    {
        var (stream, redirected) = channel switch
        {
            StandardChannel.Stdout => (Console.OpenStandardOutput(), Console.IsOutputRedirected),
            StandardChannel.Stderr => (Console.OpenStandardError(), Console.IsErrorRedirected),
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };

        var encoding = new UTF8Encoding(false);
        var writer = new StreamWriter(stream, encoding, leaveOpen: true) { NewLine = "\n" };
        return new OutputSession(writer, configuration, applyOuterSpacing, channel: redirected ? null : channel, ownsWriter: true);
    }

    private static Func<int?> WidthProvider(StandardChannel? channel) => channel is { } selected
        ? () => TerminalDestination.ReadWidth(selected) : () => null;

    private static IAnsiConsole? MakeConsole(TextWriter writer, string preference, StandardChannel? channel)
    {
        bool forced = preference == "always";
        bool automatic = preference == "auto"
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"))
            && channel is { } selected && TerminalDestination.SupportsAnsi(selected);
        if (!forced && !automatic)
            return null;

        return AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new BoundConsoleOutput(writer, channel is not null, WidthProvider(channel)),
            Ansi = AnsiSupport.Yes,
            ColorSystem = forced ? ColorSystemSupport.TrueColor : ColorSystemSupport.Detect,
            Interactive = InteractionSupport.No
        });
    }

    internal ViewHandle Show(IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareShow([.. content]), isUpdate: false);
    }

    internal ViewHandle Update(ViewHandle view, IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareUpdate(view, [.. content]), isUpdate: true);
    }

    private ViewHandle Apply(Func<MountedViews.PlacementChange> prepare, bool isUpdate)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            _changingPlacement = true;
            try
            {
                using var change = prepare();
                _renderer.Write(_renderer.Prepare(change.Snapshot, isUpdate));
                change.Commit();
                return change.Handle;
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    internal void Close(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            Placements.Close(view);
        }
    }

    internal void Remove(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            Placements.Remove(view);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            CheckPlacementAllowed();
            _mounted?.Dispose();
            writer.Flush();
            if (ownsWriter)
                writer.Dispose();
            _disposed = true;
        }
    }

    private void CheckPlacementAllowed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_changingPlacement)
            throw new InvalidOperationException("The same output session cannot change during presentation.");
    }

    private sealed class BoundConsoleOutput(TextWriter writer, bool terminal, Func<int?> readWidth) : IAnsiConsoleOutput
    {
        public TextWriter Writer => writer;
        public bool IsTerminal => terminal;
        public int Width => readWidth() ?? StaticLineLayout.ReferenceWidth;
        public int Height => 24;

        // The channel stream is already encoded and borrowed writers retain ownership.
        public void SetEncoding(Encoding encoding) { }
    }
}
