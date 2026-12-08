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
    public static string ToJson(this IComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var description = component.ToDescription();
        return BoundDescriptions.RefreshStale(description).ToJson();
    }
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
    private readonly TerminalRepaint? _repaint = channel is { } selected && OperatingSystem.IsWindows()
        ? new TerminalRepaint(selected) : null;
    private readonly List<ViewHandle> _regionRoots = [];
    private readonly TimedPresentation _timed = new(TimeProvider.System);
    private readonly Dictionary<(ViewHandle Owner, IBoundComponent Binding), IDisposable> _subscriptions = [];
    private readonly HashSet<ViewHandle> _pendingBindings = new(ReferenceEqualityComparer.Instance);
    private bool _bindingWorkerQueued;

    private bool MotionEnabled => _repaint is not null && (configuration.Motion == "always"
        || configuration.Motion == "auto" && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")));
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
                Present(change, isUpdate);
                change.Commit();
                ReconcileSubscriptions();
                return change.Handle;
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    private void Present(MountedViews.PlacementChange change, bool isUpdate)
    {
        if (_repaint is null)
        {
            _renderer.Write(_renderer.Prepare(change.Snapshot, isUpdate));
            return;
        }

        if (configuration.Motion != "never")
        {
            if (_regionRoots.Count > 0 && (!isUpdate || _regionRoots.Contains(change.RootHandle)))
            {
                ViewHandle[] selected = isUpdate ? [.. _regionRoots] : [.. _regionRoots, change.RootHandle];
                var pass = MotionEnabled ? _timed.BeginPass() : null;
                var region = _renderer.Prepare(change.SnapshotRegion(selected, Projector(pass)), isUpdate: false);
                if (_repaint.TryReplace(region, _renderer.Write))
                {
                    if (!isUpdate)
                        _regionRoots.Add(change.RootHandle);
                    ContinueAnimation(pass);
                    return;
                }
            }

            if (!isUpdate)
            {
                ForgetRegion();
                var pass = MotionEnabled ? _timed.BeginPass() : null;
                ViewHandle[] selected = [change.RootHandle];
                var response = _renderer.Prepare(change.SnapshotRegion(selected, Projector(pass)), isUpdate: false);
                if (_repaint.WriteAndOwn(response, _renderer.Write))
                {
                    _regionRoots.Add(change.RootHandle);
                    ContinueAnimation(pass);
                }
                return;
            }
        }

        var stable = _renderer.Prepare(change.Snapshot, isUpdate);
        ForgetRegion();
        _repaint.WriteStable(() => _renderer.Write(stable));
    }

    private static Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? Projector(
        TimedPresentation.Pass? pass) => pass is null ? null : pass.Project;

    private void ContinueAnimation(TimedPresentation.Pass? pass)
    {
        pass?.Commit();
        _repaint?.Schedule(TimeProvider.System, pass?.Delay, Refresh);
    }

    private void ForgetRegion()
    {
        _regionRoots.Clear();
        _timed.Reset();
        _repaint?.Relinquish();
    }

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed || _changingPlacement || !MotionEnabled || _repaint is null || _regionRoots.Count == 0)
                return;
            if (!_repaint.IsOwned)
            {
                ForgetRegion();
                return;
            }

            try
            {
                var pass = _timed.BeginPass();
                var snapshot = Placements.SnapshotRegion(_regionRoots, pass.Project);
                if (pass.Changed)
                {
                    var prepared = _renderer.Prepare(snapshot, isUpdate: false);
                    if (!_repaint.TryReplace(prepared, _renderer.Write))
                    {
                        ForgetRegion();
                        return;
                    }
                }
                ContinueAnimation(pass);
            }
            catch (Exception error) when (error is IOException or ArgumentException)
            {
                ForgetRegion();
            }
        }
    }

    private void RescheduleAfterClose()
    {
        if (!MotionEnabled || _regionRoots.Count == 0)
            return;

        var pass = _timed.BeginPass();
        Placements.SnapshotRegion(_regionRoots, pass.Project);
        _repaint?.Schedule(TimeProvider.System, pass.Delay, Refresh);
    }

    internal void Close(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            Placements.Close(view);
            RescheduleAfterClose();
            ReconcileSubscriptions();
        }
    }

    internal void Remove(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            using var change = Placements.PrepareRemove(view);
            if (change is null)
                return;

            _changingPlacement = true;
            try
            {
                if (_repaint is not null && _regionRoots.Contains(change.RootHandle))
                {
                    var pass = MotionEnabled ? _timed.BeginPass() : null;
                    var region = _renderer.Prepare(change.SnapshotRegion(_regionRoots, Projector(pass)), isUpdate: false);
                    if (_repaint.TryReplace(region, _renderer.Write))
                    {
                        _regionRoots.Remove(change.Handle);
                        ContinueAnimation(pass);
                    }
                    else
                        ForgetRegion();
                }
                change.Commit();
                ReconcileSubscriptions();
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            CheckPlacementAllowed();
            ForgetRegion();
            foreach (var subscription in _subscriptions.Values)
                subscription.Dispose();
            _subscriptions.Clear();
            _pendingBindings.Clear();
            _mounted?.Dispose();
            writer.Flush();
            if (ownsWriter)
                writer.Dispose();
            _disposed = true;
        }
    }

    private void ReconcileSubscriptions()
    {
        var active = Placements.ActiveBindings().ToHashSet();
        foreach (var key in _subscriptions.Keys.Where(key => !active.Contains(key)).ToArray())
        {
            _subscriptions[key].Dispose();
            _subscriptions.Remove(key);
        }

        foreach (var (owner, binding) in active)
        {
            var key = (owner, binding);
            if (_subscriptions.ContainsKey(key))
                continue;
            var subscription = binding.Subscribe(() => Invalidate(owner));
            _subscriptions.Add(key, subscription);
            // Check the version after subscribing so an assignment during mounting is not lost.
            if (!Placements.BindingIsCurrent(owner, binding))
                Invalidate(owner);
        }
    }

    private void Invalidate(ViewHandle owner)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _pendingBindings.Add(owner);
            if (_bindingWorkerQueued)
                return;
            _bindingWorkerQueued = true;
            ThreadPool.UnsafeQueueUserWorkItem(static (OutputSession session) => session.RefreshBindings(), this, preferLocal: false);
        }
    }

    private void RefreshBindings()
    {
        lock (_gate)
        {
            _bindingWorkerQueued = false;
            if (_disposed)
                return;

            var pending = _pendingBindings.ToArray();
            _pendingBindings.Clear();
            foreach (var owner in pending)
            {
                if (!_subscriptions.Keys.Any(key => ReferenceEquals(key.Owner, owner)))
                    continue;

                _changingPlacement = true;
                try
                {
                    using var change = Placements.PrepareBoundRefresh(owner);
                    if (change is null)
                        continue;
                    Present(change, isUpdate: true);
                    change.Commit();
                    ReconcileSubscriptions();
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
                {
                    // The last committed snapshot survives presentation or destination failures.
                }
                finally
                {
                    _changingPlacement = false;
                }
            }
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
