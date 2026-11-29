// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;

namespace Afterline.Studio;

// Keeps windows opened for testing off the user's main monitor: on a second monitor when there is one,
// otherwise far off screen, and never activated. Test runs turn it on automatically; a launch turns it on with
// --second-monitor or AFTERLINE_SECOND_MONITOR=1. Normal use is not affected.
internal static class WindowPlacement
{
    // Test windows have no taskbar button; a launch for the user (--second-monitor or AFTERLINE_SECOND_MONITOR=1) keeps its button.
    internal static bool HideFromTaskbar { get; set; } = Environment.GetEnvironmentVariable("AFTERLINE_SECOND_MONITOR") != "1";
    internal static bool Active { get; set; } = Environment.GetEnvironmentVariable("AFTERLINE_SECOND_MONITOR") == "1";
    // A launch for the user fills the second monitor; a test run keeps the size the window was built with and only moves it.
    internal static bool FillMonitor { get; set; } = Environment.GetEnvironmentVariable("AFTERLINE_SECOND_MONITOR") == "1";

    internal static System.Windows.Forms.Screen? SecondMonitor
        => System.Windows.Forms.Screen.AllScreens.FirstOrDefault(screen => !screen.Primary);

    internal static void Apply(Window window)
    {
        if (!Active) return;
        window.ShowActivated = false;
        if (HideFromTaskbar) window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        Place(window);
        // Again just before the window is first shown, so a size or location set later in construction cannot override it.
        window.SourceInitialized -= PlaceAgain;
        window.SourceInitialized += PlaceAgain;
    }

    private static void PlaceAgain(object? sender, EventArgs e)
    {
        if (sender is not Window window) return;
        window.SourceInitialized -= PlaceAgain;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        Place(window);
    }

    private static void Place(Window window)
    {
        var second = SecondMonitor;
        if (second is not null)
        {
            window.Left = second.WorkingArea.Left;
            window.Top = second.WorkingArea.Top;
            if (FillMonitor)
            {
                window.Width = second.WorkingArea.Width;
                window.Height = second.WorkingArea.Height;
            }
        }
        else
        {
            window.Left = -20000;
            window.Top = -20000;
        }
    }
}
