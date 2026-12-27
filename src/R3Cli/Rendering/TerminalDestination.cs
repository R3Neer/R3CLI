using System.Runtime.InteropServices;

namespace R3Cli.Rendering;

/// <summary>Reads terminal capabilities and provides access to native console output.</summary>
internal static partial class TerminalDestination
{
    private const uint WindowsStdout = unchecked((uint)-11);
    private const uint WindowsStderr = unchecked((uint)-12);
    private const uint ProcessedOutput = 0x0001;
    private const uint VirtualTerminalProcessing = 0x0004;
    private const uint DisableNewlineAutoReturn = 0x0008;

    /// <summary>Reads the width in terminal display cells for a standard channel, when available.</summary>
    internal static int? ReadWidth(StandardChannel channel)
    {
        if (OperatingSystem.IsWindows())
        {
            nint handle = ReadWindowsHandle(channel);
            if (!TryReadWindowsScreen(handle, out var screen))
                return null;

            // SMALL_RECT stores inclusive bounds in the screen buffer's character cells.
            var window = screen.Window;
            return window.Left >= 0 && window.Right >= window.Left && window.Right < screen.Size.X
                ? window.Right - window.Left + 1
                : null;
        }

        return ReadViewport(channel)?.Width;
    }

    /// <summary>Reads both dimensions from the actual Unix output descriptor, including stderr-only PTYs.</summary>
    internal static (int Width, int Height)? ReadViewport(StandardChannel channel)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            nint descriptor = UnixDescriptor(channel);
            try
            {
                return NativeIsATty(descriptor) == 1 && NativeGetWindowSize(descriptor, out var size) == 0
                    && size.Columns > 0 ? (size.Columns, size.Rows) : null;
            }
            catch (Exception error) when (IsUnavailableInterop(error))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Checks whether the selected standard terminal channel interprets ANSI output.</summary>
    internal static bool SupportsAnsi(StandardChannel channel)
    {
        if (OperatingSystem.IsWindows())
        {
            nint handle = ReadWindowsHandle(channel);
            // Console input handles also accept GetConsoleMode, but their mode flags mean something else.
            if (!TryReadWindowsScreen(handle, out _))
                return false;

            using var mode = WindowsOutputMode.TryEnable(handle);
            return mode is not null;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            nint descriptor = UnixDescriptor(channel);
            string? term = Environment.GetEnvironmentVariable("TERM");
            if (string.IsNullOrWhiteSpace(term) || term.Equals("dumb", StringComparison.OrdinalIgnoreCase)
                || term.Equals("unknown", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                return NativeIsATty(descriptor) == 1;
            }
            catch (Exception error) when (IsUnavailableInterop(error))
            {
                return false;
            }
        }

        return false;
    }

    private static nint ReadWindowsHandle(StandardChannel channel) => GetStdHandle(channel switch
    {
        StandardChannel.Stdout => WindowsStdout,
        StandardChannel.Stderr => WindowsStderr,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    });

    private static bool TryReadWindowsScreen(nint handle, out ConsoleScreenBufferInfo screen)
    {
        screen = default;
        return handle != 0 && handle != -1 && GetConsoleScreenBufferInfo(handle, out screen) != 0;
    }

    private static nint UnixDescriptor(StandardChannel channel) => channel switch
    {
        StandardChannel.Stdout => 1,
        StandardChannel.Stderr => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    private static bool IsUnavailableInterop(Exception error) =>
        error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    // https://learn.microsoft.com/en-us/windows/console/getstdhandle
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetStdHandle(uint standardHandle);

    // https://learn.microsoft.com/en-us/windows/console/getconsolescreenbufferinfo
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetConsoleScreenBufferInfo(nint output, out ConsoleScreenBufferInfo screen);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetConsoleMode(nint output, out uint mode);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int SetConsoleMode(nint output, uint mode);

    // The .NET runtime shim makes the native ioctl(TIOCGWINSZ) call, including on Apple Silicon,
    // where a fixed-arity managed P/Invoke cannot supply the variadic libc arguments.
    // https://github.com/dotnet/runtime/blob/v10.0.0/src/native/libs/System.Native/pal_console.c
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_GetWindowSize", ExactSpelling = true)]
    private static extern int NativeGetWindowSize(nint descriptor, out WindowSize size);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_IsATty", ExactSpelling = true)]
    private static extern int NativeIsATty(nint descriptor);

    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        /// <summary>The horizontal position or width in character cells.</summary>
        internal short X;
        /// <summary>The vertical position or height in character cells.</summary>
        internal short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SmallRect
    {
        /// <summary>The inclusive left edge in screen buffer cells.</summary>
        internal short Left;
        /// <summary>The inclusive top edge in screen buffer cells.</summary>
        internal short Top;
        /// <summary>The inclusive right edge in screen buffer cells.</summary>
        internal short Right;
        /// <summary>The inclusive bottom edge in screen buffer cells.</summary>
        internal short Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConsoleScreenBufferInfo
    {
        /// <summary>The full screen buffer dimensions in character cells.</summary>
        internal Coord Size;
        /// <summary>The cursor position within the screen buffer.</summary>
        internal Coord CursorPosition;
        /// <summary>The attributes assigned to subsequent console writes.</summary>
        internal ushort Attributes;
        /// <summary>The visible rectangle within the screen buffer.</summary>
        internal SmallRect Window;
        /// <summary>The largest visible rectangle that the console can display.</summary>
        internal Coord MaximumWindowSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSize
    {
        /// <summary>The terminal height reported in display rows.</summary>
        internal ushort Rows;
        /// <summary>The terminal width reported in display columns.</summary>
        internal ushort Columns;
        /// <summary>The terminal width in pixels, where supplied by the platform.</summary>
        internal ushort XPixels;
        /// <summary>The terminal height in pixels, where supplied by the platform.</summary>
        internal ushort YPixels;
    }
}
