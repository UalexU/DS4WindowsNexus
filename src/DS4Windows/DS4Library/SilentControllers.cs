// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DS4Windows;

/// <summary>
/// Bluetooth controllers that were removed because they stopped sending input while Windows still listed them, for
/// example after the battery died. They must not be rediscovered until they really send input again, otherwise the
/// virtual controller would be plugged in and out forever.
/// </summary>
internal sealed class SilentControllers(Func<string, bool> isPresent, Func<string, bool> sendsInput, Action returned, int checkMilliseconds = 3000) : IDisposable
{
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
    private Timer timer;

    internal void Add(string path)
    {
        lock (paths)
        {
            paths.Add(path);
            timer ??= new Timer(_ => Check(), null, checkMilliseconds, Timeout.Infinite);
        }
    }
    internal bool Contains(string path) { lock (paths) return paths.Contains(path); }

    private void Check()
    {
        string[] current; lock (paths) current = paths.ToArray();
        bool found = false;
        foreach (string path in current)
        {
            bool alive = false, gone = false;
            try { gone = !isPresent(path); alive = !gone && sendsInput(path); } catch { }
            // A path that left Windows is announced again by the normal device-arrival event.
            if (!gone && !alive) continue;
            lock (paths) found |= paths.Remove(path) && alive;
        }
        lock (paths)
        {
            if (paths.Count == 0) { timer?.Dispose(); timer = null; }
            else timer?.Change(checkMilliseconds, Timeout.Infinite);
        }
        if (found) returned();
    }
    public void Dispose() { lock (paths) { paths.Clear(); timer?.Dispose(); timer = null; } }
}
