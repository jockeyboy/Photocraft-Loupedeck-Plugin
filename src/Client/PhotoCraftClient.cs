namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    public sealed class PhotoCraftException : Exception
    {
        public PhotoCraftException(String message) : base(message) { }
    }

    /// <summary>
    /// Client for PhotoCraft's control channel: TCP on 127.0.0.1, one JSON object per line,
    /// {"id","method","params"} requests and {"id","ok","result"|"error"} replies.
    /// Authenticates with the HMAC challenge, so the token itself never goes over the socket.
    /// Reconnects on demand; every public call is safe from any thread.
    /// </summary>
    public sealed class PhotoCraftClient : IDisposable
    {
        private const String ServerLabel = "photocraft-control-v1 server";
        private const String ClientLabel = "photocraft-control-v1 client";

        private readonly ConcurrentDictionary<Int64, TaskCompletionSource<JsonNode>> _pending = new();
        private readonly SemaphoreSlim _connectLock = new(1, 1);
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private TcpClient _tcp;
        private StreamWriter _writer;
        private Int64 _nextId = 100;
        private DateTime _nextAttemptUtc = DateTime.MinValue;
        private volatile Boolean _connected;
        private Boolean _disposed;
        private Timer _keepAlive;
        private Int64 _lastActivityTicks = DateTime.UtcNow.Ticks;

        // PhotoCraft closes a connection after 30 s without traffic; poke it well before that.
        private const Int32 KeepAliveIdleMs = 20000;

        public Boolean IsConnected => this._connected;

        public String LastError { get; private set; } = "Not connected yet";

        /// <summary>Raised (on a worker thread) when the connection comes up or goes down.</summary>
        public event Action<Boolean> ConnectionChanged;

        public async Task<Boolean> EnsureConnectedAsync(Boolean force = false)
        {
            if (this._connected)
            {
                return true;
            }
            if (!force && DateTime.UtcNow < this._nextAttemptUtc)
            {
                return false;
            }

            await this._connectLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (this._connected || this._disposed)
                {
                    return this._connected;
                }
                this._nextAttemptUtc = DateTime.UtcNow.AddSeconds(2);

                var ep = ConnectionInfo.Discover(out var problem);
                if (ep == null)
                {
                    this.LastError = problem ?? "PhotoCraft not found";
                    return false;
                }

                var tcp = new TcpClient { NoDelay = true };
                try
                {
                    using (var cts = new CancellationTokenSource(1500))
                    {
                        await tcp.ConnectAsync(IPAddress.Loopback, ep.Port, cts.Token).ConfigureAwait(false);
                    }
                    var stream = tcp.GetStream();
                    var reader = new StreamReader(stream, new UTF8Encoding(false));
                    var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

                    await AuthenticateAsync(reader, writer, ep.Token).ConfigureAwait(false);

                    this._tcp = tcp;
                    this._writer = writer;
                    this._connected = true;
                    this.LastError = null;
                    this.Touch();
                    this._keepAlive?.Dispose();
                    this._keepAlive = new Timer(_ => this.KeepAliveTick(), null, 5000, 5000);
                    _ = Task.Run(() => this.ReadLoopAsync(reader, tcp));
                }
                catch (Exception e)
                {
                    tcp.Dispose();
                    this.LastError = e is SocketException or OperationCanceledException
                        ? "PhotoCraft isn't answering on its control port. Is it running?"
                        : e.Message;
                    return false;
                }
            }
            finally
            {
                this._connectLock.Release();
            }

            this.SafeRaise(true);
            return true;
        }

        private static async Task AuthenticateAsync(StreamReader reader, StreamWriter writer, String token)
        {
            var clientNonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var challenge = new JsonObject
            {
                ["id"] = 1,
                ["method"] = "auth.challenge",
                ["params"] = new JsonObject { ["clientNonce"] = clientNonce },
            };
            await writer.WriteLineAsync(challenge.ToJsonString()).ConfigureAwait(false);
            var reply = await ReadReplyAsync(reader).ConfigureAwait(false);
            if (reply?["ok"]?.GetValue<Boolean>() != true)
            {
                throw new PhotoCraftException("PhotoCraft refused the connection: " + (reply?["error"]?.ToString() ?? "no reply"));
            }

            var serverNonce = reply["result"]?["serverNonce"]?.GetValue<String>()?.ToLowerInvariant();
            var serverProof = reply["result"]?["serverProof"]?.GetValue<String>()?.ToLowerInvariant();
            if (serverNonce == null || serverProof == null)
            {
                throw new PhotoCraftException("PhotoCraft's challenge reply was incomplete");
            }

            // Make sure it really is PhotoCraft (it proves it holds the token) before we answer.
            var expected = Proof(token, ServerLabel, clientNonce, serverNonce);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(serverProof)))
            {
                throw new PhotoCraftException("Something other than PhotoCraft is listening on its control port; not connecting.");
            }

            var auth = new JsonObject
            {
                ["id"] = 2,
                ["method"] = "auth",
                ["params"] = new JsonObject { ["proof"] = Proof(token, ClientLabel, clientNonce, serverNonce) },
            };
            await writer.WriteLineAsync(auth.ToJsonString()).ConfigureAwait(false);
            var ok = await ReadReplyAsync(reader).ConfigureAwait(false);
            if (ok?["ok"]?.GetValue<Boolean>() != true)
            {
                throw new PhotoCraftException("PhotoCraft rejected the token: " + (ok?["error"]?.ToString() ?? "no reply"));
            }
        }

        private static String Proof(String token, String label, String clientNonce, String serverNonce)
        {
            using var hmac = new HMACSHA256(Encoding.ASCII.GetBytes(token));
            var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{label}\n{clientNonce}\n{serverNonce}"));
            return Convert.ToHexString(mac).ToLowerInvariant();
        }

        private static async Task<JsonNode> ReadReplyAsync(StreamReader reader)
        {
            var read = reader.ReadLineAsync();
            if (await Task.WhenAny(read, Task.Delay(3000)).ConfigureAwait(false) != read)
            {
                throw new PhotoCraftException("PhotoCraft didn't answer the login in time");
            }
            var line = await read.ConfigureAwait(false);
            return line == null ? null : JsonNode.Parse(line);
        }

        private async Task ReadLoopAsync(StreamReader reader, TcpClient tcp)
        {
            try
            {
                while (true)
                {
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        break;
                    }
                    JsonNode msg;
                    try
                    {
                        msg = JsonNode.Parse(line);
                    }
                    catch
                    {
                        continue;
                    }
                    var idNode = msg?["id"];
                    if (idNode == null || !Int64.TryParse(idNode.ToString(), out var id))
                    {
                        continue;
                    }
                    if (this._pending.TryRemove(id, out var tcs))
                    {
                        if (msg["ok"]?.GetValue<Boolean>() == true)
                        {
                            tcs.TrySetResult(msg["result"]);
                        }
                        else
                        {
                            tcs.TrySetException(new PhotoCraftException(msg["error"]?.ToString() ?? "unknown error"));
                        }
                    }
                }
            }
            catch
            {
                // Socket closed or broken: handled below.
            }
            this.Drop(tcp, "PhotoCraft closed the connection");
        }

        private void Touch() => Interlocked.Exchange(ref this._lastActivityTicks, DateTime.UtcNow.Ticks);

        private void KeepAliveTick()
        {
            if (!this._connected)
            {
                return;
            }
            var idle = DateTime.UtcNow - new DateTime(Interlocked.Read(ref this._lastActivityTicks), DateTimeKind.Utc);
            if (idle.TotalMilliseconds < KeepAliveIdleMs)
            {
                return;
            }
            this.Touch();
            // One preference: a reply of a few bytes. (brush.get can be megabytes: it carries the tip image.)
            this.Fire(() => this.ExecuteAsync("prefs.get", new JsonObject { ["path"] = "performance.historyStates" }), "Keep-alive");
        }

        private void Drop(TcpClient tcp, String why)
        {
            if (!ReferenceEquals(tcp, this._tcp))
            {
                return;
            }
            this._connected = false;
            this._keepAlive?.Dispose();
            this._keepAlive = null;
            this._tcp = null;
            this._writer = null;
            try
            {
                tcp.Dispose();
            }
            catch
            {
            }
            foreach (var kv in this._pending)
            {
                if (this._pending.TryRemove(kv.Key, out var tcs))
                {
                    tcs.TrySetException(new PhotoCraftException(why));
                }
            }
            this.LastError = why;
            this.SafeRaise(false);
        }

        private void SafeRaise(Boolean up)
        {
            try
            {
                this.ConnectionChanged?.Invoke(up);
            }
            catch (Exception e)
            {
                PluginLog.Error("ConnectionChanged handler failed: " + e.Message);
            }
        }

        /// <summary>Sends one request and waits for its reply. Throws PhotoCraftException on failure.</summary>
        public async Task<JsonNode> CallAsync(String method, JsonObject parameters = null, Int32 timeoutMs = 5000)
        {
            if (!await this.EnsureConnectedAsync().ConfigureAwait(false))
            {
                throw new PhotoCraftException(this.LastError ?? "Not connected to PhotoCraft");
            }

            this.Touch();
            var id = Interlocked.Increment(ref this._nextId);
            var tcs = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            this._pending[id] = tcs;

            var request = new JsonObject
            {
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters ?? new JsonObject(),
            };

            var tcp = this._tcp;
            var writer = this._writer;
            await this._writeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (writer == null)
                {
                    throw new PhotoCraftException("Not connected to PhotoCraft");
                }
                await writer.WriteLineAsync(request.ToJsonString()).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                this._pending.TryRemove(id, out _);
                this.Drop(tcp, "Lost the connection to PhotoCraft");
                throw new PhotoCraftException("Lost the connection to PhotoCraft");
            }
            finally
            {
                this._writeLock.Release();
            }

            try
            {
                return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
            }
            catch (PhotoCraftException e) when (e.Message.IndexOf("response exceeds", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // The command ran; only its (huge) reply was dropped, e.g. tools.setBrush echoes the
                // whole brush including its tip image. Treat it as done.
                return null;
            }
            catch (TimeoutException)
            {
                this._pending.TryRemove(id, out _);
                throw new PhotoCraftException($"PhotoCraft took too long to answer {method}");
            }
        }

        /// <summary>Runs an engine or UI command by id (engine.execute).</summary>
        public Task<JsonNode> ExecuteAsync(String command, JsonObject parameters = null, Int32 timeoutMs = 5000) =>
            this.CallAsync("engine.execute", new JsonObject
            {
                ["command"] = command,
                ["params"] = parameters ?? new JsonObject(),
            }, timeoutMs);

        /// <summary>
        /// Runs a command the way a menu click or shortcut would. Tries engine.execute first and
        /// falls back to ui.menu.invoke for shell-only commands. Dialogs are allowed to open.
        /// </summary>
        public async Task RunMenuCommandAsync(String command, JsonObject parameters = null)
        {
            try
            {
                await this.ExecuteAsync(command, parameters?.DeepClone().AsObject(), 15000).ConfigureAwait(false);
            }
            catch (PhotoCraftException e) when (LooksUnknown(e.Message))
            {
                var p = new JsonObject { ["id"] = command, ["wait"] = false };
                if (parameters != null)
                {
                    p["params"] = parameters.DeepClone();
                }
                await this.CallAsync("ui.menu.invoke", p, 15000).ConfigureAwait(false);
            }
        }

        private static Boolean LooksUnknown(String message) =>
            message.IndexOf("unknown", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("no such", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Fire-and-forget wrapper that logs instead of throwing.</summary>
        public void Fire(Func<Task> work, String what)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await work().ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    PluginLog.Warning($"{what}: {e.Message}");
                }
            });
        }

        public void Dispose()
        {
            this._disposed = true;
            var tcp = this._tcp;
            if (tcp != null)
            {
                this.Drop(tcp, "Plugin unloaded");
            }
        }
    }
}
