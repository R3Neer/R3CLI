using R3Cli;

// Independent public consumer. The harness uses stdin to control resize and animation timing.
var configuration = OutputConfiguration.FromEnvironment();
var channel = args.Contains("stdout") ? StandardChannel.Stdout : StandardChannel.Stderr;
using (Output.Use(channel, configuration))
{
    switch (args[0])
    {
        case "activity":
            var task = new ActivityDisplay("Starting").Show();
            task.Update(new ActivityDisplay("Complete", state: TaskState.Succeeded));
            task.Close();
            new Success("Ready café 雪").Show();
            break;
        case "motion":
            var timed = new Spinner([new Symbol("X"), new Symbol("Y")], new TimedFrames(60));
            var animation = new ActivityDisplay("Working", spinner: timed).Show();
            Console.ReadLine();
            animation.Succeed();
            break;
        case "views":
            var first = Output.Show("Old", "Older", "Oldest");
            var second = Output.Show("Keep");
            first.Update("Short");
            second.Close();
            first.Update("Tall A", "Tall B", "Tall C", "Tall D");
            second.Remove();
            first.Close();
            break;
        case "stages":
            var stages = new StagesDisplay("Plan", new ActivityDisplay("Locate"),
                new ProgressDisplay("Transfer", new TaskProgress(1, 4)));
            var plan = stages.Show();
            stages.StageAt(0).Succeed();
            stages.StageAt(1).Succeed(new TaskProgress(4, 4));
            plan.Close();
            break;
        case "bindings":
            var status = new State<string>("before");
            var bound = Text.Bind(status, value => value).Show();
            status.Value = "after";
            Console.ReadLine();
            bound.Close();
            break;
        case "empty":
            var pending = Output.Show("Hidden");
            using (Output.Use(StandardChannel.Stderr, configuration))
                Output.Show(Array.Empty<IComponent>());
            pending.Update("Visible");
            break;
        case "clipped-timed":
            var rotating = new Spinner([new Symbol("X"), new Symbol("Y")], new TimedFrames(500));
            var busy = Output.Show([new ActivityDisplay("Working", spinner: rotating),
                .. Enumerable.Range(1, 12).Select(i => new Text($"Line {i}"))]);
            Console.ReadLine();
            busy.Close();
            break;
        case "clipped-resize":
        case "clipped-borrowed":
        case "clipped":
            var growing = Output.Show("Preview");
            growing.Update(Enumerable.Range(1, 12).Select(i => new Text($"Line {i}")).Cast<IComponent>());
            Console.ReadLine();
            if (args[0] == "clipped-borrowed")
            {
                using var borrowed = Output.Use(Console.Error);
                Output.Show("Intervening output");
            }
            growing.Close();
            break;
        case "resize":
            var resizing = Output.Show("Original");
            Console.ReadLine();
            resizing.Update("Resized");
            resizing.Update("Stable");
            break;
        case "borrowed":
            var owned = Output.Show("Original");
            using (Output.Use(Console.Error))
                Output.Show("Borrowed");
            owned.Update("Stable");
            break;
        case "shared":
            var outer = Output.Show("Original");
            using (Output.Use(StandardChannel.Stdout, configuration))
                Output.Show("Other channel");
            outer.Update("Stable");
            break;
        case "remove":
            var erased = Output.Show("Erase");
            erased.Remove();
            Output.Show("Replacement");
            break;
        case "middle":
            var banner = Output.Show("Header");
            var phase = Output.Show("Progress row");
            var footer = Output.Show("Fixed A", "Fixed B");
            phase.Update("Done");
            phase.Update("Very long entry", "Done");
            phase.Update("Final", "Done");
            footer.Update("Last");
            banner.Close();
            phase.Close();
            footer.Close();
            break;
        case "traffic":
            var header = Output.Show(Enumerable.Range(1, 10).Select(i => (IComponent)new Text($"Fixed {i}")));
            var current = Output.Show("Status 0");
            for (int i = 1; i <= 100; i++)
                current.Update($"Status {i}");
            current.Close();
            header.Close();
            break;
        case "tree":
            Tree.From("root",
                _ => new Dictionary<string, object?>(),
                name => name == "root" ? ["child"] : Array.Empty<string>(),
                name => name == "root" ? new Line("root") : new Line("1", new Subtext("\uFE0F\u20E3"))).Show();
            break;
        case "width":
            new Separator(new Symbol("=")).Show();
            break;
        default:
            throw new ArgumentException("Expected a terminal probe scenario.");
    }
}
if (channel == StandardChannel.Stderr)
    Console.WriteLine("""{"ok":true}""");
