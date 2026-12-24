namespace Nexus.Viiper;

/// <summary>
/// Ordered input waiting for the VIIPER socket. Every packet is a complete controller state, so when the socket
/// falls behind, a state that differs from its predecessor only in analog values may replace it. A change of a
/// button, D-pad, trigger press or touch contact is never merged or dropped.
/// </summary>
public sealed class InputBacklog(GamepadContract contract, int capacity = 64, int mergeAfter = 4)
{
    private readonly LinkedList<byte[]> pending = new();
    private bool completed;

    /// <returns>False when the backlog is full of button changes, or closed.</returns>
    public bool TryAdd(byte[] state)
    {
        lock (pending)
        {
            if (completed) return false;
            if (pending.Count >= mergeAfter && contract.SameDigitalState(pending.Last!.Value, state)) pending.Last.Value = state;
            else if (pending.Count >= capacity) return false;
            else { pending.AddLast(state); Monitor.Pulse(pending); }
            return true;
        }
    }
    /// <summary>Blocks for the next state. Returns null once closed.</summary>
    public byte[]? Take()
    {
        lock (pending)
        {
            while (pending.Count == 0 && !completed) Monitor.Wait(pending);
            if (completed) return null;
            byte[] next = pending.First!.Value; pending.RemoveFirst(); return next;
        }
    }
    public void Complete() { lock (pending) { completed = true; Monitor.PulseAll(pending); } }
}
