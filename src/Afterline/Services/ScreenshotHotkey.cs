// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Runtime.InteropServices;

namespace Afterline.Services;

// The global screenshot hotkey, kept apart from everything else: it only registers or releases one Windows hotkey for the
// main window. It never calls capture code. Tests use a fake instead of the real thing.
internal interface IHotkeyRegistrar
{
    bool Register(IntPtr window, int id, uint modifiers, uint virtualKey);
    void Unregister(IntPtr window, int id);
}

internal sealed class WindowsHotkeyRegistrar : IHotkeyRegistrar
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public bool Register(IntPtr window, int id, uint modifiers, uint virtualKey) => RegisterHotKey(window, id, modifiers, virtualKey);
    public void Unregister(IntPtr window, int id) => UnregisterHotKey(window, id);
}
