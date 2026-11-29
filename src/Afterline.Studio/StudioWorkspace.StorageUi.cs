// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private Border? _studioStorageWarning;
    private TextBlock? _studioStorageWarningText;
    private string? _studioStorageWarningCategory;
    private void ShowStudioStorageWarning(string category,string message)
    {
        if(_studioStorageWarning is null)
        {
            var content=new DockPanel();
            var dismiss=new Button{Content="Dismiss",Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            dismiss.Click+=(_,_)=>_studioStorageWarning!.Visibility=Visibility.Collapsed;
            DockPanel.SetDock(dismiss,Dock.Right);content.Children.Add(dismiss);
            _studioStorageWarningText=new TextBlock{TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
            _studioStorageWarningText.SetResourceReference(TextBlock.ForegroundProperty,"Warning");content.Children.Add(_studioStorageWarningText);
            _studioStorageWarning=new Border{Child=content,Padding=new Thickness(14),Margin=new Thickness(16),VerticalAlignment=VerticalAlignment.Bottom,BorderThickness=new Thickness(1)};
            _studioStorageWarning.SetResourceReference(Border.BackgroundProperty,"Raised");
            _studioStorageWarning.SetResourceReference(Border.BorderBrushProperty,"Warning");
            Panel.SetZIndex(_studioStorageWarning,250);_workspaceHost.Children.Add(_studioStorageWarning);
        }
        _studioStorageWarningCategory=category;_studioStorageWarningText!.Text=message;_studioStorageWarning.Visibility=Visibility.Visible;
    }
    private void ClearStudioStorageWarning(string category)
    {if(_studioStorageWarningCategory==category&&_studioStorageWarning is not null)_studioStorageWarning.Visibility=Visibility.Collapsed;}
    private bool SaveStudioSettings()
    {
        try{_settingsService.Save(_settings);ClearStudioStorageWarning("settings");return true;}
        catch(Exception ex)
        {
            DiagnosticLogger.Error("Unable to save Studio settings.",ex);
            ShowStudioStorageWarning("settings","Editor settings could not be saved. Changes apply to this session only. Existing files were retained. "+ex.Message);
            return false;
        }
    }
}
