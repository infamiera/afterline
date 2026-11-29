// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text;
namespace Afterline.Services;

internal sealed class ProfileAlreadyRunningException : IOException
{
    internal string Root { get; }
    internal ProfileAlreadyRunningException(string root) : base("This private profile is already running.") => Root = root;
}

// A second launch asks the copy that already owns the profile to show its window, instead of showing an error.
internal sealed class ActivationSignal : IDisposable
{
    private readonly EventWaitHandle _event;
    private readonly RegisteredWaitHandle _registration;

    private ActivationSignal(EventWaitHandle signal, Action onActivate)
    {
        _event = signal;
        _registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => onActivate(), null, Timeout.Infinite, false);
    }

    private static string NameFor(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).ToLowerInvariant();
        return "Local" + (char)92 + "Afterline.Activate." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)), 0, 16);
    }

    internal static ActivationSignal? Listen(string root, Action onActivate)
    {
        try { return new ActivationSignal(new EventWaitHandle(false, EventResetMode.AutoReset, NameFor(root)), onActivate); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException) { return null; }
    }

    internal static bool TrySignal(string root)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(NameFor(root), out var signal) || signal is null) return false;
            using (signal) return signal.Set();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException) { return false; }
    }

    public void Dispose()
    {
        _registration.Unregister(null);
        _event.Dispose();
    }
}
