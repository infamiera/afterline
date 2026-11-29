// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

internal sealed record AfterlineLagMode(string Name, bool Connect=false, bool Capture=false, bool Observe=false, bool Render=false, bool Output=false, bool Hotkeys=false, bool ServerRefresh=false,bool ProductionPath=false)
{
    internal static AfterlineLagMode Parse(string name) => name.ToLowerInvariant() switch
    {
        "static" => new("static"), "headless" => new("headless"),
        "status" => new("status"), "telemetry" => new("telemetry"),
        "idle" => new("idle"), "reader" => new("reader",Render:true), "hotkeys" => new("hotkeys",Hotkeys:true),
        "connect" => new("connect",Connect:true), "poll" => new("poll",true,true),
        "observe" => new("observe",true,true,true), "render" => new("render",true,true,true,true),
        "output" => new("output",true,true,true,Output:true),
        "combined" => new("combined",true,true,true,true,true),
        "combined-server" => new("combined-server",true,true,true,true,true,ServerRefresh:true),
        "production" => new("production",true,true,true,true,true,ServerRefresh:true,ProductionPath:true),
        "production-ui" => new("production-ui",true,true,true,true,true,ServerRefresh:true,ProductionPath:true),
        _ => throw new ArgumentException("Mode must be static, headless, status, telemetry, idle, reader, hotkeys, connect, poll, observe, render, output, combined, combined-server, production or production-ui.")
    };
}

