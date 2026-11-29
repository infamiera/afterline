// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private readonly HashSet<Task> _studioWork = new();
    private readonly CancellationTokenSource _studioCancel = new();
    private StudioPreviewScheduler _studioPreview = null!;
    private StudioAutosave? _studioAutosave;
    private StudioLifetime _studioLifetime = null!;
    private bool _studioHidden, _studioClosing, _studioAllowClose, _studioGifIntent;
    private bool _studioChatPending, _studioBasePending, _studioFilterPending, _studioFitPending;
    internal Func<StudioCloseChoice>? ChooseWorkspaceClose;
    internal Func<Task<bool>>? SaveWorkspaceForTest;
    internal Action? WorkspaceClosedForTest;
    internal long ChatRenderJobs, BaseRenderJobs, GifTicks;

    private void BindStudioDocument(StudioDocument document)
    {
        if (_studioWork.Any(t => !t.IsCompleted) || _studioAutosave?.Saving == true)
            throw new InvalidOperationException("Wait for the current save/import/export before replacing this document.");
        _studioPreview.Invalidate();
        if (_studioAutosave is not null) _ = _studioAutosave.StopAsync();
        ClearStudioStorageWarning("autosave");
        _studioDocument = document; _studioRecovery = null;
        _studioLastPublishedManifest=document.Snapshot().ManifestJson;
        _studioAutosave = new(document, TimeSpan.FromMinutes(_settings.Editor.ProjectAutosaveMinutes), () => TryAutosaveEditorProjectV073(true));
        _studioLifetime = new(document, _studioAutosave, _studioPreview);
        _studioLifetime.SetMinimized(_studioHidden);
    }
    private void ConfigureStudioAutosave()
    {
        _studioAutosave?.Configure(TimeSpan.FromMinutes(_settings.Editor.ProjectAutosaveMinutes));
    }
    private string? _studioLastStamp;
    private bool _studioStampQueued;
    private void MarkStudioChanged()
    {
        if (_studioApplying || _studioClosing) return;
        FlushStudioChanges();
        if (_studioStampQueued) return;
        _studioStampQueued = true;
        _ = Dispatcher.BeginInvoke(new Action(() => { _studioStampQueued=false; if(!_studioApplying&&!_studioClosing)FlushStudioChanges(); }), DispatcherPriority.Background);
    }
    private void FlushStudioChanges()
    {
        if (_studioApplying) return;
        string stamp = StudioStateStamp();
        if (stamp == _studioLastStamp) return;
        _studioLastStamp = stamp;
        _studioDocument.Edit(json => json["StudioEditRevision"] = ++_studioEditSequence);
    }
    private void TrackStudioWork(Task work)
    {
        _studioWork.Add(work);
        if (!_studioClosing) _studioLifetime.Track(work);
        _ = FinishWorkAsync(work);
    }
    private async Task FinishWorkAsync(Task work)
    {
        try { await work; }
        catch (Exception ex) { DiagnosticLogger.Error("Studio operation did not finish.", ex); }
        finally { _studioWork.Remove(work); }
    }
    private void ConfigureStudioLifetime()
    {
        BindStudioDocument(_studioDocument);
        foreach (var input in _editorToolPanels.Values.Concat(new[]{_editorRightSidebarV067!}).SelectMany(FindLogicalInputs).Distinct())
        {
            if (input is TextBox text) text.TextChanged += (_, _) => MarkStudioChanged();
            if (input is Slider slider && !ReferenceEquals(slider, _editorBrushSizeSlider) && !ReferenceEquals(slider, _editorLayerBrushSizeV068))
                slider.ValueChanged += (_, _) => MarkStudioChanged();
            if (input is ComboBox combo && !ReferenceEquals(combo,_editorAutosaveIntervalV073) && !ReferenceEquals(combo,_editorExtraChatSelectorCanary))
                combo.SelectionChanged += (_, _) => MarkStudioChanged();
            if (input is CheckBox check) { check.Checked += (_, _) => MarkStudioChanged(); check.Unchecked += (_, _) => MarkStudioChanged(); }
        }
        if (_editorInput is not null) _editorInput.TextChanged += (_, _) => MarkStudioChanged();
        _editorPage!.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_,_)=>MarkStudioChanged()), true);
        _editorPage.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_,_)=>MarkStudioChanged()), true);
        // User edits outside the sidebar (layer manipulations/selected ranges)
        // already push their history records, which mark a revision explicitly.
        StateChanged += (_, _) => SetStudioHidden(WindowState == WindowState.Minimized);
        IsVisibleChanged += (_, _) => SetStudioHidden(!IsVisible || WindowState == WindowState.Minimized);
        Closing += StudioClosing;
        Closed += (_, _) =>
        {
            EditorTextProofingService.DetachAll();
            _studioCancel.Dispose();
            if (WorkspaceClosedForTest is not null) WorkspaceClosedForTest();
            else Application.Current.Shutdown();
        };
        _studioApplying = false;
        _studioLastStamp = StudioStateStamp();
    }
    private static IEnumerable<Control> FindLogicalInputs(DependencyObject root)
    {
        if (root is Control control) yield return control;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject node)
                foreach (var input in FindLogicalInputs(node)) yield return input;
    }
    private void SetStudioHidden(bool hidden)
    {
        if (_studioHidden == hidden) return;
        _studioHidden = hidden; _studioLifetime.SetMinimized(hidden);
        if (hidden)
        {
            PauseStudioDebounces();
            _editorSnapGuideTimerCanary.Stop(); ClearSnapGuidesCanary();
            _editorGifTimer?.Stop();
            _editorAutosaveToastCtsV073?.Cancel();
            if (_editorAutosaveToastV073 is not null) _editorAutosaveToastV073.Visibility = Visibility.Collapsed;
            _editorCloseHighlightCtsV072?.Cancel();
        }
        else if (!_studioClosing)
        {
            ResumeStudioDebounces();
            if (_studioGifIntent) StartEditorGifPreviewV060(false);
        }
    }
    private void PauseStudioDebounces()
    {
        _studioChatPending |= _editorChatRenderTimer?.IsEnabled == true;
        _studioBasePending |= _editorBaseAdjustTimer?.IsEnabled == true;
        _studioFilterPending |= _editorFilterTimerCanary?.IsEnabled == true;
        _studioFitPending |= _editorFitScheduledV073;
        _editorChatRenderTimer?.Stop();_editorBaseAdjustTimer?.Stop();_editorFilterTimerCanary?.Stop();
    }
    private void ResumeStudioDebounces()
    {
        if(_studioHidden||_studioClosing)return;
        if(_studioChatPending){_studioChatPending=false;ScheduleEditorChatRender();}
        if(_studioBasePending){_studioBasePending=false;_editorBaseAdjustTimer?.Start();}
        if(_studioFilterPending){_studioFilterPending=false;ScheduleCanaryFilterPreview();}
        if(_studioFitPending){_studioFitPending=false;ScheduleEditorFitV073();}
    }
    // On Home no project is open, so there is nothing to save, even if the empty workspace reads as changed.
    internal bool NeedsClosePrompt => _studioDocument.Dirty && !HomeVisible;
    private async void StudioClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_studioAllowClose) return;
        e.Cancel = true; if (_studioClosing) return;
        FlushStudioChanges();
        StudioCloseChoice choice = StudioCloseChoice.Discard;
        if (NeedsClosePrompt)
        {
            if (ChooseWorkspaceClose is not null) choice = ChooseWorkspaceClose();
            else
            {
                int pick = StudioDialog.Ask(this, "Close Studio?", "You have unsaved changes. Save the project first, discard it, or cancel and keep working.", new[] { "Save", "Discard", "Cancel" }, 2);
                choice = pick == 0 ? StudioCloseChoice.Save : pick == 1 ? StudioCloseChoice.Discard : StudioCloseChoice.Cancel;
            }
        }
        if (choice == StudioCloseChoice.Cancel) return;
        _studioClosing = true; _workspaceHost.IsEnabled = false;
        PauseStudioDebounces();_editorGifTimer?.Stop();_editorSnapGuideTimerCanary.Stop();
        _editorAutosaveToastCtsV073?.Cancel(); _editorCloseHighlightCtsV072?.Cancel();
        _editorOpenMenuPopupCanaryV4?.SetCurrentValue(Popup.IsOpenProperty, false);
        bool close = await _studioLifetime.CloseAsync(choice, async () =>
        {
            // During a coordinated close no new UI operation may begin. This
            // mandatory save is awaited directly by Lifetime, not re-registered.
            if (!await (SaveWorkspaceForTest?.Invoke() ?? SaveCurrentEditorProjectV067())) throw new IOException("Project save was canceled or newer edits remain.");
        });
        if (!close)
        {
            _studioClosing = false; _workspaceHost.IsEnabled = true;
            ResumeStudioDebounces();
            SetEditorStatus("Close paused: " + (_studioLifetime.LastError?.Message ?? "save canceled"));
            if (!_studioHidden && _studioGifIntent) StartEditorGifPreviewV060(false);
            return;
        }
        _studioCancel.Cancel();
        foreach (Window child in OwnedWindows.Cast<Window>().ToArray()) child.Close();
        _studioAllowClose = true; _ = Dispatcher.BeginInvoke(new Action(Close));
    }
}
