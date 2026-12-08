using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace R3Cli.Sessions;

internal sealed class TimedPresentation(TimeProvider clock)
{
    private static readonly PortableValue.Record DefaultSpinner = new Spinner().ToDescription().Fields;
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private Dictionary<PlacementKey, FrameState> _committed = new(PlacementKeyComparer.Instance);
    private long _revision;

    internal Pass BeginPass() => new(this);

    internal void Reset()
    {
        _committed = new(PlacementKeyComparer.Instance);
        _revision++;
    }

    internal sealed class Pass
    {
        private readonly TimedPresentation _owner;
        private readonly long _now;
        private readonly long _revision;
        private readonly Dictionary<PlacementKey, FrameState> _previous;
        private readonly Dictionary<PlacementKey, FrameState> _next = new(PlacementKeyComparer.Instance);
        private bool _finished;
        private TimeSpan? _delayFromPass;

        internal Pass(TimedPresentation owner)
        {
            _owner = owner;
            _now = owner._clock.GetTimestamp();
            _revision = owner._revision;
            _previous = owner._committed;
        }

        internal TimeSpan? Delay
        {
            get
            {
                if (_delayFromPass is not { } delay)
                    return null;

                long elapsed = Math.Max(0, _owner._clock.GetElapsedTime(_now).Ticks);
                return TimeSpan.FromTicks(Math.Max(0, delay.Ticks - elapsed));
            }
        }
        internal bool Changed { get; private set; }

        internal ComponentDescription Project(ViewHandle owner, ComponentDescription original, bool active)
        {
            if (_finished)
                throw new InvalidOperationException("The animation pass has already committed.");

            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(original);
            var fields = ProjectRecord(owner, original.Kind, original.Fields, active);
            return ReferenceEquals(fields, original.Fields) ? original : original with { Fields = fields };
        }

        internal void Commit()
        {
            if (_finished)
                return;

            _finished = true;
            if (_owner._revision != _revision)
                return;

            _owner._committed = _next;
            _owner._revision++;
        }

        private PortableValue.Record ProjectRecord(
            ViewHandle owner, string? kind, PortableValue.Record record, bool active)
        {
            if (kind == "spinner")
                return ProjectSpinner(owner, record, null, active);

            if (kind is "activity-display" or "progress-display")
            {
                if (TextField(record, "state") != "running")
                    return record;

                var explicitSpinner = record.Fields.GetValueOrDefault("spinner") as PortableValue.Record;
                var projectedSpinner = ProjectSpinner(owner, explicitSpinner ?? DefaultSpinner,
                    explicitSpinner is null ? record : null, active);
                return ReferenceEquals(projectedSpinner, explicitSpinner) ? record
                    : new PortableValue.Record(record.Fields.SetItem("spinner", EnsureSpinnerKind(projectedSpinner)));
            }

            var fields = record.Fields;
            foreach (var (name, value) in record.Fields)
            {
                var projected = ProjectValue(owner, value, active);
                if (!ReferenceEquals(projected, value))
                    fields = fields.SetItem(name, projected);
            }
            return ReferenceEquals(fields, record.Fields) ? record : new PortableValue.Record(fields);
        }

        private PortableValue ProjectValue(ViewHandle owner, PortableValue value, bool active)
        {
            if (value is PortableValue.Record record)
                return ProjectRecord(owner, TextField(record, "kind"), record, active);

            if (value is not PortableValue.Sequence sequence)
                return value;

            ImmutableArray<PortableValue>.Builder? updated = null;
            for (int index = 0; index < sequence.Items.Length; index++)
            {
                var original = sequence.Items[index];
                var projected = ProjectValue(owner, original, active);
                if (ReferenceEquals(projected, original))
                    continue;

                updated ??= sequence.Items.ToBuilder();
                updated[index] = projected;
            }
            return updated is null ? sequence : new PortableValue.Sequence(updated.MoveToImmutable());
        }

        private PortableValue.Record ProjectSpinner(
            ViewHandle owner, PortableValue.Record spinner, PortableValue.Record? identity, bool active)
        {
            var source = spinner.Fields.GetValueOrDefault("source") as PortableValue.Record;
            if (source is null || TextField(source, "kind") != "timed")
                return spinner;

            // A Spinner re-exports its captured source. Implicit task spinners use the task record instead.
            var key = new PlacementKey(owner, (identity ?? source).Fields);
            bool hadFrame = _previous.TryGetValue(key, out var previous);
            long start = hadFrame ? previous.Start : _now;
            int index = hadFrame ? previous.Index : 0;

            if (active)
            {
                var custom = (spinner.Fields.GetValueOrDefault("frames") as PortableValue.Sequence)?.Items ?? default;
                int count = custom.IsDefault ? Spinner.DefaultFrames.Length : custom.Length;
                if (count > 1)
                {
                    long interval = ((PortableValue.Integer)source.Fields["intervalMs"]).Value;
                    long period = checked(interval * TimeSpan.TicksPerMillisecond);
                    if (period <= 0)
                        throw new ArgumentException("A timed frame interval must be positive.");

                    long elapsed = Math.Max(0, _owner._clock.GetElapsedTime(start, _now).Ticks);
                    index = (int)((elapsed / period) % count);
                    var next = TimeSpan.FromTicks(period - elapsed % period);
                    _delayFromPass = _delayFromPass is { } current && current < next ? current : next;
                    Changed |= hadFrame && previous.Index != index
                        && FrameGlyph(custom, previous.Index) != FrameGlyph(custom, index);
                }
            }

            _next[key] = new FrameState(start, index);
            var selected = new PortableValue.Record(source.Fields.Remove("intervalMs")
                .SetItem("kind", new PortableValue.Text("selected"))
                .SetItem("index", new PortableValue.Integer(index)));
            return new PortableValue.Record(spinner.Fields.SetItem("source", selected));
        }

        private static string FrameGlyph(ImmutableArray<PortableValue> custom, int index) =>
            custom.IsDefault ? Spinner.DefaultFrames[index].Value : ((PortableValue.Text)custom[index]).Value;

        private static PortableValue.Record EnsureSpinnerKind(PortableValue.Record spinner) =>
            spinner.Fields.ContainsKey("kind") ? spinner
                : new PortableValue.Record(spinner.Fields.Add("kind", new PortableValue.Text("spinner")));

        private static string? TextField(PortableValue.Record record, string name) =>
            record.Fields.GetValueOrDefault(name) is PortableValue.Text text ? text.Value : null;
    }

    private readonly record struct PlacementKey(ViewHandle Owner, ImmutableDictionary<string, PortableValue> Fields);
    private readonly record struct FrameState(long Start, int Index);

    private sealed class PlacementKeyComparer : IEqualityComparer<PlacementKey>
    {
        internal static readonly PlacementKeyComparer Instance = new();

        public bool Equals(PlacementKey left, PlacementKey right) =>
            ReferenceEquals(left.Owner, right.Owner) && ReferenceEquals(left.Fields, right.Fields);

        public int GetHashCode(PlacementKey key) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(key.Owner), RuntimeHelpers.GetHashCode(key.Fields));
    }
}
