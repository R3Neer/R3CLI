using System.Runtime.InteropServices;

namespace R3Cli.Rendering;

internal static partial class TerminalDestination
{
    internal static bool TryReadConsole(StandardChannel channel, out ConsoleState state)
    {
        state = default;
        if (!OperatingSystem.IsWindows())
            return false;

        nint handle = ReadWindowsHandle(channel);
        if (!TryReadWindowsScreen(handle, out var screen))
            return false;

        var window = screen.Window;
        state = new(
            new ConsoleLayout(handle, screen.Size.X, screen.Size.Y,
                window.Left, window.Top, window.Right, window.Bottom, screen.Attributes),
            screen.CursorPosition.X,
            screen.CursorPosition.Y);
        return true;
    }

    internal static bool TryReadCells(ConsoleLayout layout, int top, int rows, out ConsoleCell[] cells)
    {
        if (rows == 0)
        {
            cells = [];
            return true;
        }

        cells = new ConsoleCell[layout.Width * rows];
        var expected = CellArea(layout, top, rows);
        var actual = expected;
        return ReadConsoleOutputW(layout.Handle, cells, CellArraySize(layout, rows), default, ref actual) != 0
            && SameArea(expected, actual);
    }

    internal static bool TryWriteCells(ConsoleLayout layout, int top, int rows, ConsoleCell[] cells)
    {
        if (rows == 0)
            return true;

        var expected = CellArea(layout, top, rows);
        var actual = expected;
        return WriteConsoleOutputW(layout.Handle, cells, CellArraySize(layout, rows), default, ref actual) != 0
            && SameArea(expected, actual);
    }

    internal static bool TryMoveCursor(ConsoleLayout layout, short x, short y) =>
        SetConsoleCursorPosition(layout.Handle, new Coord { X = x, Y = y }) != 0;

    private static Coord CellArraySize(ConsoleLayout layout, int rows) =>
        new() { X = checked((short)layout.Width), Y = checked((short)rows) };

    private static SmallRect CellArea(ConsoleLayout layout, int top, int rows) =>
        new()
        {
            Left = layout.Left,
            Top = checked((short)top),
            Right = layout.Right,
            Bottom = checked((short)(top + rows - 1))
        };

    private static bool SameArea(SmallRect left, SmallRect right) =>
        left.Top == right.Top && left.Bottom == right.Bottom && left.Left == right.Left && left.Right == right.Right;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ConsoleCell(ushort Character, ushort Attributes);

    internal readonly record struct ConsoleLayout(
        nint Handle, short BufferWidth, short BufferHeight, short Left, short Top, short Right, short Bottom,
        ushort Attributes)
    {
        internal int Width => Right - Left + 1;
    }

    internal readonly record struct ConsoleState(ConsoleLayout Layout, short X, short Y);

    // Low-level screen buffer calls report the exact rectangle that they accessed.
    // https://learn.microsoft.com/en-us/windows/console/readconsoleoutput
    // https://learn.microsoft.com/en-us/windows/console/writeconsoleoutput
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int ReadConsoleOutputW(nint output, [Out] ConsoleCell[] buffer, Coord size, Coord origin,
        ref SmallRect area);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int WriteConsoleOutputW(nint output, [In] ConsoleCell[] buffer, Coord size, Coord origin,
        ref SmallRect area);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int SetConsoleCursorPosition(nint output, Coord position);
}
