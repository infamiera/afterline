// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System;
using System.IO;
using System.Windows;
using Afterline.Services;
namespace Afterline;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        // The update helper: the new program, started from <program folder>\.update\staging, swaps the files after the old process exits.
        if(e.Args.Length==3 && e.Args[0]=="--apply-update" && int.TryParse(e.Args[1],out int updatePid))
        {
            int code;try{code=UpdateApplier.RunHelper(Path.GetFullPath(e.Args[2]),updatePid);}catch(Exception){code=1;}
            Shutdown(code);return;
        }
        if(e.Args.Length>0&&e.Args[0].StartsWith("--private-",StringComparison.Ordinal)&&e.Args[0].Contains("-test",StringComparison.Ordinal))WindowPlacement.Active=true;
        RoundedCorners.Install();
        if(e.Args.Length==1 && e.Args[0]=="--second-monitor"){WindowPlacement.Active=true;WindowPlacement.HideFromTaskbar=false;PrivateProfileStartup.TryStart(this,new[]{"--lean-private"});return;}
        // Started by "Restart": wait (up to 30 seconds) for the old process to finish so the profile lease is free, then open normally.
        if(e.Args.Length==2 && e.Args[0]=="--wait-for-pid" && int.TryParse(e.Args[1],out int oldPid))
        {
            try{using var old=System.Diagnostics.Process.GetProcessById(oldPid);old.WaitForExit(30000);}catch(ArgumentException){}catch(InvalidOperationException){}
            PrivateProfileStartup.TryStart(this,new[]{"--lean-private"});return;
        }
        if(e.Args.Length==0 || (e.Args.Length==1 && e.Args[0]=="--lean-private"))
        {PrivateProfileStartup.TryStart(this,new[]{"--lean-private"});return;}
        // Shows the first-launch setup only, for checking how it looks. It writes one result file in the given new folder and nothing else.
        if(e.Args.Length==2 && e.Args[0]=="--private-first-run-test")
        {
            try
            {
                string root=Path.GetFullPath(e.Args[1]);if(Directory.Exists(root)){Shutdown(1);return;}Directory.CreateDirectory(root);
                var setup=new FirstRunWindow(AppContext.BaseDirectory);setup.ShowDialog();
                File.WriteAllText(Path.Combine(root,"RESULT.txt"),setup.Result is null?"Closed without starting.":"Start pressed: "+setup.Result);
                Shutdown(0);
            }
            catch{Shutdown(1);}
            return;
        }
        if(e.Args.Length==2 && e.Args[0]=="--private-profile-test")
        {
            try
            {
                string root=Path.GetFullPath(e.Args[1]);if(Directory.Exists(root)){Shutdown(1);return;}Directory.CreateDirectory(root);
                Dispatcher.BeginInvoke(new Action(async()=>{try{await PrivateOnlyProfileTests.Run(root);Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());Shutdown(1);}}));
            }
            catch{Shutdown(1);}
            return;
        }
        if(e.Args.Length==2 && e.Args[0] is "--private-self-test" or "--private-self-test-fail")
        {
            try{string root=Path.GetFullPath(e.Args[1]);if(Directory.Exists(root))throw new IOException("Test folder must be new.");Directory.CreateDirectory(root);PrivateShellTests.Start(this,root,e.Args[0]=="--private-self-test-fail");}
            catch{Shutdown(1);}
            return;
        }
        Shutdown(2);
    }
    protected override void OnExit(ExitEventArgs e){PrivateProfileRuntime.Release();base.OnExit(e);}
}
