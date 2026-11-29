// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Afterline.Studio;

internal static class Program
{
    [STAThread] private static int Main(string[] args)
    {
        if(args.Contains("--second-monitor")){WindowPlacement.Active=true;WindowPlacement.FillMonitor=true;WindowPlacement.HideFromTaskbar=false;args=args.Where(a=>a!="--second-monitor").ToArray();}
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        if(args.Length>0&&args[0].StartsWith("--studio-",StringComparison.Ordinal)&&args[0].EndsWith("-test",StringComparison.Ordinal))WindowPlacement.Active=true;
        if(args.Length==2&&args[0]=="--studio-self-test")
        {
            string root;
            try{root=Path.GetFullPath(args[1]);if(Directory.Exists(root))return 2;Directory.CreateDirectory(root);}catch{return 2;}
            app.Dispatcher.BeginInvoke(new Action(async()=>{try{await FoundationTests.RunAsync(root);app.Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());app.Shutdown(1);}}));
        }
        else if(args.Length==2&&(args[0]=="--studio-workspace-test"||args[0]=="--studio-validation-test"||args[0]=="--studio-release-test"))
        {
            string root;
            try{root=Path.GetFullPath(args[1]);if(Directory.Exists(root))return 2;Directory.CreateDirectory(root);}catch{return 2;}
            StudioPaths.Configure(Path.Combine(root,"StudioData"));
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Afterline Studio;component/StudioResources.xaml",UriKind.Relative)});
            app.Dispatcher.BeginInvoke(new Action(async()=>{try{if(args[0]=="--studio-release-test")await StudioWorkspace.RunReleaseProbeAsync(root);else if(args[0]=="--studio-validation-test")await StudioWorkspace.RunValidationAsync(root);else await StudioWorkspace.RunWorkspaceTestsAsync(root);app.Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());app.Shutdown(1);}}));
        }
        else if(args.Length==2&&(args[0]=="--studio-startup-test"||args[0]=="--studio-startup-close-test"))
        {
            string root;
            try{root=Path.GetFullPath(args[1]);if(Directory.Exists(root))return 2;Directory.CreateDirectory(root);}catch{return 2;}
            StudioPaths.Configure(Path.Combine(root,"StudioData"));
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Afterline Studio;component/StudioResources.xaml",UriKind.Relative)});
            // Match normal startup: Show executes before Application.Run.
            var window=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};
            app.MainWindow=window;window.Show();
            app.Dispatcher.BeginInvoke(new Action(async()=>{try{await window.RunNormalStartupTestAsync(root,args[0]=="--studio-startup-close-test");app.Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());app.Shutdown(1);}}));
        }
        else if(args.Length==2&&args[0]=="--studio-saveclean-test")
        {
            string root;
            try{root=Path.GetFullPath(args[1]);if(Directory.Exists(root))return 2;Directory.CreateDirectory(root);}catch{return 2;}
            StudioPaths.Configure(Path.Combine(root,"StudioData"));
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Afterline Studio;component/StudioResources.xaml",UriKind.Relative)});
            var window=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};
            app.MainWindow=window;window.Show();
            app.Dispatcher.BeginInvoke(new Action(async()=>{try{await window.RunSaveCleanTestAsync(root);app.Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());app.Shutdown(1);}}));
        }
        else if(args.Length==0)
        {
            StudioPaths.Configure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Afterline Studio"));
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Afterline Studio;component/StudioResources.xaml",UriKind.Relative)});
            var window=new StudioWorkspace{WindowState=WindowPlacement.Active?WindowState.Normal:WindowState.Maximized};app.MainWindow=window;window.Show();
        }
        else return 2;
        return app.Run();
    }
}

// Internal checkpoint host, not the completed editor or a user release.
internal sealed class StudioFoundationWindow : Window
{
    internal StudioDocument Document {get;}=new("{\"FormatVersion\":1}");
    internal StudioPreviewScheduler Preview {get;}
    internal StudioAutosave Autosave {get;}
    internal StudioLifetime Lifetime {get;}
    internal Func<StudioCloseChoice>? ChooseClose;
    internal Func<Task> SaveDocument=()=>throw new InvalidOperationException("Workspace/save target is not ported yet.");
    internal Action? ClosedForTest;
    private bool _allowClose,_waiting;
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    internal StudioFoundationWindow()
    {
        WindowPlacement.Apply(this);
        Title="Afterline Studio — Foundation checkpoint";Width=750;Height=420;
        Background=new SolidColorBrush(Color.FromRgb(17,21,27));Foreground=Brushes.White;
        var panel=new StackPanel{Margin=new Thickness(24)};Content=panel;
        panel.Children.Add(new TextBlock{Text="Afterline Studio",FontSize=26});
        panel.Children.Add(new TextBlock{Text="Internal foundation checkpoint. The full editor workspace is not ported yet. This is not a reduced-feature replacement release.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,16,0,16)});panel.Children.Add(_status);
        Preview=new(a=>Dispatcher.InvokeAsync(a).Task);
        // No settings/project adoption. Autosave is configured by future document workflows.
        Autosave=new(Document,TimeSpan.Zero,()=>SaveDocument());Lifetime=new(Document,Autosave,Preview);
        StateChanged+=(_,_)=>Lifetime.SetMinimized(WindowState==WindowState.Minimized);
        Closing+=async(_,e)=>
        {
            if(_allowClose)return;e.Cancel=true;if(_waiting)return;
            StudioCloseChoice choice=StudioCloseChoice.Discard;
            if(Document.Dirty)
            {
                if(ChooseClose is not null)choice=ChooseClose();
                else{var result=MessageBox.Show(this,"Save changes before closing?","Afterline Studio",MessageBoxButton.YesNoCancel);choice=result==MessageBoxResult.Yes?StudioCloseChoice.Save:result==MessageBoxResult.No?StudioCloseChoice.Discard:StudioCloseChoice.Cancel;}
            }
            _waiting=true;
            bool close=await Lifetime.CloseAsync(choice,()=>SaveDocument());_waiting=false;
            if(close){_allowClose=true;_ = Dispatcher.BeginInvoke(new Action(Close));}
            else _status.Text=Lifetime.LastError is null?"Close canceled.":"Close paused: "+Lifetime.LastError.Message;
        };
        Closed+=(_,_)=>{if(ClosedForTest is not null)ClosedForTest();else Application.Current.Shutdown();};
    }
}
