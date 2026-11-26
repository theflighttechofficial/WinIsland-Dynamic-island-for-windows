using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WinIsland.Core
{
    /// <summary>
    /// Tiny one-line command channel from the settings app (or a second launch) to the running island.
    /// Commands: expand, collapse, reload, quit, show-settings, test:&lt;name&gt;
    /// </summary>
    public static class IslandIpc
    {
        public const string PipeName = "WinIsland.CommandPipe";
        public const string MutexName = "Local\\WinIsland.Singleton";

        public static bool IsIslandRunning()
        {
            try
            {
                if (Mutex.TryOpenExisting(MutexName, out var m))
                {
                    m.Dispose();
                    return true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                return true; // exists, owned by another context
            }
            catch
            {
                // ignore
            }
            return false;
        }

        public static bool Send(string command, int timeoutMs = 600)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(timeoutMs);
                    var bytes = Encoding.UTF8.GetBytes(command + "\n");
                    client.Write(bytes, 0, bytes.Length);
                    client.Flush();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Runs a pipe server until the token is cancelled; each received line is passed to <paramref name="onCommand"/>.</summary>
        public static async Task RunServerAsync(Action<string> onCommand, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                               PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                    {
                        await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                        using (var reader = new StreamReader(server, Encoding.UTF8))
                        {
                            var line = await reader.ReadLineAsync().ConfigureAwait(false);
                            if (!string.IsNullOrWhiteSpace(line))
                                onCommand(line.Trim());
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    AppPaths.Log("IPC error: " + ex.Message);
                    try { await Task.Delay(500, token).ConfigureAwait(false); } catch { return; }
                }
            }
        }
    }
}
