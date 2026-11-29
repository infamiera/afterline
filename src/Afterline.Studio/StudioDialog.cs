// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Afterline.Studio;

// Studio's own message dialog, in the app's look. Replaces the Windows message box; same results as MessageBox.Show.
internal static class StudioDialog
{
    internal sealed record Built(Window Window, IReadOnlyList<Button> Buttons, Func<int> Chosen);

    internal static MessageBoxResult Show(Window? owner, string text, string caption = "Afterline Studio", MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
    {
        string[] labels = buttons switch
        {
            MessageBoxButton.OKCancel => new[] { "OK", "Cancel" },
            MessageBoxButton.YesNo => new[] { "Yes", "No" },
            MessageBoxButton.YesNoCancel => new[] { "Yes", "No", "Cancel" },
            _ => new[] { "OK" }
        };
        int index = Ask(owner, caption, text, labels, cancelIndex: buttons switch { MessageBoxButton.OKCancel => 1, MessageBoxButton.YesNo => 1, MessageBoxButton.YesNoCancel => 2, _ => 0 });
        return Result(buttons, index);
    }

    internal static MessageBoxResult Result(MessageBoxButton buttons, int index) => buttons switch
    {
        MessageBoxButton.OKCancel => index == 0 ? MessageBoxResult.OK : MessageBoxResult.Cancel,
        MessageBoxButton.YesNo => index == 0 ? MessageBoxResult.Yes : MessageBoxResult.No,
        MessageBoxButton.YesNoCancel => index == 0 ? MessageBoxResult.Yes : index == 1 ? MessageBoxResult.No : MessageBoxResult.Cancel,
        _ => MessageBoxResult.OK
    };

    // Shows a modal dialog and returns the index of the pressed button; closing it (X or Escape) returns cancelIndex.
    internal static int Ask(Window? owner, string title, string body, string[] labels, int cancelIndex)
    {
        var built = Build(owner, title, body, labels, cancelIndex);
        built.Window.ShowDialog();
        return built.Chosen();
    }

    internal static Built Build(Window? owner, string title, string body, string[] labels, int cancelIndex)
    {
        int chosen = cancelIndex;
        var window = new Window
        {
            Title = "Afterline Studio", Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (owner is { IsVisible: true }) window.Owner = owner; else WindowPlacement.Apply(window);
        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(Control.ForegroundProperty, "Text");
        var panel = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var message = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 18) };
        message.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        panel.Children.Add(message);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var buttons = new List<Button>();
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var button = new Button { Content = labels[i], Padding = new Thickness(14, 7, 14, 7), MinWidth = 88, Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), IsDefault = i == 0, IsCancel = i == cancelIndex };
            if (i == 0) button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
            button.Click += (_, _) => { chosen = index; window.Close(); };
            row.Children.Add(button); buttons.Add(button);
        }
        panel.Children.Add(row);
        window.Content = panel;
        return new Built(window, buttons, () => chosen);
    }
}
