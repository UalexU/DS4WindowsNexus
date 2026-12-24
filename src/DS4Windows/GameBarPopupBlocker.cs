// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Win32;

namespace DS4Windows;

/// <summary>
/// Windows opens ms-gamebar links when a controller connects or its Guide button is pressed, even after
/// Xbox Game Bar was removed. It then shows "Get an app to open this 'ms-gamebar' link". This registers a
/// silent handler for the current user, and can remove exactly what it added.
/// </summary>
internal static class GameBarPopupBlocker
{
    private static readonly string[] Protocols = ["ms-gamebar", "ms-gamebarservices", "ms-gamingoverlay"];
    private const string CommandPath = @"shell\open\command";
    private const string Marker = "NexusPopupBlocker"; // 1: Nexus created the key. 2: the key already existed.
    private const string GuideButton = "UseNexusForGameBarEnabled"; // Windows' own name for the Guide button.
    private const string PreviousGuideButton = "NexusPreviousGuideButton";
    private static string Handler => Path.Combine(Environment.SystemDirectory, "systray.exe");

    internal static bool IsEnabled()
    {
        try { return IsEnabled(Registry.CurrentUser); } catch { return false; }
    }
    internal static void Set(bool enabled)
    {
        if (enabled) Enable(Registry.CurrentUser); else Disable(Registry.CurrentUser);
    }

    // The root is a parameter so tests can use a disposable key.
    internal static bool IsEnabled(RegistryKey root)
    {
        using RegistryKey command = root.OpenSubKey(ProtocolPath(Protocols[0]) + "\\" + CommandPath);
        return IsHandler(command?.GetValue(null) as string);
    }

    internal static void Enable(RegistryKey root)
    {
        foreach (string protocol in Protocols)
        {
            bool existed;
            using (RegistryKey current = root.OpenSubKey(ProtocolPath(protocol))) existed = current != null;
            using RegistryKey key = root.CreateSubKey(ProtocolPath(protocol));
            using (RegistryKey command = key.OpenSubKey(CommandPath))
            {
                string value = command?.GetValue(null) as string;
                // Never replace a handler that another program registered.
                if (!string.IsNullOrWhiteSpace(value) && !IsHandler(value)) continue;
            }
            if (key.GetValue(Marker) == null) key.SetValue(Marker, existed ? 2 : 1, RegistryValueKind.DWord);
            if (key.GetValue(null) == null) key.SetValue(null, "URL:" + protocol);
            if (key.GetValue("URL Protocol") == null) key.SetValue("URL Protocol", "");
            key.SetValue("NoOpenWith", "");
            using RegistryKey target = key.CreateSubKey(CommandPath);
            target.SetValue(null, "\"" + Handler + "\"");
        }
        using RegistryKey gameBar = root.CreateSubKey(@"Software\Microsoft\GameBar");
        if (gameBar.GetValue(PreviousGuideButton) == null)
            gameBar.SetValue(PreviousGuideButton, gameBar.GetValue(GuideButton) is int previous ? previous : -1, RegistryValueKind.DWord);
        gameBar.SetValue(GuideButton, 0, RegistryValueKind.DWord);
    }

    internal static void Disable(RegistryKey root)
    {
        foreach (string protocol in Protocols)
        {
            bool created;
            using (RegistryKey key = root.OpenSubKey(ProtocolPath(protocol), true))
            {
                if (key == null) continue;
                using (RegistryKey command = key.OpenSubKey(CommandPath))
                    if (!IsHandler(command?.GetValue(null) as string)) continue;
                created = key.GetValue(Marker) is int and 1;
                if (!created)
                {
                    key.DeleteSubKeyTree("shell", false);
                    key.DeleteValue("NoOpenWith", false);
                    key.DeleteValue(Marker, false);
                }
            }
            if (created) root.DeleteSubKeyTree(ProtocolPath(protocol), false);
        }
        using RegistryKey gameBar = root.OpenSubKey(@"Software\Microsoft\GameBar", true);
        if (gameBar?.GetValue(PreviousGuideButton) is not int saved) return;
        if (saved == -1) gameBar.DeleteValue(GuideButton, false);
        else gameBar.SetValue(GuideButton, saved, RegistryValueKind.DWord);
        gameBar.DeleteValue(PreviousGuideButton, false);
    }

    private static string ProtocolPath(string protocol) => @"Software\Classes\" + protocol;
    private static bool IsHandler(string command) =>
        command != null && command.Trim('"', ' ').EndsWith(@"\systray.exe", StringComparison.OrdinalIgnoreCase);
}
