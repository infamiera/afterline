// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// Stand-ins used by the fixtures: no real tray icon and no real registry are touched by a test run.
internal sealed class FakeTrayIcon : ITrayIcon
{
    public bool Shown { get; private set; }
    public event Action? Open;
    public event Action? Exit;
    public void Show() => Shown = true;
    public void Hide() => Shown = false;
    public void Dispose() => Shown = false;
    public void RaiseOpen() => Open?.Invoke();
    public void RaiseExit() => Exit?.Invoke();
}

internal sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
{
    public bool Registered { get; private set; }
    public uint LastModifiers { get; private set; }
    public uint LastKey { get; private set; }
    public int RegisterCalls { get; private set; }
    public bool Fail { get; set; }
    public bool Register(IntPtr window, int id, uint modifiers, uint virtualKey)
    {
        RegisterCalls++;
        if (Fail) return false;
        Registered = true; LastModifiers = modifiers & 0x000F; LastKey = virtualKey; return true;
    }
    public void Unregister(IntPtr window, int id) => Registered = false;
}

internal sealed class FakeStartupRegistry : IStartupRegistry
{
    public string? Value { get; private set; }
    public bool Fail { get; set; }
    public string? Get() => Value;
    public void Set(string command) { if (Fail) throw new IOException("Synthetic registry failure."); Value = command; }
    public void Remove() { if (Fail) throw new IOException("Synthetic registry failure."); Value = null; }
}
