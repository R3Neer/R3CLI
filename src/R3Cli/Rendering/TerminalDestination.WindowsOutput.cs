using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace R3Cli.Rendering;

internal static partial class TerminalDestination
{
    /// <summary>Creates a Unicode writer for an attached Windows screen buffer.</summary>
    /// <param name="channel">The standard channel whose current handle is examined.</param>
    /// <returns>A writer that borrows the console handle, or null for a non-console destination.</returns>
    internal static TextWriter? TryOpenWindowsWriter(StandardChannel channel)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        var handle = ReadWindowsHandle(channel);
        return TryReadWindowsScreen(handle, out _) ? new WindowsConsoleWriter(handle) : null;
    }

    /// <summary>Enables VT and delayed line wrapping for one native console write batch.</summary>
    internal static WindowsOutputMode? BeginWindowsWrite(TextWriter writer) =>
        writer is WindowsConsoleWriter native ? WindowsOutputMode.TryEnable(native.Handle) : null;

    /// <summary>Restores the previous console output mode after a capability probe or write batch.</summary>
    internal readonly struct WindowsOutputMode(nint handle, uint original, uint enabled) : IDisposable
    {
        /// <summary>Negotiates supported output flags on a Windows console screen buffer.</summary>
        internal static WindowsOutputMode? TryEnable(nint handle)
        {
            if (GetConsoleMode(handle, out uint mode) == 0)
                return null;

            const uint required = ProcessedOutput | VirtualTerminalProcessing;
            uint preferred = mode | required | DisableNewlineAutoReturn;
            if (mode == preferred || SetConsoleMode(handle, preferred) != 0)
                return new(handle, mode, preferred);

            uint fallback = mode | required;
            return mode == fallback || SetConsoleMode(handle, fallback) != 0
                ? new(handle, mode, fallback)
                : null;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            // Avoid overwriting changes made by another caller while this write was in progress.
            if (enabled != original && GetConsoleMode(handle, out uint current) != 0 && current == enabled)
                SetConsoleMode(handle, original);
        }
    }

    private sealed class WindowsConsoleWriter(nint handle) : TextWriter
    {
        private const int ChunkSize = 16384;

        internal nint Handle => handle;

        /// <inheritdoc />
        public override Encoding Encoding => Encoding.Unicode;

        /// <inheritdoc />
        public override void Write(char value) => Write(value.ToString());

        /// <inheritdoc />
        public override void Write(string? value) => Write(value.AsSpan());

        /// <inheritdoc />
        public override void Write(char[] buffer, int index, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            Write(buffer.AsSpan(index, count));
        }

        /// <inheritdoc />
        public override void WriteLine(string? value) => Write(string.Concat(value, NewLine));

        /// <inheritdoc />
        public override void Write(ReadOnlySpan<char> buffer)
        {
            while (!buffer.IsEmpty)
            {
                int count = Math.Min(ChunkSize, buffer.Length);
                if (count < buffer.Length && char.IsSurrogatePair(buffer[count - 1], buffer[count]))
                    count--;

                if (WriteConsoleW(handle, buffer[..count].ToString(), (uint)count, out uint written, 0) == 0)
                    throw new IOException("Unable to write to the Windows console.", new Win32Exception(Marshal.GetLastWin32Error()));
                if (written == 0 || written > count)
                    throw new IOException("The Windows console returned an invalid character count.");

                buffer = buffer[(int)written..];
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int WriteConsoleW(nint output, string text, uint count, out uint written, nint reserved);
}
