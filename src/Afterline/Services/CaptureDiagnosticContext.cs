// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using Afterline.Models;
namespace Afterline.Services;

internal static partial class AfterlineLagDiagnostics
{
    internal static string? ProfileRoot {get;private set;}
    internal static bool IsActive { get; private set; }
    internal static long Requests,Evaluations,DroppedSnapshots,CleanupConfirmed,CleanupUnconfirmed,HotkeyEvents;
    internal static long ServerRefreshCalls,ServerRefreshTicks,RootProbes,RootProbeTicks,MetadataAttempts,NameHttpAttempts,TimeZoneHttpAttempts,HttpSuccesses,HttpTimeouts,HttpFailures,HttpCancelled,HttpTicks,MissingServerAddress,MissingServerName;
    internal static object ServerMetrics()=>new{
        Calls=Interlocked.Read(ref ServerRefreshCalls),Ms=Interlocked.Read(ref ServerRefreshTicks)*1000d/Stopwatch.Frequency,
        RootProbes=Interlocked.Read(ref RootProbes),RootMs=Interlocked.Read(ref RootProbeTicks)*1000d/Stopwatch.Frequency,
        HttpAttempts=Interlocked.Read(ref MetadataAttempts),NameHttpAttempts=Interlocked.Read(ref NameHttpAttempts),TimeZoneHttpAttempts=Interlocked.Read(ref TimeZoneHttpAttempts),
        HttpSuccesses=Interlocked.Read(ref HttpSuccesses),HttpTimeouts=Interlocked.Read(ref HttpTimeouts),HttpFailures=Interlocked.Read(ref HttpFailures),HttpCancelled=Interlocked.Read(ref HttpCancelled),HttpMs=Interlocked.Read(ref HttpTicks)*1000d/Stopwatch.Frequency,
        MissingAddress=Interlocked.Read(ref MissingServerAddress),MissingName=Interlocked.Read(ref MissingServerName)};
    internal static void CountRequest(string method){Interlocked.Increment(ref Requests);if(method=="Runtime.evaluate")Interlocked.Increment(ref Evaluations);}
    internal static async Task<IReadOnlyList<CapturedChatLine>> ReadHistoricalAsync(string path,CancellationToken token)
    {
        string[] lines=await File.ReadAllLinesAsync(path,token);
        var colors=await ChatColorSidecarService.MatchLinesAsync(path,lines,token);
        return lines.Select((line,index)=>new CapturedChatLine(line,colors.TryGetValue(index,out var exact)?exact.ColorRuns:null)).ToArray();
    }
}
