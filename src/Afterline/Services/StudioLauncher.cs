// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
namespace Afterline.Services;

// Called only by the explicit Open Studio action. No discovery, watcher or timer.
internal static class StudioLauncher
{
    internal static string? TryOpen(string baseDirectory,Action<ProcessStartInfo>? start=null,Func<string,bool>? exists=null)
    {
        try
        {
            string folder=Path.Combine(Path.GetFullPath(baseDirectory),"Studio");
            string executable=Path.Combine(folder,"Afterline Studio.exe");
            if(!(exists??File.Exists)(executable))
                return "Studio is missing. Place the full extracted Studio package in the Studio folder beside Afterline, then try Open Studio again.";
            var info=new ProcessStartInfo(executable){WorkingDirectory=folder,UseShellExecute=false};
            if(start is not null)start(info);
            else {using var process=Process.Start(info);if(process is null)return "Studio could not be started. Check its extracted files and try again.";}
            return null;
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        {return "Studio could not be started. Check that its full package is extracted in the Studio folder beside Afterline, then try again.";}
    }
}
