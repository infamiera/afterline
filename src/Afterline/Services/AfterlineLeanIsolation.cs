// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Concurrent;

namespace Afterline.Services;

// Defense in depth for the opt-in diagnostic route. Ordinary startup never
// enables this guard. Unexpected legacy work is rejected before side effects.
internal static class AfterlineLeanIsolation
{
    private static int _enabled;
    private static readonly ConcurrentQueue<string> Attempts = new();
    internal static bool Enabled => Volatile.Read(ref _enabled) != 0;
    internal static string[] RejectedAttempts => Attempts.ToArray();
    internal static void Enable(string root)
    {
        if ((AfterlineLagDiagnostics.ProfileRoot is null && PrivateProfileRuntime.Current is null) ||
            Path.GetFullPath(root) != Path.GetFullPath(AppPaths.LocalDataRoot) ||
            !Directory.Exists(root) || File.Exists(AppPaths.SettingsFile))
            throw new InvalidOperationException("Lean startup requires the selected isolated profile without settings.");
        Interlocked.Exchange(ref _enabled, 1);
    }
    internal static void RejectNormalWork(string operation)
    {
        if (!Enabled) return;
        Attempts.Enqueue(operation);
        throw new InvalidOperationException("Normal service is disabled in the lean diagnostic: " + operation);
    }
}
