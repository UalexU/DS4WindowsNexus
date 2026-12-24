using System;
using System.Threading;
using DS4Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DS4WindowsTests;

[TestClass]
public sealed class SilentControllersTests
{
    [DataTestMethod]
    [DataRow(true, 3000L, true)] [DataRow(true, 9999L, true)] [DataRow(true, 10000L, false)] [DataRow(false, 0L, false)]
    public void BluetoothSilenceIsBounded(bool present, long silent, bool retry) =>
        Assert.AreEqual(retry, DS4Device.ShouldRetryBluetoothInputAfterTimeout(present, silent));

    [TestMethod] public void ControllerReturnsOnlyAfterItSendsInput()
    {
        bool alive = false; int returned = 0;
        using var silent = new SilentControllers(_ => true, _ => Volatile.Read(ref alive), () => Interlocked.Increment(ref returned), 20);
        silent.Add(@"\\?\pad"); Thread.Sleep(200);
        Assert.IsTrue(silent.Contains(@"\\?\PAD")); Assert.AreEqual(0, returned);
        Volatile.Write(ref alive, true);
        Assert.IsTrue(SpinWait.SpinUntil(() => returned == 1, 2000)); Assert.IsFalse(silent.Contains(@"\\?\pad"));
        Thread.Sleep(100); Assert.AreEqual(1, returned);
    }
    [TestMethod] public void PathThatLeavesWindowsIsForgottenWithoutARescan()
    {
        int returned = 0; using var silent = new SilentControllers(_ => false, _ => true, () => returned++, 20);
        silent.Add("pad"); Assert.IsTrue(SpinWait.SpinUntil(() => !silent.Contains("pad"), 2000)); Assert.AreEqual(0, returned);
    }
    [TestMethod] public void ProbeFailureKeepsWaiting()
    {
        using var silent = new SilentControllers(_ => true, _ => throw new InvalidOperationException(), () => { }, 20);
        silent.Add("pad"); Thread.Sleep(150); Assert.IsTrue(silent.Contains("pad"));
    }
}
