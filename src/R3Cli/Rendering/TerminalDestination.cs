using System.Runtime.InteropServices;

namespace R3Cli.Rendering;

internal static partial class TerminalDestination
{
    private const uint WindowsStdout = unchecked((uint)-11);
    private const uint WindowsStderr = unchecked((uint)-12);
    private const uint VirtualTerminalProcessing = 0x0004;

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

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            nint descriptor = UnixDescriptor(channel);
            try
            {
                return NativeIsATty(descriptor) == 1 && NativeGetWindowSize(descriptor, out var size) == 0
                    && size.Columns > 0 ? size.Columns : null;
            }
            catch (Exception error) when (IsUnavailableInterop(error))
            {
                return null;
            }
        }

        return null;
    }

    internal static bool SupportsAnsi(StandardChannel channel)
    {
        if (OperatingSystem.IsWindows())
        {
            nint handle = ReadWindowsHandle(channel);
            // Console input handles also accept GetConsoleMode, but their mode flags mean something else.
            return TryReadWindowsScreen(handle, out _) && GetConsoleMode(handle, out uint mode) != 0
                && (mode & VirtualTerminalProcessing) != 0;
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
        internal short X;
        internal short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SmallRect
    {
        internal short Left;
        internal short Top;
        internal short Right;
        internal short Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConsoleScreenBufferInfo
    {
        internal Coord Size;
        internal Coord CursorPosition;
        internal ushort Attributes;
        internal SmallRect Window;
        internal Coord MaximumWindowSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSize
    {
        internal ushort Rows;
        internal ushort Columns;
        internal ushort XPixels;
        internal ushort YPixels;
    }
}
