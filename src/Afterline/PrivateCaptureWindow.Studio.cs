// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows.Controls;
using Afterline.Services;
namespace Afterline;

internal sealed partial class PrivateCaptureWindow
{
    internal Button OpenStudioButton {get;}=new(){Content="Open Studio",Margin=new System.Windows.Thickness(0,8,0,0)};
    internal TextBlock StudioLaunchStatus {get;}=new(){TextWrapping=System.Windows.TextWrapping.Wrap,FontSize=11};
    internal Func<string?>? StudioOpen;
    internal int StudioLaunchRequests {get;private set;}
    private void InitializeStudioLauncher()
    {
        OpenStudioButton.Click+=(_,_)=>
        {
            if(_leanClosing)return;
            StudioLaunchRequests++;
            string? error=(StudioOpen??(()=>StudioLauncher.TryOpen(AppContext.BaseDirectory)))();
            StudioLaunchStatus.Text=error??"Studio started.";
        };
        _navigation.Children.Add(OpenStudioButton);_navigation.Children.Add(StudioLaunchStatus);
    }
}
