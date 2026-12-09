using System.IO.Pipes;
using System.Net.Sockets;

namespace R3Cli.Nushell;

/// <summary>Connects the two protocol streams provided by the Nushell engine.</summary>
internal static class PluginConnection
{
    /// <summary>Connects one stream in the requested direction, in the order specified by Nushell.</summary>
    internal static Stream Open(string address, PipeDirection direction)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", address, direction);
            try
            {
                pipe.Connect(5000);
                return pipe;
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            socket.ConnectAsync(new UnixDomainSocketEndPoint(address), timeout.Token).AsTask().GetAwaiter().GetResult();
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
