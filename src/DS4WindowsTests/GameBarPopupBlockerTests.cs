using System;
using DS4Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace DS4WindowsTests;

[TestClass]
public sealed class GameBarPopupBlockerTests
{
    private const string Protocol = @"Software\Classes\ms-gamebar";
    private const string Command = Protocol + @"\shell\open\command";
    private const string GameBar = @"Software\Microsoft\GameBar";
    private string path;
    private RegistryKey root;

    [TestInitialize] public void Start()
    {
        path = @"Software\NexusTests\" + Guid.NewGuid().ToString("N");
        root = Registry.CurrentUser.CreateSubKey(path);
    }
    [TestCleanup] public void Stop() { root.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(path, false); }

    [TestMethod] public void EnableThenDisableLeavesNothingBehind()
    {
        Assert.IsFalse(GameBarPopupBlocker.IsEnabled(root));
        GameBarPopupBlocker.Enable(root); GameBarPopupBlocker.Enable(root);
        Assert.IsTrue(GameBarPopupBlocker.IsEnabled(root));
        using (var key = root.OpenSubKey(GameBar)) Assert.AreEqual(0, key.GetValue("UseNexusForGameBarEnabled"));
        GameBarPopupBlocker.Disable(root);
        Assert.IsFalse(GameBarPopupBlocker.IsEnabled(root));
        Assert.IsNull(root.OpenSubKey(Protocol));
        using (var key = root.OpenSubKey(GameBar)) Assert.AreEqual(0, key.ValueCount);
    }
    [TestMethod] public void DisableRestoresPreviousGuideButtonAndExistingKey()
    {
        using (var key = root.CreateSubKey(GameBar)) key.SetValue("UseNexusForGameBarEnabled", 1, RegistryValueKind.DWord);
        using (var key = root.CreateSubKey(Protocol)) key.SetValue("Existing", "kept");
        GameBarPopupBlocker.Enable(root); GameBarPopupBlocker.Disable(root);
        using (var key = root.OpenSubKey(GameBar)) Assert.AreEqual(1, key.GetValue("UseNexusForGameBarEnabled"));
        using (var key = root.OpenSubKey(Protocol)) { Assert.AreEqual("kept", key.GetValue("Existing")); Assert.AreEqual(0, key.SubKeyCount); }
    }
    [TestMethod] public void AnotherProgramsHandlerIsNotTouched()
    {
        using (var key = root.CreateSubKey(Command)) key.SetValue(null, @"C:\Other\app.exe");
        GameBarPopupBlocker.Enable(root); GameBarPopupBlocker.Disable(root);
        using (var key = root.OpenSubKey(Command)) Assert.AreEqual(@"C:\Other\app.exe", key.GetValue(null));
    }
}
