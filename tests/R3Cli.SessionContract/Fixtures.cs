using R3Cli;

sealed class RefusingWriter : StringWriter
{
    public override void Write(char value) => throw new IOException("The fixture refuses writes.");
    public override void Write(string? value) => throw new IOException("The fixture refuses writes.");
    public override void Write(ReadOnlySpan<char> buffer) => throw new IOException("The fixture refuses writes.");
    public override void WriteLine(string? value) => throw new IOException("The fixture refuses writes.");
}

sealed class ObservedWriter : StringWriter
{
    private readonly object gate = new();

    public string Snapshot()
    {
        lock (gate)
            return base.ToString();
    }

    public override void Write(char value)
    {
        lock (gate)
            base.Write(value);
    }

    public override void Write(string? value)
    {
        lock (gate)
            base.Write(value);
    }

    public override void Write(ReadOnlySpan<char> buffer)
    {
        lock (gate)
            base.Write(buffer);
    }

    public override void WriteLine(string? value)
    {
        lock (gate)
            base.WriteLine(value);
    }
}

sealed class FixtureHelpSection : HelpSection
{
    internal FixtureHelpSection(string id, string title, string body)
        : base(id, title, new IComponent[] { new Text(body) })
    {
    }
}

sealed record FixtureDataNode(string Name, long Id, FixtureDataNode[] Children);
