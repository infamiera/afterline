// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
// Ported editor reference; provenance is recorded in Port_Provenance.json.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private const string EditorLayerDragFormatV069 = "Afterline.Editor.ImageLayer.V069";
    private Point _editorLayerListDragStartV069;
    private EditorImageLayerV067? _editorLayerListDragSourceV069;
    private Button? _editorCloseRailButtonV072;
    private CancellationTokenSource? _editorCloseHighlightCtsV072;

    private Button CreateEditorCloseRailButtonV069()
    {
        var button = new Button
        {
            Content = "\uE72B",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 18,
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 5),
            BorderThickness = new Thickness(1.5),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Close Afterline Studio"
        };
        ApplyEditorCloseRestingStyleV161(button);
        _editorCloseRailButtonV072 = button;
        button.Click += (_, _) => CloseEditorWorkspaceV069();
        return button;
    }

    private async void HighlightEditorCloseButtonV072()
    {
        if(_studioClosing||_studioHidden||!IsVisible)return;
        if (_editorCloseRailButtonV072 is not Button button)
            return;

        _editorCloseHighlightCtsV072?.Cancel();
        _editorCloseHighlightCtsV072?.Dispose();
        ApplyEditorCloseRestingStyleV161(button);
        _editorCloseHighlightCtsV072 = new CancellationTokenSource();
        CancellationToken token = _editorCloseHighlightCtsV072.Token;

        button.BorderBrush = (Brush)FindResource("Accent");
        button.Background = (Brush)FindResource("Accent");
        button.Foreground = (Brush)FindResource("Bg");
        button.BorderThickness = new Thickness(2.5);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
            // Show can run before Application.Run installs a synchronization
            // context. Always return to this window's dispatcher explicitly.
            if(token.IsCancellationRequested||Dispatcher.HasShutdownStarted)return;
            await Dispatcher.InvokeAsync(() =>
            {
                if(!token.IsCancellationRequested&&!_studioClosing&&!_studioHidden&&IsVisible&&
                    ReferenceEquals(button,_editorCloseRailButtonV072))
                    ApplyEditorCloseRestingStyleV161(button);
            },DispatcherPriority.Normal,token);
        }
        catch (OperationCanceledException)
        {
            // Closing, hiding or a newer highlight superseded this request.
        }
    }

    private static void ApplyEditorCloseRestingStyleV161(Button button)
    {
        button.SetResourceReference(Control.ForegroundProperty, "Accent");
        button.SetResourceReference(Control.BorderBrushProperty, "Accent");
        button.SetResourceReference(Control.BackgroundProperty, "Raised");
        button.BorderThickness = new Thickness(1.5);
    }

    private void FinalizeLoadedBaseImageV069()
    {
        if (_editorBaseOriginal is null || _editorBaseImage is null || _editorComposition is null)
            return;

        DeactivateSelectionInteractionCanary();
        ClearSelectionCanarySilently();

        if (!ReferenceEquals(_editorBaseImage.Parent, _editorComposition))
        {
            DetachEditorElement(_editorBaseImage);
            _editorComposition.Children.Insert(0, _editorBaseImage);
        }

        _editorBaseImage.Visibility = Visibility.Visible;
        _editorBaseImage.Opacity = 1;
        _editorBaseImage.IsHitTestVisible = false;
        if (_editorBaseImage.Source is null)
            _editorBaseImage.Source = _editorBaseOriginal;
        Panel.SetZIndex(_editorBaseImage, 0);

        foreach (EditorImageLayerV067 layer in _editorImageLayersV067)
            UpdateImageLayerVisualV067(layer);

        UpdateEditorCanvasSize();
        EnsureLayerCanvasExtentV067();
        UpdateEditorLayerZOrderV067();
        SyncCanaryGuideHostSize();
        RefreshEditorRulersV068();
        RefreshLayerListV067(_editorSelectedImageLayerV067);
        _editorComposition.UpdateLayout();
        _editorFitZoom = true;

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_editorBaseOriginal is null || _editorBaseImage is null)
                return;
            if (_editorBaseImage.Source is null)
                _editorBaseImage.Source = _editorBaseOriginal;
            UpdateEditorCanvasSize();
            EnsureLayerCanvasExtentV067();
            UpdateEditorLayerZOrderV067();
            SyncCanaryGuideHostSize();
            RefreshEditorRulersV068();
            RefreshLayerListV067(_editorSelectedImageLayerV067);
            FitEditorPreviewToWindow();
        }), DispatcherPriority.Loaded);
    }

    private void ConfigureLayerListDragReorderV069()
    {
        if (_editorLayerListV067 is null)
            return;

        _editorLayerListV067.AllowDrop = true;
        _editorLayerListV067.ToolTip =
            "Layers";
        _editorLayerListV067.PreviewMouseLeftButtonDown += LayerListPointerDownV069;
        _editorLayerListV067.PreviewMouseMove += LayerListPointerMoveV069;
        _editorLayerListV067.PreviewDragOver += LayerListDragOverV069;
        _editorLayerListV067.Drop += LayerListDropV069;
    }

    private void LayerListPointerDownV069(object sender, MouseButtonEventArgs e)
    {
        _editorLayerListDragStartV069 = e.GetPosition(_editorLayerListV067);
        ListBoxItem? item = ItemsControl.ContainerFromElement(
            _editorLayerListV067,
            e.OriginalSource as DependencyObject) as ListBoxItem;
        _editorLayerListDragSourceV069 = item?.Tag as EditorImageLayerV067;
    }

    private void LayerListPointerMoveV069(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            _editorLayerListV067 is null ||
            _editorLayerListDragSourceV069 is null)
            return;

        Point current = e.GetPosition(_editorLayerListV067);
        if (Math.Abs(current.X - _editorLayerListDragStartV069.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _editorLayerListDragStartV069.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        EditorImageLayerV067 layer = _editorLayerListDragSourceV069;
        _editorLayerListDragSourceV069 = null;
        var data = new DataObject(EditorLayerDragFormatV069, layer.Id);
        DragDrop.DoDragDrop(_editorLayerListV067, data, DragDropEffects.Move);
    }

    private void LayerListDragOverV069(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(EditorLayerDragFormatV069)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void LayerListDropV069(object sender, DragEventArgs e)
    {
        if (_editorLayerListV067 is null ||
            e.Data.GetData(EditorLayerDragFormatV069) is not string layerId)
            return;

        EditorImageLayerV067? dragged = _editorImageLayersV067.FirstOrDefault(layer => layer.Id == layerId);
        if (dragged is null)
            return;

        ListBoxItem? targetItem = ItemsControl.ContainerFromElement(
            _editorLayerListV067,
            e.OriginalSource as DependencyObject) as ListBoxItem;
        EditorImageLayerV067? target = targetItem?.Tag as EditorImageLayerV067;

        List<EditorImageLayerV067> displayOrder = _editorImageLayersV067.AsEnumerable().Reverse().ToList();
        displayOrder.Remove(dragged);
        int targetIndex = target is null ? displayOrder.Count : displayOrder.IndexOf(target);
        if (targetIndex < 0)
            targetIndex = displayOrder.Count;
        else if (targetItem is not null && e.GetPosition(targetItem).Y > targetItem.ActualHeight / 2)
            targetIndex++;

        displayOrder.Insert(Math.Clamp(targetIndex, 0, displayOrder.Count), dragged);
        _editorImageLayersV067.Clear();
        for (int i = displayOrder.Count - 1; i >= 0; i--)
            _editorImageLayersV067.Add(displayOrder[i]);

        _editorSelectedImageLayerV067 = dragged;
        UpdateEditorLayerZOrderV067();
        RefreshLayerListV067(dragged);
        RefreshSelectedLayerAdornerV068();
        SetEditorStatus($"Moved image layer ‘{dragged.Name}’ in the layer stack.");
        e.Handled = true;
    }
}
