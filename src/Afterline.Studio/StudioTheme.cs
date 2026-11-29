// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;

namespace Afterline.Studio;

internal static class StudioTheme
{
    internal static void ApplyWindow(Window window)
    {
        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(Control.ForegroundProperty, "Text");
    }
    internal static T WithResource<T>(this T element, DependencyProperty property, object key) where T : FrameworkElement
    { element.SetResourceReference(property, key); return element; }
}
