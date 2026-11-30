// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;

namespace Afterline.Services;

internal static class PrivateProfileStartup
{
    private static ActivationSignal? _activation;
    internal static bool IsActive { get; private set; }
    internal static bool TryStart(App app,string[] args)
    {
        if(!args.Any(arg=>arg.StartsWith("--lean-private",StringComparison.OrdinalIgnoreCase)))return false;
        IsActive=true;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        app.Dispatcher.BeginInvoke(new Action(async()=>
        {
            PrivateProfile? profile=null;
            try
            {
                if(args.Length!=1||args[0]!="--lean-private")throw new ArgumentException("Use only --lean-private to open your private profile.");
                string locator=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Afterline.Private.Test","profile-location.json");
                string? selection=null;
                FirstRunChoices? firstRun=null;
                // A pointer file means an existing profile that keeps working exactly as before. Without one, the profile lives in the
                // Data folder next to the program, and the setup runs only when that folder has no profile yet.
                bool pointer=PrivateProfileLocator.HasPointer(locator);
                if(!pointer&&!PrivateProfileLocator.BesideProfileExists(AppFolder.Root))
                {
                    // First launch: the setup collects the choices; nothing is created until the user presses Start Afterline.
                    var setup=new FirstRunWindow(AppFolder.Root);
                    setup.ShowDialog();
                    firstRun=setup.Result;
                    if(firstRun is null){app.Shutdown();return;}
                }
                try{profile=await Task.Run(()=>pointer?PrivateProfileLocator.Resolve(locator,()=>selection):PrivateProfileLocator.OpenBeside(AppFolder.Root));}
                catch(ProfileProblemException problem)
                {
                    // The saved folder is gone or damaged: offer to look for it or start fresh instead of a dead-end error.
                    var repair=new RepairWindow(problem,locator,AppFolder.Root);
                    repair.ShowDialog();
                    profile=repair.Result;
                    if(profile is {BesideProgram:true}&&profile.OwnsLease)WhatsNew.MarkSeen(profile,PrivateCaptureWindow.CurrentVersionText());
                }
                if(profile is null){app.Shutdown();return;}
                PrivateProfileRuntime.Select(profile);
                if(profile.BesideProgram){try{ProgramFolderMove.Rebase(profile,AppFolder.Root);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException){}}
                if(firstRun is not null)WhatsNew.MarkSeen(profile,PrivateCaptureWindow.CurrentVersionText());
                var session=new AfterlineLagProductionSession(profile.DataRoot,privateProfile:profile);
                var window=new PrivateCaptureWindow(session);
                app.MainWindow=window;window.Show();
                _activation=ActivationSignal.Listen(profile.Root,()=>app.Dispatcher.BeginInvoke(new Action(window.ShowFromSecondLaunch)));
                if(firstRun is not null)window.ApplyFirstRunChoices(firstRun);
                if(pointer&&!profile.BesideProgram&&PrivateProfileLocator.BesideProfileExists(AppFolder.Root))window.ShowStartupNotice("A Data folder next to Afterline.exe is not used: this install keeps its own folders. Nothing was changed.");
            }
            catch(ProfileAlreadyRunningException running) when(ActivationSignal.TrySignal(running.Root))
            {
                // Another copy owns this profile: it was asked to show its window, so there is nothing more to do here.
                app.Shutdown(0);
            }
            catch(Exception ex)
            {
                // A malformed, unavailable or incompatible private profile must
                // never fall through to ordinary startup or default storage.
                System.Windows.MessageBox.Show("Your Afterline profile could not be opened. Existing files were retained; no fallback profile was selected.\n\n"+ex.Message,
                    "Afterline private profile",MessageBoxButton.OK,MessageBoxImage.Error);
                profile?.Dispose();app.Shutdown(1);
            }
        }));
        return true;
    }
}
