// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using Microsoft.Win32;

namespace Afterline.Services;

// "Start with Windows": one entry under the current user's Run key that points at this exe. It is written or removed only when
// the user changes the setting. The interface lets tests use a fake instead of the real registry.
internal interface IStartupRegistry
{
    string? Get();
    void Set(string command);
    void Remove();
}

internal sealed class RunKeyRegistry : IStartupRegistry
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "Afterline";

    public string? Get()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    public void Set(string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true) ?? throw new IOException("The Windows startup list could not be opened.");
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    public void Remove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

internal static class StartupCommand
{
    // The command stored in the Run key: the full path in quotes.
    internal static string For(string exePath) => "\"" + Path.GetFullPath(exePath) + "\"";

    // True when the stored command points at this exe.
    internal static bool Matches(string? stored, string exePath)
        => stored is not null && string.Equals(stored.Trim().Trim('"'), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);

    // True when the stored command points at an earlier copy of this program that no longer exists (the folder was moved or renamed).
    internal static bool PointsToMissingCopy(string? stored, string exePath, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(stored) || Matches(stored, exePath)) return false;
        try
        {
            string old = stored.Trim().Trim('"');
            return string.Equals(Path.GetFileName(old), Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase) && !exists(old);
        }
        catch (ArgumentException) { return false; }
    }
}
