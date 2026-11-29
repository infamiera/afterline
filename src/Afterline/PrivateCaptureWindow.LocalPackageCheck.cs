// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Afterline.Services;
namespace Afterline;

internal sealed partial class PrivateCaptureWindow
{
    private Button? _localPackageButton;
    private TextBlock? _localPackageStatus;
    private CancellationTokenSource? _localPackageCancellation;
    private Task? _localPackageTask;
    internal Func<string?>? LocalPackagePicker;
    internal Func<string,string,CancellationToken,Task<LocalPackageInfo>>? LocalPackageLoad;
    private void InitializeLocalPackageCheck()
    {
        if(LiveNav.Parent is not StackPanel nav)return;
        _localPackageButton=new Button{Content="Check package",Height=ButtonHeight,Padding=ButtonPadding,Margin=new Thickness(0,8,0,0)};
        _localPackageStatus=new TextBlock{Text="Manual updates only.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0),FontSize=11};
        _localPackageButton.Click+=async(_,_)=>await CheckLocalPackageAsync();
        nav.Children.Add(_localPackageButton);nav.Children.Add(_localPackageStatus);
    }
    internal Task CheckLocalPackageAsync()
    {
        if(_leanClosing||_localPackageTask is {IsCompleted:false})return _localPackageTask??Task.CompletedTask;
        return _localPackageTask=CheckLocalPackageCoreAsync();
    }
    private async Task CheckLocalPackageCoreAsync()
    {
        string? path;
        try
        {
            if(LocalPackagePicker is not null)path=LocalPackagePicker();
            else{var picker=new OpenFileDialog{Title="Choose an Afterline private package",Filter="ZIP packages (*.zip)|*.zip",Multiselect=false,CheckFileExists=true};path=picker.ShowDialog(this)==true?picker.FileName:null;}
        }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){if(_localPackageStatus is not null)_localPackageStatus.Text="Could not open the package picker.";return;}
        if(path is null)return;
        using var cancel=new CancellationTokenSource();_localPackageCancellation=cancel;
        _localPackageButton!.IsEnabled=false;_localPackageStatus!.Text="Reading selected package...";
        try
        {
            string current=typeof(PrivateCaptureWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion??"Unknown";
            var value=await (LocalPackageLoad??LocalPackageInspector.InspectAsync)(path,current,cancel.Token);
            if(!_leanClosing)_localPackageStatus.Text=value.Comparison+Environment.NewLine+value.Version+Environment.NewLine+"Not verified. Nothing installed.";
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException)
        {if(!_leanClosing)_localPackageStatus.Text="Could not read a supported private package. Files were left unchanged.";}
        finally{_localPackageCancellation=null;if(!_leanClosing)_localPackageButton.IsEnabled=true;}
    }
    private async Task StopLocalPackageCheckAsync()
    {
        if(_localPackageButton is not null)_localPackageButton.IsEnabled=false;
        _localPackageCancellation?.Cancel();if(_localPackageTask is not null)await _localPackageTask;
    }
}
