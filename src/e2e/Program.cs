// Test rig: a second VIIPER server plays the part of a physical DualShock 4 so the real app can be
// driven end to end on a CI machine. Never shipped.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Nexus.Viiper;

string app = args[0], viiper = args[1]; var scenarios = args[2].Split(',');
string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
string cfg = Path.Combine(roaming, "DS4WindowsNexus"), log = Path.Combine(cfg, "Logs", "ds4windows_log.txt");
string key = "nexus-test-key-not-a-user-secret"; int failures = 0;
void Say(string s) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {s}");
void Check(string name, bool ok, string detail = "") { if (!ok) failures++; Say($"{(ok ? "PASS" : "FAIL")} {name} {detail}"); }

// --- seed a finished setup ---
Directory.CreateDirectory(Path.Combine(roaming, "VIIPER")); File.WriteAllText(Path.Combine(roaming, "VIIPER", "viiper.key.txt"), key);
Directory.CreateDirectory(Path.Combine(cfg, "Profiles")); Directory.CreateDirectory(Path.Combine(cfg, "Alia5VIIPER"));
File.Copy(viiper, Path.Combine(cfg, "Alia5VIIPER", "viiper.exe"), true);
File.WriteAllText(Path.Combine(cfg, "Alia5VIIPER", "release.json"), JsonSerializer.Serialize(new UpstreamRelease("v0.10.1", "viiper-windows-amd64.exe",
    new Uri("https://github.com/Alia5/VIIPER/releases/download/v0.10.1/viiper-windows-amd64.exe"), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(viiper))), new FileInfo(viiper).Length)));
File.WriteAllText(Path.Combine(cfg, "Auto Profiles.xml"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><Programs />");
File.WriteAllText(Path.Combine(cfg, "Profiles.xml"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><Profile><useExclusiveMode>False</useExclusiveMode><startMinimized>False</startMinimized><Controller1>Default</Controller1><VerboseStartupLogging>true</VerboseStartupLogging></Profile>");
File.WriteAllText(Path.Combine(cfg, "Profiles", "Default.xml"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><DS4Windows><OutputContDevice>ViiperDualSense</OutputContDevice></DS4Windows>");

// --- fake physical pad ---
string dir = Directory.CreateTempSubdirectory().FullName, feederExe = Path.Combine(dir, "padserver.exe"), fcfg = Path.Combine(dir, "s.json");
File.Copy(viiper, feederExe); File.WriteAllText(fcfg, "{}");
var si = new ProcessStartInfo(feederExe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
foreach (var a in ServerLaunch.Arguments(fcfg, 42442, 42441, true)) si.ArgumentList.Add(a);
var feeder = Process.Start(si); feeder.ErrorDataReceived += (_, e) => { if (e.Data != null) Say("padserver: " + e.Data); }; feeder.BeginErrorReadLine(); feeder.BeginOutputReadLine();
for (int i = 0; ; i++) try { Say("padserver " + Alia5Connection.Probe(key, 42442)); break; } catch when (i < 50) { Thread.Sleep(100); }
Alia5Connection pad = null; bool padRun = false; int lx = 0; ushort buttons = 0; long sent = 0;
void PadOn() { pad = new Alia5Connection("dualshock4", key, _ => { }, e => Say("PAD FAULT " + e.Message), 42442); pad.Connect(); padRun = true; }
var feed = new Thread(() =>
{
    var sw = Stopwatch.StartNew(); long n = 0;
    while (true)
    {
        n++; while (sw.Elapsed.TotalMilliseconds < n * 4) Thread.Sleep(1);
        if (!padRun) continue;
        var s = new byte[31]; lx = (int)Math.Abs(n % 400 - 200) - 100; s[0] = (byte)(sbyte)lx; s[4] = (byte)buttons; s[5] = (byte)(buttons >> 8);
        try { pad.Send(s); sent++; } catch { }
    }
}) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; feed.Start();
PadOn(); Thread.Sleep(4000);

string Tail(string filter = null) { try { using var f = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); var l = f.ReadToEnd().Split('\n'); return string.Join("\n", filter == null ? l.TakeLast(60) : l.Where(x => x.Contains(filter)).TakeLast(25)); } catch (Exception e) { return e.Message; } }
Out.Start(); int Slot() => Out.Present ? 0 : -1;
bool Moving(int ms = 1500) { int s = Slot(); if (s < 0) return false; int min = 99999, max = -99999; var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (!Out.Present) return false; var st = Out.State; min = Math.Min(min, st.LX); max = Math.Max(max, st.LX); Thread.Sleep(2); } return max - min > 60; }
bool Until(Func<bool> c, int sec) { var t = Stopwatch.StartNew(); while (t.Elapsed.TotalSeconds < sec) { if (c()) return true; Thread.Sleep(200); } return false; }
void Cmd(string c) { using var p = Process.Start(new ProcessStartInfo(app, "-command " + c) { UseShellExecute = false }); if (!p.WaitForExit(15000)) { Say("command " + c + " hung"); p.Kill(); } }

var main = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, Environment = { ["NEXUS_E2E_ACCEPT_USBIP"] = "1" } });
bool up = Until(() => Moving(), 60); Check("start: virtual DualSense follows the pad", up);
if (!up) { foreach (var h in X.Hid()) Say(h); Say("app exited=" + main.HasExited); Console.WriteLine(Tail()); }
void Send(string c) { nint w = X.FindWindowW(null, "DS4Windows Nexus v1"); Say("window " + w); var b = System.Text.Encoding.ASCII.GetBytes(c); nint m = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, m, b.Length); var cd = new X.CD { n = b.Length, p = m }; X.SendMessageW(w, 0x4A, 0, ref cd); }
Process Broker() => Process.GetProcessesByName("viiper").FirstOrDefault();

foreach (string sc in scenarios)
{
    Say("=== " + sc);
    if (sc == "info") { foreach (var h in X.Hid()) Say(h); }
    if (sc == "gaps")
    {   // longest time the output stood still while the pad moved
        int s = Slot(); int last = 0; var t = Stopwatch.StartNew(); double at = 0; var gaps = new List<(double, double)>();
        while (t.Elapsed.TotalSeconds < 45) { var st = Out.State; double now = t.Elapsed.TotalMilliseconds; if (st.LX != last) { if (now - at > 60 && at > 0) gaps.Add((at / 1000, now - at)); last = st.LX; at = now; } Thread.Sleep(1); }
        Say("gaps over 60 ms: " + gaps.Count + " " + string.Join(" ", gaps.Take(20).Select(g => $"{g.Item1:F1}s:{g.Item2:F0}ms")));
    }
    if (sc.StartsWith("stall"))
    {   // freeze Nexus' VIIPER for N ms
        int ms = int.Parse(sc[5..]); var b = Broker(); X.NtSuspendProcess(b.Handle); Thread.Sleep(ms); X.NtResumeProcess(b.Handle);
        bool ok = Until(() => Moving(), 25); Check(sc + ": output recovers", ok); Console.WriteLine(Tail("VIIPER"));
    }
    if (sc == "kill") { Broker()?.Kill(); bool ok = Until(() => Moving(), 40); Check("broker killed: output recovers", ok); Console.WriteLine(Tail("VIIPER")); }
    if (sc == "taps")
    {   // every short press must arrive
        int s = Slot(), seen = 0; bool was = false; var stopAt = false;
        var w = new Thread(() => { while (!stopAt) { bool d = (Out.State.Buttons & 0x20) != 0; if (d && !was) seen++; was = d; Thread.Sleep(1); } }); w.Start();
        for (int i = 0; i < 50; i++) { buttons = 0x0020; Thread.Sleep(30); buttons = 0; Thread.Sleep(50); }
        Thread.Sleep(500); stopAt = true; w.Join(); Check("taps", seen == 50, seen + "/50");
    }
    if (sc == "stop")
    {
        var t = Stopwatch.StartNew(); Send("stop"); bool gone = Until(() => Slot() < 0, 45); Check("stop: virtual pad removed", gone, t.Elapsed.TotalSeconds.ToString("F1") + "s");
        Thread.Sleep(6000); Console.WriteLine(Tail("ControlService.Stop")); Console.WriteLine(Tail("Typed legacy"));
        Send("start"); bool back = Until(() => Moving(), 40); Check("start again after stop", back); if (!back) Console.WriteLine(Tail());
    }
    if (sc == "cli") { Cmd("Stop"); Check("-command Stop works", Until(() => Slot() < 0, 30)); Thread.Sleep(5000); Cmd("Start"); Check("-command Start works", Until(() => Moving(), 40)); }
    if (sc == "soak") { long r0 = Out.Reports; bool ok = true; var t = Stopwatch.StartNew(); while (t.Elapsed.TotalSeconds < 240 && ok) ok = Moving(2000); Check("4 minute soak", ok, (Out.Reports - r0) + " reports"); }
    if (sc == "unplug")
    {
        padRun = false; pad.Dispose(); Check("pad removed: virtual pad goes away", Until(() => Slot() < 0, 30)); Thread.Sleep(2000);
        PadOn(); Check("pad back: output returns", Until(() => Moving(), 45)); Console.WriteLine(Tail("VIIPER"));
    }
}
Check("app still running", !main.HasExited);
try { File.Copy(log, "nexus-log.txt", true); Console.WriteLine("---- log ----"); foreach (var l in File.ReadAllLines("nexus-log.txt").Where(l => !l.Contains("On_Report"))) Console.WriteLine(l); } catch { }
try { main.Kill(true); } catch { } try { feeder.Kill(); } catch { } foreach (var p in Process.GetProcessesByName("viiper")) try { p.Kill(); } catch { }
Say(failures == 0 ? "ALL PASSED" : failures + " FAILED"); return failures;

record struct Pad(int LX, int Buttons);
/// <summary>Reads the virtual DualSense the way a game would, through HID.</summary>
static class Out
{
    public static volatile bool Present; static long packed; public static long Reports;
    public static Pad State { get { long v = Interlocked.Read(ref packed); return new((int)(v & 255), (int)(v >> 8)); } }
    public static void Start() => new Thread(() =>
    {
        var b = new byte[64];
        while (true)
        {
            Present = false; string path = X.Hid().FirstOrDefault(p => p.Contains("vid_054c&pid_0ce6", StringComparison.OrdinalIgnoreCase));
            if (path == null) { Thread.Sleep(100); continue; }
            using var h = X.CreateFileW(path, 0x80000000, 3, 0, 3, 0, 0);
            if (h.IsInvalid) { Thread.Sleep(100); continue; }
            while (X.ReadFile(h, b, 64, out int n, 0) && n > 9) { Interlocked.Exchange(ref packed, b[1] | (long)b[8] << 8); Reports++; Present = true; }
        }
    }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
}
static class X
{
    public struct CD { public nint d; public int n; public nint p; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string c, string t);
    [DllImport("user32.dll")] public static extern nint SendMessageW(nint w, int m, nint a, ref CD c);
    [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(nint h);
    [DllImport("ntdll.dll")] public static extern int NtResumeProcess(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string p, uint a, uint sh, nint s, uint c, uint f, nint t);
    [DllImport("kernel32.dll")] public static extern bool ReadFile(Microsoft.Win32.SafeHandles.SafeFileHandle h, byte[] b, int n, out int r, nint o);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int len, ref Guid g, string id, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, char[] b, int len, int f);
    public static string[] Hid()
    {
        var g = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
        if (CM_Get_Device_Interface_List_SizeW(out int n, ref g, null, 0) != 0) return [];
        var b = new char[n]; return CM_Get_Device_Interface_ListW(ref g, null, b, n, 0) != 0 ? [] : new string(b).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
}
