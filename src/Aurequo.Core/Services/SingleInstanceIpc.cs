using System.IO.Pipes;
using System.Text;

namespace Aurequo.Core.Services;

/// <summary>
/// Provides single-instance mutex ownership and asynchronous Named Pipe IPC
/// for forwarding secondary launch activations (<c>--route</c>, <c>--rescan</c>) to the primary process.
/// </summary>
public static class SingleInstanceIpc
{
    public const string DefaultMutexName = "Local\\Aurequo_SingleInstance_Mutex";
    public const string DefaultPipeName = "Aurequo_SingleInstance_Pipe";

    /// <summary>
    /// Attempts to acquire primary ownership of the named mutex, recovering cleanly from abandoned mutexes.
    /// </summary>
    public static bool TryAcquirePrimaryMutex(string mutexName, out Mutex? mutex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);

        var candidate = new Mutex(initiallyOwned: true, name: mutexName, out bool createdNew);
        if (createdNew)
        {
            mutex = candidate;
            return true;
        }

        try
        {
            if (candidate.WaitOne(0))
            {
                mutex = candidate;
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            // Prior instance exited abruptly; WaitOne transferred ownership to us.
            mutex = candidate;
            return true;
        }
        catch
        {
            candidate.Dispose();
            mutex = null;
            return false;
        }

        candidate.Dispose();
        mutex = null;
        return false;
    }

    /// <summary>
    /// Runs the primary-instance Named Pipe server loop, accepting secondary launch payloads
    /// and dispatching valid activations until <paramref name="ct"/> is cancelled.
    /// Per-connection I/O or payload errors are isolated and never terminate the loop.
    /// </summary>
    public static async Task StartServerLoopAsync(
        string pipeName,
        Func<ShellLaunchOptions, Task> onActivation,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(onActivation);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                try
                {
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    readCts.CancelAfter(TimeSpan.FromSeconds(5));

                    string? line = await ReadBoundedLineAsync(server, ShellLaunchOptions.MaxIpcPayloadLength, readCts.Token)
                        .ConfigureAwait(false);

                    if (ShellLaunchOptions.TryDeserializeIpcPayload(line, out var options))
                    {
                        byte[] ack = Encoding.UTF8.GetBytes("OK\n");
                        await server.WriteAsync(ack, readCts.Token).ConfigureAwait(false);
                        await server.FlushAsync(readCts.Token).ConfigureAwait(false);

                        try
                        {
                            await onActivation(options).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Keep server loop alive even if activation handler throws.
                        }
                    }
                    else
                    {
                        byte[] nack = Encoding.UTF8.GetBytes("ERR\n");
                        await server.WriteAsync(nack, readCts.Token).ConfigureAwait(false);
                        await server.FlushAsync(readCts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    // Isolate per-connection failures so subsequent activations succeed.
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                try
                {
                    await Task.Delay(50, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Attempts to connect to the primary instance Named Pipe and transmit <paramref name="options"/>.
    /// </summary>
    public static async Task<bool> TrySendToPrimaryAsync(
        string pipeName,
        ShellLaunchOptions options,
        TimeSpan timeout,
        int maxRetries = 3,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(options);

        int attempts = Math.Max(1, maxRetries);
        TimeSpan effectiveTimeout = timeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(1) : timeout;
        string payload = options.SerializeIpcPayload() + "\n";
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                using var client = new NamedPipeClientStream(
                    ".",
                    pipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous);

                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCts.CancelAfter(effectiveTimeout);

                await client.ConnectAsync(attemptCts.Token).ConfigureAwait(false);
                await client.WriteAsync(payloadBytes, attemptCts.Token).ConfigureAwait(false);
                await client.FlushAsync(attemptCts.Token).ConfigureAwait(false);

                string? ack = await ReadBoundedLineAsync(client, 64, attemptCts.Token).ConfigureAwait(false);
                if (string.Equals(ack?.Trim(), "OK", StringComparison.Ordinal))
                {
                    return true;
                }

                return false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            catch
            {
                if (attempt + 1 < attempts)
                {
                    try
                    {
                        await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                }
            }
        }

        return false;
    }

    private static async Task<string?> ReadBoundedLineAsync(Stream stream, int maxChars, CancellationToken ct)
    {
        var buffer = new byte[1];
        var bytes = new List<byte>(256);
        int maxBytes = Math.Max(64, maxChars * 4);

        while (bytes.Count <= maxBytes)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            byte b = buffer[0];
            if (b == (byte)'\n')
            {
                break;
            }

            if (b != (byte)'\r')
            {
                bytes.Add(b);
            }
        }

        if (bytes.Count == 0 || bytes.Count > maxBytes)
        {
            return bytes.Count > maxBytes ? new string('x', maxChars + 1) : null;
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
