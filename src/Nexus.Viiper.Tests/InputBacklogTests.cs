using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Nexus.Viiper.Tests;

[TestClass]
public sealed class InputBacklogTests
{
    private static byte[] Ds4(int stick, int buttons = 0, byte l2 = 0, byte touch = 0)
    {
        var s = new byte[31]; s[0] = (byte)stick; s[4] = (byte)buttons; s[5] = (byte)(buttons >> 8); s[7] = l2; s[13] = touch; return s;
    }
    private static List<byte[]> Drain(InputBacklog backlog, int count) => Enumerable.Range(0, count).Select(_ => backlog.Take()!).ToList();

    [TestMethod] public void AnalogMovementNeverFillsTheBacklogAndTheNewestStateWins()
    {
        var backlog = new InputBacklog(GamepadContract.Get("dualshock4"));
        for (int i = 0; i < 10_000; i++) Assert.IsTrue(backlog.TryAdd(Ds4(i % 100)));
        CollectionAssert.AreEqual(new byte[] { 0, 1, 2, 99 }, Drain(backlog, 4).Select(s => s[0]).ToArray());
    }
    [TestMethod] public void EveryButtonChangeSurvivesInOrder()
    {
        var backlog = new InputBacklog(GamepadContract.Get("dualshock4")); int stick = 0;
        for (int press = 0; press < 30; press++)
            foreach (int buttons in new[] { 0x20, 0 }) for (int i = 0; i < 25; i++) Assert.IsTrue(backlog.TryAdd(Ds4(stick++ % 100, buttons)));
        backlog.TryAdd(Ds4(7, 0x40));
        var changes = new List<int>(); byte[] state;
        do { state = backlog.Take()!; if (changes.Count == 0 || changes[^1] != state[4]) changes.Add(state[4]); } while (state[4] != 0x40);
        CollectionAssert.AreEqual(Enumerable.Range(0, 60).Select(i => i % 2 == 0 ? 0x20 : 0).Append(0x40).ToArray(), changes);
    }
    [TestMethod] public void TriggerPressAndTouchAreNotMerged()
    {
        var c = GamepadContract.Get("dualshock4");
        Assert.IsTrue(c.SameDigitalState(Ds4(1, l2: 5), Ds4(2, l2: 200)));
        Assert.IsFalse(c.SameDigitalState(Ds4(1), Ds4(1, l2: 1)));
        Assert.IsFalse(c.SameDigitalState(Ds4(1), Ds4(1, touch: 1)));
        Assert.IsFalse(c.SameDigitalState(Ds4(1), Ds4(1, 0x8000)));
    }
    [DataTestMethod]
    [DataRow("xbox360", 0, 3)] [DataRow("xbox360", 4, 5)] [DataRow("dualshock4", 4, 8)] [DataRow("dualsense", 4, 10)] [DataRow("dualsenseedge", 4, 10)]
    public void EveryDigitalByteCounts(string name, int first, int last)
    {
        var c = GamepadContract.Get(name);
        for (int i = first; i <= last; i++) { var changed = new byte[c.InputBytes]; changed[i] = 1; Assert.IsFalse(c.SameDigitalState(new byte[c.InputBytes], changed), "byte " + i); }
    }
    [TestMethod] public void OnlyButtonChangesCanFillIt()
    {
        var backlog = new InputBacklog(GamepadContract.Get("dualshock4"));
        for (int i = 0; i < 64; i++) Assert.IsTrue(backlog.TryAdd(Ds4(0, i % 2)));
        Assert.IsFalse(backlog.TryAdd(Ds4(0, 2)));
    }
    [TestMethod] public void CompleteReleasesABlockedReader()
    {
        var backlog = new InputBacklog(GamepadContract.Get("xbox360"));
        var reader = Task.Run(backlog.Take); Assert.IsFalse(reader.Wait(100));
        backlog.Complete(); Assert.IsTrue(reader.Wait(2000)); Assert.IsNull(reader.Result); Assert.IsFalse(backlog.TryAdd(new byte[20]));
    }
}
