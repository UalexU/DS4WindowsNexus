using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Nexus.Viiper;

public sealed record GamepadContract(string Name, int InputBytes, int FeedbackBytes)
{
    public static GamepadContract Get(string name) => name switch
    {
        "xbox360" => new(name, 20, 2),
        "dualshock4" => new(name, 31, 8),
        "dualsense" or "dualsenseedge" => new(name, 33, 31),
        _ => throw new NotSupportedException($"{name} output is not enabled in this Alia5 migration preview. Choose Xbox 360, DualShock 4, DualSense or DualSense Edge.")
    };

    /// <summary>True when two input states have the same buttons, D-pad, pressed triggers and touch contacts.</summary>
    public bool SameDigitalState(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        // Offsets of the button block, L2 (R2 follows) and the two touch-contact flags in the upstream wire format.
        var (first, count, trigger, touch1, touch2) = Name switch
        {
            "xbox360" => (0, 4, 4, -1, -1),
            "dualshock4" => (4, 3, 7, 13, 18),
            _ => (4, 5, 9, 15, 20)
        };
        return a.Slice(first, count).SequenceEqual(b.Slice(first, count)) &&
            a[trigger] != 0 == (b[trigger] != 0) && a[trigger + 1] != 0 == (b[trigger + 1] != 0) &&
            (touch1 < 0 || a[touch1] == b[touch1] && a[touch2] == b[touch2]);
    }
}

/// <summary>One application-owned bus and an ordered bounded input stream using upstream's documented API.</summary>
public sealed class Alia5Connection : IDisposable
{
    private readonly string password;
    private readonly int port;
    private readonly GamepadContract contract;
    private readonly Action<byte[]> feedback;
    private readonly Action<Exception> failed;
    private readonly InputBacklog backlog;
    private readonly CancellationTokenSource stop = new();
    private TcpClient? socket;
    private Stream? stream;
    private uint bus;
    private int disposed, faulted;

    public Alia5Connection(string name, string password, Action<byte[]> feedback, Action<Exception> failed, int port = 3242)
    {
        contract = GamepadContract.Get(name); this.password = password; this.feedback = feedback; this.failed = failed; this.port = port;
        backlog = new(contract);
    }

    public bool IsConnected => Volatile.Read(ref disposed) == 0 && Volatile.Read(ref faulted) == 0 &&
        Volatile.Read(ref socket) != null && Volatile.Read(ref stream) != null;
    public bool HasFaulted => Volatile.Read(ref faulted) != 0;

    private (TcpClient Socket, Stream Stream) Open()
    {
        var client = new TcpClient { NoDelay = true, SendTimeout = 1500, ReceiveTimeout = 3000 };
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
            return (client, Alia5Authentication.Authenticate(client.GetStream(), password));
        }
        catch { client.Dispose(); throw; }
    }

    private JsonElement Request(string command)
    {
        var c = Open();
        using var tcp = c.Socket; using var transport = c.Stream;
        transport.Write(Encoding.UTF8.GetBytes(command + "\0"));
        using var output = new MemoryStream(); var buffer = new byte[1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var registration = timeout.Token.Register(tcp.Dispose);
        int n;
        while ((n = transport.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + n > 65536) throw new InvalidDataException("VIIPER API response exceeded its limit.");
            output.Write(buffer, 0, n);
        }
        using var doc = JsonDocument.Parse(output.ToArray()); var result = doc.RootElement.Clone();
        if (result.TryGetProperty("status", out var status) && status.GetInt32() >= 400)
            throw new IOException("VIIPER rejected " + command.Split(' ')[0] + " (" + status.GetInt32() + ").");
        return result;
    }

    public static string Probe(string password, int port = 3242)
    {
        using var connection = new Alia5Connection("xbox360", password, _ => { }, _ => { }, port);
        var response = connection.Request("ping");
        if (response.GetProperty("server").GetString() != "VIIPER") throw new IOException("Unexpected backend identity.");
        return response.GetProperty("version").GetString() ?? throw new IOException("Missing VIIPER version.");
    }

    public void Connect()
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (socket != null) throw new InvalidOperationException("The VIIPER stream is already connected.");
        try
        {
            bus = Request("bus/create").GetProperty("busId").GetUInt32();
            var device = Request($"bus/{bus}/add " + JsonSerializer.Serialize(new { type = contract.Name }));
            if (device.GetProperty("busId").GetUInt32() != bus) throw new InvalidDataException("VIIPER bus response mismatch.");
            string id = device.GetProperty("devId").GetString() ?? "";
            if (!ulong.TryParse(id, out _)) throw new InvalidDataException("VIIPER returned an invalid device identifier.");
            var c = Open(); socket = c.Socket; stream = c.Stream;
            stream.Write(Encoding.UTF8.GetBytes($"bus/{bus}/{id}\0"));
            socket.ReceiveTimeout = 0;
            // Both loops block on the socket. Dedicated threads keep a busy thread pool from delaying controller input.
            new Thread(ReadFeedback) { IsBackground = true, Name = "VIIPER feedback" }.Start();
            new Thread(WriteInput) { IsBackground = true, Name = "VIIPER input", Priority = ThreadPriority.AboveNormal }.Start();
        }
        catch { Dispose(); throw; }
    }

    public void Send(byte[] state)
    {
        if (state.Length != contract.InputBytes) throw new ArgumentException("Wrong upstream input packet size.");
        if (disposed != 0 || faulted != 0) return;
        if (socket == null) throw new InvalidOperationException("Connect VIIPER before publishing input.");
        if (!backlog.TryAdd((byte[])state.Clone()) && disposed == 0) Fail(new IOException("VIIPER input queue is full; reconnect the controller output."));
    }

    private void WriteInput()
    {
        try
        {
            while (backlog.Take() is { } state) stream!.Write(state, 0, state.Length);
        }
        catch (Exception e) when (stop.IsCancellationRequested) { _ = e; }
        catch (Exception e) { Fail(e); }
    }
    private void ReadFeedback()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var packet = new byte[contract.FeedbackBytes]; stream!.ReadExactly(packet); feedback(packet);
            }
        }
        catch (Exception e) when (stop.IsCancellationRequested) { _ = e; }
        catch (Exception e) { Fail(e); }
    }
    private void Fail(Exception error)
    {
        if (Interlocked.Exchange(ref faulted, 1) != 0 || disposed != 0) return;
        Dispose(); failed(error);
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel(); backlog.Complete();
        socket?.Dispose(); stream?.Dispose();
        if (bus != 0)
        {
            uint owned = bus; bus = 0;
            // Cleanup is bounded and never blocks a UI disconnect. The server also removes disconnected devices.
            _ = Task.Run(() => { try { Request("bus/remove " + owned); } catch { } });
        }
    }
}
