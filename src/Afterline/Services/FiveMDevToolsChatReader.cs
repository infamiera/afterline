// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Afterline.Models;

namespace Afterline.Services;

internal sealed record ObservedChatSnapshot(
    IReadOnlyList<CapturedChatLine> Lines,
    DateTimeOffset ObservedAtUtc,
    IReadOnlyList<CapturedChatLine>? AddedLines = null,
    bool IsBaseline = false,
    long ReaderGeneration = 0,
    bool IsChatSurfaceUnavailable = false, ServerSessionInfo? Server = null);

internal sealed class ServerIdentityUnavailableException : IOException
{
    internal ServerIdentityUnavailableException()
        : base("FiveM server address is unavailable; capture is waiting for server identity.") { }
}

public sealed partial class FiveMDevToolsChatReader : IAsyncDisposable
{
    private static readonly Uri TargetsUri = new("http://127.0.0.1:13172/json");
    private const string RootUiUrl = "nui://game/ui/root.html";
    private const string ClientFramePrefix = "https://cfx-nui-client/";
    private const string ChatChangedBinding = "afterlineChatChanged";

    private const string ReadChatExpression = """
        JSON.stringify((function(){
          var styles=new WeakMap();
          function styleOf(node,pseudo){
            var cache=styles.get(node);if(!cache){cache={};styles.set(node,cache);}
            var key=pseudo||'element';if(!cache[key])cache[key]=window.getComputedStyle(node,pseudo||null);
            return cache[key];
          }
          function readColor(node){
            try {
              var element=node.nodeType===1?node:node.parentElement;
              var computed=styleOf(element);
              var value=computed.color||'';
              var values=value.match(/[\d.]+/g)||[];
              var italic=computed.fontStyle==='italic'||computed.fontStyle==='oblique';
              if(values.length<3) return {Red:255,Green:255,Blue:255,Alpha:255,Italic:italic};
              return {
                Red:Math.max(0,Math.min(255,Math.round(Number(values[0])))),
                Green:Math.max(0,Math.min(255,Math.round(Number(values[1])))),
                Blue:Math.max(0,Math.min(255,Math.round(Number(values[2])))),
                Alpha:values.length>3?Math.max(0,Math.min(255,Math.round(Number(values[3])*255))):255,
                Italic:italic
              };
            } catch (_) {
              return {Red:255,Green:255,Blue:255,Alpha:255,Italic:false};
            }
          }
          function readPseudoColor(node,pseudo){
            try {
              var computed=styleOf(node,pseudo);
              var value=computed.color||'';
              var values=value.match(/[\d.]+/g)||[];
              var italic=computed.fontStyle==='italic'||computed.fontStyle==='oblique';
              if(values.length<3) return {Red:168,Green:178,Blue:190,Alpha:255,Italic:italic};
              return {
                Red:Math.max(0,Math.min(255,Math.round(Number(values[0])))),
                Green:Math.max(0,Math.min(255,Math.round(Number(values[1])))),
                Blue:Math.max(0,Math.min(255,Math.round(Number(values[2])))),
                Alpha:values.length>3?Math.max(0,Math.min(255,Math.round(Number(values[3])*255))):255,
                Italic:italic
              };
            } catch (_) {
              return {Red:168,Green:178,Blue:190,Alpha:255,Italic:false};
            }
          }
          function hiddenTimestamp(row){
            var nodes=[row].concat(Array.from(row.querySelectorAll('*')));
            var pattern=/\b\d{1,2}:\d{2}:\d{2}\b/;
            function timestampFromValue(value){
              value=String(value||'').trim();
              var formatted=value.match(pattern);
              if(formatted) return formatted[0];
              // Some chat resources retain the event clock as an epoch on
              // data-time/data-timestamp rather than rendering it. Restrict
              // this conversion to plausible Unix seconds/milliseconds so a
              // player ID or arbitrary numeric message can never be treated
              // as a clock.
              if(!/^\d{10,13}$/.test(value)) return null;
              var epoch=Number(value);
              if(value.length===10) epoch*=1000;
              var date=new Date(epoch);
              if(isNaN(date.getTime()) || date.getUTCFullYear()<2020 || date.getUTCFullYear()>2100) return null;
              return String(date.getHours()).padStart(2,'0')+':' +
                String(date.getMinutes()).padStart(2,'0')+':' +
                String(date.getSeconds()).padStart(2,'0');
            }
            for(var i=0;i<nodes.length;i++){
              var node=nodes[i];
              var attributes=Array.from(node.attributes||[]);
              for(var j=0;j<attributes.length;j++){
                var attributeName=String(attributes[j].name||'').toLowerCase();
                var attributeValue=String(attributes[j].value||'');
                var attributeMatch=timestampFromValue(attributeValue);
                if(attributeMatch &&
                  (pattern.test(attributeValue) || /(?:time|timestamp|\bts\b|created|sent)/.test(attributeName)))
                  return {value:attributeMatch,color:readColor(node)};
              }
              var before=String(styleOf(node,'::before').content||'');
              var beforeMatch=timestampFromValue(before);
              if(beforeMatch) return {value:beforeMatch,color:readPseudoColor(node,'::before')};
              var after=String(styleOf(node,'::after').content||'');
              var afterMatch=timestampFromValue(after);
              if(afterMatch) return {value:afterMatch,color:readPseudoColor(node,'::after')};
            }
            return null;
          }
          function sameColor(left,right){
            return left.Red===right.Red&&left.Green===right.Green&&left.Blue===right.Blue&&
              left.Alpha===right.Alpha&&left.Italic===right.Italic;
          }
          function readRow(row){
            var chunks=[];
            var rowVisibility=styleOf(row).visibility;
            function add(value,color){ if(value) chunks.push({text:value,color:color}); }
            function walk(node){
              if(node.nodeType===3){ add(node.nodeValue||'',readColor(node)); return; }
              if(node.nodeType!==1) return;
              var tag=(node.tagName||'').toUpperCase();
              if(tag==='SCRIPT'||tag==='STYLE'||tag==='NOSCRIPT') return;
              var computed=styleOf(node);
              if(node!==row&&(computed.display==='none'||(rowVisibility==='visible'&&(computed.visibility==='hidden'||computed.visibility==='collapse')))) return;
              if(tag==='BR'){ add(' ',readColor(node)); return; }
              var block=computed.display==='block'||computed.display==='flex'||computed.display==='grid'||
                computed.display==='list-item'||computed.display==='table-row';
              if(block&&chunks.length) add(' ',readColor(node));
              Array.prototype.forEach.call(node.childNodes,walk);
              if(block&&chunks.length) add(' ',readColor(node));
            }
            walk(row);
            var text='';
            var runs=[];
            var pendingSpace=false;
            function append(value,color){
              if(!value) return;
              var start=text.length;
              text+=value;
              var previous=runs.length?runs[runs.length-1]:null;
              if(previous&&previous.Start+previous.Length===start&&sameColor(previous,color)){
                previous.Length+=value.length;
              } else {
                runs.push({Start:start,Length:value.length,Red:color.Red,Green:color.Green,Blue:color.Blue,Alpha:color.Alpha,Italic:color.Italic});
              }
            }
            chunks.forEach(function(chunk){
              for(var i=0;i<chunk.text.length;i++){
                var character=chunk.text.charAt(i);
                if(/\s/.test(character)){
                  if(text.length) pendingSpace=true;
                  continue;
                }
                if(pendingSpace&&text.length) append(' ',chunk.color);
                pendingSpace=false;
                append(character,chunk.color);
              }
            });
            var result={Text:text,ColorRuns:runs};
            if(!/^\[\d{1,2}:\d{2}:\d{2}\]/.test(result.Text)){
              var hidden=hiddenTimestamp(row);
              if(hidden){
                var prefix='['+hidden.value+'] ';
                result.ColorRuns=result.ColorRuns.map(function(run){
                  run.Start+=prefix.length;
                  return run;
                });
                result.ColorRuns.unshift({Start:0,Length:prefix.length,Red:hidden.color.Red,Green:hidden.color.Green,Blue:hidden.color.Blue,Alpha:hidden.color.Alpha,Italic:hidden.color.Italic});
                result.Text=prefix+result.Text;
              }
            }
            return result;
          }
          // Reuse the exact row decoder for observer-delivered additions.
          // It retains timestamps rendered through data attributes/pseudo
          // elements and captures colour runs without re-reading a viewport.
          window.__afterlineReadChatRow=readRow;
          return Array.from(document.querySelectorAll('.chat__messages > li'))
            .map(readRow)
            .filter(function(line){return line.Text.length>0;});
        })())
        """;

    private static readonly string InstallChatObserverExpression =
        "(function(){" + ReadChatExpression + ";" +
        "var binding=window['" + ChatChangedBinding + "'];" +
        "if(typeof binding!=='function') return false;" +
        "var previous=window.__afterlineChatObserver;" +
        "if(previous){try{previous.chatObserver&&previous.chatObserver.disconnect();}catch(_){}try{previous.rootObserver&&previous.rootObserver.disconnect();}catch(_){}try{previous.messageHandler&&window.removeEventListener('message',previous.messageHandler,true);}catch(_){}}" +
        "var state={streamId:'__AFTERLINE_STREAM__',sequence:0,chat:null,chatObserver:null,rootObserver:null,messageHandler:null,frame:0,knownRows:null,pendingRows:[],isBaseline:false,unavailableReported:false};" +
        // Chat timestamps are only useful at the point a row arrives. Do not
        // debounce a busy scene: one animation frame lets FiveM finish the DOM
        // write while preserving the earliest practical observation time.
        "function readAddedRow(row){try{var reader=window.__afterlineReadChatRow;if(typeof reader==='function'){var parsed=reader(row);if(parsed&&parsed.Text)return parsed;}}catch(_){}var text=(row&&row.innerText?row.innerText:'').replace(/\\s+/g,' ').trim();return text?{Text:text,ColorRuns:[]}:null;}" +
        // If a new row arrives between attach and its first animation frame,
        // emit it as an event instead of silently absorbing it into a viewport
        // baseline. A player can scroll that viewport, but the mutation itself
        // is authoritative that this row just appeared.
        "function emit(){state.frame=0;try{var baseline=state.isBaseline&&state.pendingRows.length===0;var lines=baseline?" + ReadChatExpression + ":[];var added=[];if(!baseline){state.pendingRows.forEach(function(row){var line=readAddedRow(row);if(line)added.push(line);});}state.pendingRows=[];state.isBaseline=false;binding(JSON.stringify({StreamId:state.streamId,Sequence:++state.sequence,ObservedAtUnixMilliseconds:Date.now(),LinesJson:lines,AddedLinesJson:JSON.stringify(added),IsBaseline:baseline}));}catch(_){}}" +
        "function schedule(){if(!state.frame)state.frame=requestAnimationFrame(emit);}" +
        "function attach(){var chat=document.querySelector('.chat__messages');if(chat===state.chat)return;if(state.chatObserver){if(state.collect)state.collect(state.chatObserver.takeRecords());state.chatObserver.disconnect();}if(state.pendingRows.length){if(state.frame)cancelAnimationFrame(state.frame);emit();}state.chat=chat;state.chatObserver=null;state.pendingRows=[];state.knownRows=new WeakSet();if(!chat){if(!state.unavailableReported){state.unavailableReported=true;binding(JSON.stringify({StreamId:state.streamId,Sequence:++state.sequence,ObservedAtUnixMilliseconds:Date.now(),LinesJson:'[]',IsChatSurfaceUnavailable:true}));}return;}state.unavailableReported=false;Array.from(chat.children).forEach(function(node){if(node&&node.matches&&node.matches('li'))state.knownRows.add(node);});state.isBaseline=true;state.collect=function(records){var removed=[];var added=[];records.forEach(function(record){if(record.type!=='childList'||record.target!==state.chat)return;Array.from(record.removedNodes).forEach(function(node){if(node&&node.matches&&node.matches('li'))removed.push(node);});Array.from(record.addedNodes).forEach(function(node){if(node&&node.matches&&node.matches('li')&&!state.knownRows.has(node)){state.knownRows.add(node);added.push(node);}});});if(removed.length>=3&&added.length>=3){var body=function(node){return (node.innerText||'').replace(/^\\[\\d{1,2}:\\d{2}:\\d{2}\\]\\s*/, '').replace(/\\s+/g,' ').trim();};var counts={};removed.forEach(function(node){var key=body(node);counts[key]=(counts[key]||0)+1;});var matched=added.filter(function(node){var key=body(node);if(counts[key]>0){counts[key]--;return true;}return false;});if(matched.length>=3)added=added.filter(function(node){return matched.indexOf(node)<0;});}added.forEach(function(node){if(state.pendingRows.indexOf(node)<0)state.pendingRows.push(node);});if(state.pendingRows.length)schedule();};state.chatObserver=new MutationObserver(state.collect);state.chatObserver.observe(chat,{childList:true});schedule();}" +
        "state.rootObserver=new MutationObserver(attach);state.rootObserver.observe(document.documentElement,{childList:true,subtree:true});" +
        "state.stop=function(){if(state.chatObserver&&state.collect)state.collect(state.chatObserver.takeRecords());state.chatObserver&&state.chatObserver.disconnect();state.rootObserver&&state.rootObserver.disconnect();if(state.frame)cancelAnimationFrame(state.frame);if(state.pendingRows.length||state.isBaseline)emit();return {StreamId:state.streamId,Sequence:state.sequence};};window.__afterlineChatObserver=state;attach();return true;" +
        "})()";

    private const string LegacyReadChatExpression =
        "JSON.stringify(Array.from(document.querySelectorAll('.chat__messages > li'))" +
        ".map(function(el){return (el.innerText || '').replace(/\\s+/g,' ').trim();})" +
        ".filter(function(x){return x.length > 0;}))";

    // Prefer FiveM's documented loading-screen handover data when it is exposed
    // in the evaluated NUI page. For already-connected sessions, keep only the
    // root `serverAddress` endpoint as a compatibility fallback. Friendly names
    // are resolved from documented handover fields or normal server info endpoints.
    private const string ReadServerStateExpression =
        "JSON.stringify((function(){" +
        "var h=(typeof window==='object'&&window&&typeof window.nuiHandoverData==='object'&&window.nuiHandoverData)?window.nuiHandoverData:{};" +
        "var d=(typeof h.serverAddress==='string')?h.serverAddress:'';" +
        "var a=(typeof serverAddress==='string')?serverAddress:'';" +
        "return {address:(d||a),name:(h.serverName||h.projectName||h.hostname||'')};" +
        "})())";

    private static readonly JsonSerializerOptions ServerHintJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ServerVariableNameProperties =
    {
        "sv_projectName",
        "sv_hostname",
        "serverName"
    };

    private static readonly string[] ServerRootNameProperties =
    {
        "serverName",
        "hostname",
        "name"
    };

    private static readonly string[] ServerTimeZoneProperties =
    {
        "sv_timezone",
        "server_timezone",
        "serverTimeZone",
        "timezone",
        "timeZone",
        "tz",
        "utc_offset",
        "utcOffset"
    };

    private static readonly JsonElement EmptyResult = CreateEmptyResult();

    private readonly HttpClient _http;
    private readonly AfterlineLagMode? _lagMode;
    private readonly Uri? _lagTargets;
    private int _observerMayBeInstalled;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pendingRequests = new();
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly Channel<ObservedChatSnapshot> _observedSnapshots = Channel.CreateUnbounded<ObservedChatSnapshot>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly Dictionary<string, string> _resolvedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ServerTimeZoneHint> _resolvedTimeZones = new(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _receiveBuffer = new byte[8192];
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _connectionCts;
    private Task? _receivePump;
    private int _contextId;
    private int _requestId;
    private ServerSessionInfo _currentServer = ServerSessionInfo.Unknown;
    private string? _lastResolutionAddress;
    private DateTime _lastResolutionAttemptUtc = DateTime.MinValue;
    private string? _lastTimeZoneResolutionAddress;
    private DateTime _lastTimeZoneResolutionAttemptUtc = DateTime.MinValue;
    private bool _exactColorFallbackLogged;
    private bool _observerFallbackLogged;
    private string? _lastTargetDiagnosticSignature;
    private string? _lastFrameDiagnosticSignature;
    private bool _missingServerHintLogged;
    private bool _multipleRootTargetsLogged;
    private bool _eventCaptureAvailable;
    private string[] _lastExactVisibleText = Array.Empty<string>();
    private long _readerGeneration;

    public ServerSessionInfo CurrentServer => _currentServer;
    internal bool EventCaptureAvailable => _eventCaptureAvailable;
    internal int LagPendingSnapshots=>(int)Math.Min(int.MaxValue,PendingEvents);

    public FiveMDevToolsChatReader()
    {
        var handler = new HttpClientHandler { UseProxy = false };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
    }

    internal FiveMDevToolsChatReader(AfterlineLagMode mode, Uri? fixtureTargets = null) : this()
    {
        if (fixtureTargets is not null && !IsLoopback(fixtureTargets)) throw new ArgumentException("Diagnostic fixture must be local.");
        _lagMode = mode;
        _lagTargets = fixtureTargets;
        if(!mode.ProductionPath)
            _observedSnapshots = Channel.CreateBounded<ObservedChatSnapshot>(new BoundedChannelOptions(32) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    }

    internal Task LagConnectAsync(CancellationToken token)
    {
        if (_lagMode?.Connect != true) throw new InvalidOperationException("Connection disabled in this diagnostic mode.");
        return EnsureConnectedAsync(token);
    }

    internal async Task<IReadOnlyList<CapturedChatLine>> LagReadAsync(CancellationToken token)
    {
        if (_lagMode?.Capture != true) throw new InvalidOperationException("Capture disabled in this diagnostic mode.");
        await EnsureConnectedAsync(token);
        await LagRefreshServerAsync(token);
        string? json = await EvaluateChatExpressionAsync(ReadChatExpression, token);
        var rows = string.IsNullOrWhiteSpace(json) ? Array.Empty<CapturedChatLine>() : JsonSerializer.Deserialize<CapturedChatLine[]>(json) ?? Array.Empty<CapturedChatLine>();
        return (await StabilizeNewChatRowsAsync(rows, token)).Where(r => !string.IsNullOrWhiteSpace(r.Text)).Select(NormalizeCapturedLine).ToArray();
    }

    internal async Task<ObservedChatSnapshot?> LagWaitAsync(CancellationToken token)
    {
        if (_lagMode?.Observe != true) throw new InvalidOperationException("Observer disabled in this diagnostic mode.");
        await EnsureConnectedAsync(token);
        await LagRefreshServerAsync(token);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(TimeSpan.FromSeconds(2));
        try { var item=await _observedSnapshots.Reader.ReadAsync(wait.Token); Dequeued(item);CompleteObserved(item);return item; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    private async Task LagRefreshServerAsync(CancellationToken token)
    {
        if(_lagMode?.ServerRefresh!=true)return;
        await RefreshServerInfoAsync(token);
    }

    private async Task RemoveObserverAsync()
    {
        if (Interlocked.Exchange(ref _observerMayBeInstalled,0)==0) {if(CutoffStatus=="Waiting for browser flush")CutoffStatus=_cutoffUnconfirmed?"Browser cutoff unconfirmed":"No active observer";return;}
        if (_socket?.State != WebSocketState.Open) { _cutoffUnconfirmed=true;CutoffStatus="Browser cutoff unconfirmed";if(_lagMode is not null)Interlocked.Increment(ref AfterlineLagDiagnostics.CleanupUnconfirmed); return; }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            JsonElement result = await RequestAsync("Runtime.evaluate", new { contextId = _contextId, returnByValue = true, expression = "(function(){var s=window.__afterlineChatObserver;var ack=null;if(s){if(s.stop)ack=s.stop();s.chatObserver&&s.chatObserver.disconnect();s.rootObserver&&s.rootObserver.disconnect();if(s.frame)cancelAnimationFrame(s.frame);if(s.messageHandler)window.removeEventListener('message',s.messageHandler,true);delete window.__afterlineChatObserver;}return ack;})()" }, timeout.Token);
            if (!result.TryGetProperty("result", out var remote) || !remote.TryGetProperty("value", out var value) ||
                value.ValueKind!=JsonValueKind.Object || !value.TryGetProperty("StreamId",out var stream) || !value.TryGetProperty("Sequence",out var frontier))
                throw new IOException("Observer flush acknowledgement was missing.");
            lock(_admissionGate)
                if(stream.GetString()!=_streamId || frontier.GetInt64()!=_streamSequence || _streamGap)
                    throw new IOException("Observer flush frontier did not match the accepted stream.");
            CutoffStatus="Browser flush confirmed";
            if(_lagMode is not null)Interlocked.Increment(ref AfterlineLagDiagnostics.CleanupConfirmed);
        }
        catch { _cutoffUnconfirmed=true;CutoffStatus="Browser cutoff unconfirmed";if(_lagMode is not null)Interlocked.Increment(ref AfterlineLagDiagnostics.CleanupUnconfirmed); }
    }

    public async Task<IReadOnlyList<CapturedChatLine>> ReadVisibleLinesAsync(CancellationToken cancellationToken)
    {
        await EnsureConnectedAsync(cancellationToken);
        await RefreshServerInfoAsync(cancellationToken);

        // A readable chat frame is sufficient for capture. Missing identity
        // is routed into a separate Unassigned segment by the coordinator.

        try
        {
            string? json = await EvaluateChatExpressionAsync(
                ReadChatExpression,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(json))
            {
                CapturedChatLine[] lines = JsonSerializer.Deserialize<CapturedChatLine[]>(json)
                    ?? Array.Empty<CapturedChatLine>();
                lines = await StabilizeNewChatRowsAsync(lines, cancellationToken);
                _exactColorFallbackLogged = false;
                return lines
                    .Where(line => !string.IsNullOrWhiteSpace(line.Text))
                    .Select(NormalizeCapturedLine)
                    .ToArray();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!_exactColorFallbackLogged)
            {
                _exactColorFallbackLogged = true;
                DiagnosticLogger.Error(
                    "FiveM exact-color extraction failed; falling back to plain chat capture.",
                    ex);
            }
        }

        string? legacyJson = await EvaluateChatExpressionAsync(
            LegacyReadChatExpression,
            cancellationToken);
        string[] legacyLines = string.IsNullOrWhiteSpace(legacyJson)
            ? Array.Empty<string>()
            : JsonSerializer.Deserialize<string[]>(legacyJson) ?? Array.Empty<string>();
        return legacyLines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => new CapturedChatLine(line.Trim()))
            .ToArray();
    }

    internal async Task<ObservedChatSnapshot?> WaitForVisibleLinesChangedAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var accepted=TakeAccepted();
        if(accepted is not null)return accepted;
        if(IntakeSealed)return null;
        await EnsureConnectedAsync(cancellationToken);
        await RefreshServerInfoAsync(cancellationToken);
        if(!_eventCaptureAvailable){var flushed=TakeAccepted();if(flushed is not null)return flushed;await Task.Delay(100,cancellationToken);return null;}

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            ObservedChatSnapshot snapshot = await _observedSnapshots.Reader.ReadAsync(linked.Token);
            Dequeued(snapshot);
            return snapshot;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<CapturedChatLine[]> StabilizeNewChatRowsAsync(
        CapturedChatLine[] initial,
        CancellationToken cancellationToken)
    {
        CapturedChatLine[] current = initial;
        string[] text = current.Select(line => line.Text ?? string.Empty).ToArray();
        bool visibleTextChanged = !_lastExactVisibleText.SequenceEqual(text, StringComparer.Ordinal);

        if (visibleTextChanged && ContainsFlattenedLeadingAction(current))
        {
            // Prioritize the first observed row for timestamp fidelity. Only a
            // visibly flattened action is worth a short color-stabilization
            // retry; ordinary new chat no longer waits for style passes.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
                string? retryJson = await EvaluateChatExpressionAsync(
                    ReadChatExpression,
                    cancellationToken);
                if (string.IsNullOrWhiteSpace(retryJson)) break;

                CapturedChatLine[] retry = JsonSerializer.Deserialize<CapturedChatLine[]>(retryJson)
                    ?? Array.Empty<CapturedChatLine>();
                if (retry.Length == 0) break;

                current = retry;
                text = current.Select(line => line.Text ?? string.Empty).ToArray();
                if (!ContainsFlattenedLeadingAction(current))
                    break;
            }
        }

        _lastExactVisibleText = text;
        return current;
    }

    internal static bool ContainsFlattenedLeadingAction(IEnumerable<CapturedChatLine> lines)
    {
        foreach (CapturedChatLine line in lines)
        {
            string text = line.Text ?? string.Empty;
            int bodyStart = 0;
            if (text.Length > 10 && text[0] == '[')
            {
                int closing = text.IndexOf(']');
                if (closing >= 0)
                {
                    bodyStart = closing + 1;
                    while (bodyStart < text.Length && char.IsWhiteSpace(text[bodyStart]))
                        bodyStart++;
                }
            }

            if (bodyStart >= text.Length || text[bodyStart] != '*') continue;
            IReadOnlyList<ChatColorRun> runs = ChatColorData.SliceRuns(
                text,
                line.ColorRuns,
                bodyStart,
                text.Length - bodyStart);
            if (runs.Count == 0 || !ChatColorData.HasCompleteCoverage(text[bodyStart..], runs))
                continue;

            if (runs.All(run =>
                    run.Alpha >= 128 &&
                    run.Red >= 135 &&
                    run.Blue >= 145 &&
                    run.Red - run.Green >= 15 &&
                    run.Blue - run.Green >= 20))
                return true;
        }

        return false;
    }

    private static CapturedChatLine NormalizeCapturedLine(CapturedChatLine line)
    {
        string source = line.Text ?? string.Empty;
        string text = source.Trim();
        int start = source.IndexOf(text, StringComparison.Ordinal);
        IReadOnlyList<ChatColorRun> runs = ChatColorData.SliceRuns(
            source,
            line.ColorRuns,
            Math.Max(0, start),
            text.Length);
        return new CapturedChatLine(text, runs);
    }

    private async Task<string?> EvaluateChatExpressionAsync(
        string expression,
        CancellationToken cancellationToken)
    {
        JsonElement result = await RequestAsync("Runtime.evaluate", new
        {
            expression,
            contextId = _contextId,
            returnByValue = true
        }, cancellationToken);

        if (!result.TryGetProperty("result", out JsonElement runtimeResult) ||
            !runtimeResult.TryGetProperty("value", out JsonElement valueElement))
            return null;

        return valueElement.GetString();
    }

    public async Task ResetAsync()
    {
        await RemoveObserverAsync();
        CancellationTokenSource? connectionCts = Interlocked.Exchange(ref _connectionCts, null);
        Task? receivePump = Interlocked.Exchange(ref _receivePump, null);
        ClientWebSocket? socket = Interlocked.Exchange(ref _socket, null);
        connectionCts?.Cancel();
        if (socket is not null)
        {
            try
            {
                // This is a recovery path. A graceful close can itself wait on
                // the unresponsive DevTools endpoint that prompted the reset.
                socket.Abort();
            }
            catch { }
            finally
            {
                socket.Dispose();
            }
        }

        if (receivePump is not null)
        {
            try { await receivePump; }
            catch { }
        }
        connectionCts?.Dispose();

        var resetException = new IOException("FiveM DevTools connection was reset.");
        foreach ((int id, TaskCompletionSource<JsonElement> completion) in _pendingRequests)
        {
            if (_pendingRequests.TryRemove(id, out _))
                completion.TrySetException(resetException);
        }
        // Accepted work survives transport reset and is drained by its owner.

        lock(_admissionGate){_streamId="";_streamSequence=0;_streamGap=false;}
        _contextId = 0;
        _requestId = 0;
        _currentServer = ServerSessionInfo.Unknown;
        _lastResolutionAddress = null;
        _lastResolutionAttemptUtc = DateTime.MinValue;
        _lastTimeZoneResolutionAddress = null;
        _lastTimeZoneResolutionAttemptUtc = DateTime.MinValue;
        _lastExactVisibleText = Array.Empty<string>();
        _eventCaptureAvailable = false;
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_socket?.State == WebSocketState.Open && _contextId != 0) return;

        await _connectionGate.WaitAsync(cancellationToken);
        try
        {
            if (_socket?.State == WebSocketState.Open && _contextId != 0) return;
            await EnsureConnectedCoreAsync(cancellationToken);
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    private async Task EnsureConnectedCoreAsync(CancellationToken cancellationToken)
    {
        if(_quiescing)throw new IOException("Chat intake is stopping.");
        await ResetAsync();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(2));

        string targetJson = await _http.GetStringAsync(_lagTargets ?? TargetsUri, linked.Token);
        using JsonDocument targets = JsonDocument.Parse(targetJson);

        string? debuggerUrl = null;
        int rootTargetCount = 0;
        foreach (JsonElement target in targets.RootElement.EnumerateArray())
        {
            if (!target.TryGetProperty("url", out JsonElement url) ||
                !string.Equals(url.GetString(), RootUiUrl, StringComparison.OrdinalIgnoreCase))
                continue;

            rootTargetCount++;
            if (string.IsNullOrWhiteSpace(debuggerUrl) &&
                target.TryGetProperty("webSocketDebuggerUrl", out JsonElement ws))
                debuggerUrl = ws.GetString();
        }

        if (string.IsNullOrWhiteSpace(debuggerUrl))
        {
            LogChangedTargetDiagnostic(targets.RootElement);
            throw new IOException("FiveM root NUI target is not available yet.");
        }

        _lastTargetDiagnosticSignature = null;
        if (rootTargetCount > 1)
        {
            if (!_multipleRootTargetsLogged)
            {
                DiagnosticLogger.Warn(
                    $"FiveM exposed {rootTargetCount} root NUI targets; Afterline selected the first debugger-capable entry.");
                _multipleRootTargetsLogged = true;
            }
        }
        else
        {
            _multipleRootTargetsLogged = false;
        }

        Uri socketUri = new(debuggerUrl);
        if (!IsLoopback(socketUri))
            throw new IOException("Refusing a non-local FiveM DevTools WebSocket endpoint.");

        var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        await socket.ConnectAsync(socketUri, linked.Token);
        _socket = socket;
        var connectionCts = new CancellationTokenSource();
        _connectionCts = connectionCts;
        _receivePump = Task.Run(() => ReceivePumpAsync(socket, connectionCts.Token));

        JsonElement frameTree = await RequestAsync("Page.getFrameTree", new { }, linked.Token);
        string? frameId = FindClientFrameId(frameTree);
        if (string.IsNullOrWhiteSpace(frameId))
        {
            LogChangedFrameDiagnostic(frameTree);
            throw new IOException("FiveM client chat frame is not available yet.");
        }
        _lastFrameDiagnosticSignature = null;

        JsonElement isolatedWorld = await RequestAsync("Page.createIsolatedWorld", new
        {
            frameId,
            worldName = "afterline-reader",
            grantUniveralAccess = false
        }, linked.Token);

        if (!isolatedWorld.TryGetProperty("executionContextId", out JsonElement context))
            throw new IOException("FiveM chat execution context is unavailable.");

        _contextId = context.GetInt32();

        if (_lagMode is not null && !_lagMode.Observe) return;

        try
        {
            await RequestAsync("Runtime.enable", new { }, linked.Token);
            await RequestAsync("Runtime.addBinding", new
            {
                name = ChatChangedBinding,
                executionContextId = _contextId
            }, linked.Token);

            Interlocked.Increment(ref _readerGeneration);
            lock(_admissionGate){_streamId=Guid.NewGuid().ToString("N");_streamSequence=0;_streamGap=false;}
            // The install request can partially succeed even if its reply is lost.
            // Both production and diagnostic resets must attempt remote cleanup.
            Interlocked.Exchange(ref _observerMayBeInstalled,1);
            JsonElement observer = await RequestAsync("Runtime.evaluate", new
            {
                expression = InstallChatObserverExpression.Replace("__AFTERLINE_STREAM__",_streamId,StringComparison.Ordinal),
                contextId = _contextId,
                returnByValue = true
            }, linked.Token);
            _eventCaptureAvailable =
                observer.TryGetProperty("result", out JsonElement observerResult) &&
                observerResult.TryGetProperty("value", out JsonElement observerValue) &&
                observerValue.ValueKind == JsonValueKind.True;
            if (!_eventCaptureAvailable)
                throw new IOException("FiveM chat observer could not be installed.");

            _observerFallbackLogged = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _eventCaptureAvailable = false;
            await RemoveObserverAsync();
            if (_lagMode is not null && !_lagMode.ProductionPath) throw;
            if (!_observerFallbackLogged)
            {
                _observerFallbackLogged = true;
                DiagnosticLogger.Warn(
                    $"Immediate FiveM chat events are unavailable; using rapid reconciliation capture. {ex.Message}");
            }
        }
    }

    private async Task RefreshServerInfoAsync(CancellationToken cancellationToken)
    {
        if(_lagMode?.ServerRefresh!=true){await RefreshServerInfoCoreAsync(cancellationToken);return;}
        Interlocked.Increment(ref AfterlineLagDiagnostics.ServerRefreshCalls);
        long started=Stopwatch.GetTimestamp();
        try{await RefreshServerInfoCoreAsync(cancellationToken);}
        finally{Interlocked.Add(ref AfterlineLagDiagnostics.ServerRefreshTicks,Stopwatch.GetTimestamp()-started);}
    }

    private async Task RefreshServerInfoCoreAsync(CancellationToken cancellationToken)
    {
        ServerHint hint = await ReadServerHintAsync(cancellationToken);
        string? address = NullIfBlank(hint.Address);
        string? name = CleanServerName(NullIfBlank(hint.Name));

        if (string.IsNullOrWhiteSpace(address))
        {
            if(_lagMode?.ServerRefresh==true)Interlocked.Increment(ref AfterlineLagDiagnostics.MissingServerAddress);
            if (!_missingServerHintLogged)
            {
                _missingServerHintLogged = true;
                DiagnosticLogger.Warn(
                    "FiveM chat NUI was reached, but its root page did not expose an active server address. Check automatic capture settings and export this report if the state persists while connected.");
            }
            _currentServer = ServerSessionInfo.Unknown;
            _lastResolutionAddress = null;
            return;
        }

        _missingServerHintLogged = false;

        string normalizedAddress = NormalizeAddress(address);
        if (ServerSessionInfo.IsGenericServerName(name)) name = null;
        if(_lagMode?.ServerRefresh==true && string.IsNullOrWhiteSpace(name))Interlocked.Increment(ref AfterlineLagDiagnostics.MissingServerName);

        if (string.IsNullOrWhiteSpace(name) && _resolvedNames.TryGetValue(normalizedAddress, out string? cachedName))
            name = cachedName;

        bool addressChanged = !string.Equals(
            normalizedAddress,
            _lastResolutionAddress,
            StringComparison.OrdinalIgnoreCase);

        bool shouldResolve = string.IsNullOrWhiteSpace(name) &&
            (addressChanged || DateTime.UtcNow - _lastResolutionAttemptUtc >= TimeSpan.FromSeconds(5));

        if (shouldResolve)
        {
            _lastResolutionAddress = normalizedAddress;
            _lastResolutionAttemptUtc = DateTime.UtcNow;

            string? resolved = await TryResolveServerNameAsync(address, cancellationToken);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                name = resolved;
                _resolvedNames[normalizedAddress] = resolved;
            }
        }
        else if (addressChanged)
        {
            _lastResolutionAddress = normalizedAddress;
        }

        ServerTimeZoneHint timeZone = _resolvedTimeZones.TryGetValue(
            normalizedAddress,
            out ServerTimeZoneHint? cachedTimeZone)
            ? cachedTimeZone ?? ServerTimeZoneHint.Empty
            : ServerTimeZoneHint.Empty;
        bool shouldResolveTimeZone = timeZone == ServerTimeZoneHint.Empty &&
            (!string.Equals(
                 normalizedAddress,
                 _lastTimeZoneResolutionAddress,
                 StringComparison.OrdinalIgnoreCase) ||
             DateTime.UtcNow - _lastTimeZoneResolutionAttemptUtc >= TimeSpan.FromMinutes(15));
        if (shouldResolveTimeZone)
        {
            _lastTimeZoneResolutionAddress = normalizedAddress;
            _lastTimeZoneResolutionAttemptUtc = DateTime.UtcNow;
            ServerTimeZoneHint resolved = await TryResolveServerTimeZoneAsync(
                address,
                cancellationToken);
            if (resolved != ServerTimeZoneHint.Empty)
            {
                timeZone = resolved;
                _resolvedTimeZones[normalizedAddress] = resolved;
            }
        }

        _currentServer = new ServerSessionInfo
        {
            Address = address,
            Name = name,
            TimeZoneIdHint = timeZone.TimeZoneId,
            UtcOffsetMinutesHint = timeZone.UtcOffsetMinutes
        };
    }

    private async Task<ServerTimeZoneHint> TryResolveServerTimeZoneAsync(
        string address,
        CancellationToken cancellationToken)
    {
        if (!TryBuildServerBaseUri(address, out Uri? baseUri))
            return ServerTimeZoneHint.Empty;

        JsonDocument? info = await TryReadJsonAsync(
            new Uri(baseUri, "/info.json"),
            cancellationToken,timeZone:true);
        if (info is null) return ServerTimeZoneHint.Empty;

        using (info)
        {
            IEnumerable<JsonElement> sources = info.RootElement
                .TryGetProperty("vars", out JsonElement vars) && vars.ValueKind == JsonValueKind.Object
                ? new[] { vars, info.RootElement }
                : new[] { info.RootElement };

            foreach (JsonElement source in sources)
            {
                foreach (string property in ServerTimeZoneProperties)
                {
                    string? value = TryGetRawString(source, property);
                    if (ServerTimeService.TryParseServerHint(
                            value,
                            out string? timeZoneId,
                            out int? utcOffsetMinutes))
                        return new ServerTimeZoneHint(timeZoneId, utcOffsetMinutes);
                }
            }
        }

        return ServerTimeZoneHint.Empty;
    }

    private async Task<ServerHint> ReadServerHintAsync(CancellationToken cancellationToken)
    {
        bool measure=_lagMode?.ServerRefresh==true;
        long started=measure?Stopwatch.GetTimestamp():0;
        if(measure)Interlocked.Increment(ref AfterlineLagDiagnostics.RootProbes);
        JsonElement result;
        try
        {
            result = await RequestAsync("Runtime.evaluate", new
            {
                expression = ReadServerStateExpression,
                returnByValue = true
            }, cancellationToken);
        }
        finally{if(measure)Interlocked.Add(ref AfterlineLagDiagnostics.RootProbeTicks,Stopwatch.GetTimestamp()-started);}

        if (!result.TryGetProperty("result", out JsonElement runtimeResult) ||
            !runtimeResult.TryGetProperty("value", out JsonElement valueElement))
            return new ServerHint();

        string? json = valueElement.GetString();
        if (string.IsNullOrWhiteSpace(json)) return new ServerHint();

        try
        {
            return JsonSerializer.Deserialize<ServerHint>(json, ServerHintJsonOptions) ?? new ServerHint();
        }
        catch
        {
            return new ServerHint();
        }
    }

    private async Task<string?> TryResolveServerNameAsync(string address, CancellationToken cancellationToken)
    {
        if (!TryBuildServerBaseUri(address, out Uri? baseUri))
            return null;

        // Project name is usually available from info.json.
        JsonDocument? info = await TryReadJsonAsync(new Uri(baseUri, "/info.json"), cancellationToken);
        if (info is not null)
        {
            using (info)
            {
                if (info.RootElement.TryGetProperty("vars", out JsonElement vars) && vars.ValueKind == JsonValueKind.Object)
                {
                    foreach (string property in ServerVariableNameProperties)
                    {
                        string? parsed = TryGetCleanString(vars, property);
                        if (!string.IsNullOrWhiteSpace(parsed) && !ServerSessionInfo.IsGenericServerName(parsed))
                            return parsed;
                    }
                }

                foreach (string property in ServerRootNameProperties)
                {
                    string? parsed = TryGetCleanString(info.RootElement, property);
                    if (!string.IsNullOrWhiteSpace(parsed) && !ServerSessionInfo.IsGenericServerName(parsed))
                        return parsed;
                }
            }
        }

        // FiveM's dynamic endpoint explicitly exposes sv_hostname and is a useful
        // fallback when info.json does not include a friendly name.
        JsonDocument? dynamic = await TryReadJsonAsync(new Uri(baseUri, "/dynamic.json"), cancellationToken);
        if (dynamic is not null)
        {
            using (dynamic)
            {
                string? parsed = TryGetCleanString(dynamic.RootElement, "hostname");
                if (!string.IsNullOrWhiteSpace(parsed) && !ServerSessionInfo.IsGenericServerName(parsed))
                    return parsed;
            }
        }

        return null;
    }

    private async Task<JsonDocument?> TryReadJsonAsync(Uri uri, CancellationToken cancellationToken,bool timeZone=false)
    {
        bool measure=_lagMode?.ServerRefresh==true;
        long started=measure?Stopwatch.GetTimestamp():0;
        if(measure)
        {
            Interlocked.Increment(ref AfterlineLagDiagnostics.MetadataAttempts);
            if(timeZone)Interlocked.Increment(ref AfterlineLagDiagnostics.TimeZoneHttpAttempts);
            else Interlocked.Increment(ref AfterlineLagDiagnostics.NameHttpAttempts);
        }
        try
        {
            // A mock-target diagnostic must never follow supplied metadata off
            // its own loopback listener. Normal game mode retains its endpoints.
            if(_lagTargets is not null && (!IsLoopback(uri) || uri.Authority!=_lagTargets.Authority))
                throw new InvalidOperationException("Metadata fixture escaped its local origin.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(TimeSpan.FromMilliseconds(1000));
            string json = await _http.GetStringAsync(uri, linked.Token);
            JsonDocument document=JsonDocument.Parse(json);
            if(measure)Interlocked.Increment(ref AfterlineLagDiagnostics.HttpSuccesses);
            return document;
        }
        catch(Exception ex)
        {
            if(measure)
            {
                if(ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                    Interlocked.Increment(ref AfterlineLagDiagnostics.HttpCancelled);
                else if(ex is OperationCanceledException)Interlocked.Increment(ref AfterlineLagDiagnostics.HttpTimeouts);
                else Interlocked.Increment(ref AfterlineLagDiagnostics.HttpFailures);
            }
            return null;
        }
        finally{if(measure)Interlocked.Add(ref AfterlineLagDiagnostics.HttpTicks,Stopwatch.GetTimestamp()-started);}
    }

    private static bool TryBuildServerBaseUri(
        string address,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? baseUri)
    {
        baseUri = null;
        string candidate = address.Trim();

        if (candidate.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
            candidate = candidate[(candidate.IndexOf("://", StringComparison.Ordinal) + 3)..];

        if (!candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            candidate = "http://" + candidate;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            return false;

        baseUri = parsed;
        return true;
    }

    private static string? TryGetCleanString(JsonElement parent, string property)
    {
        if (!parent.TryGetProperty(property, out JsonElement value)) return null;
        if (value.ValueKind != JsonValueKind.String) return null;
        return CleanServerName(NullIfBlank(value.GetString()));
    }

    private static string? TryGetRawString(JsonElement parent, string property)
    {
        if (!parent.TryGetProperty(property, out JsonElement value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => NullIfBlank(value.GetString()),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static string? CleanServerName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var builder = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '^' && i + 1 < value.Length && char.IsDigit(value[i + 1]))
            {
                i++;
                continue;
            }
            builder.Append(value[i]);
        }

        string cleaned = string.Join(" ", builder.ToString()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        if (string.IsNullOrWhiteSpace(cleaned) || ServerSessionInfo.IsGenericServerName(cleaned))
            return null;

        return cleaned.Trim();
    }

    private static string NormalizeAddress(string address)
        => address.Trim().TrimEnd('/').ToLowerInvariant();

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsLoopback(Uri uri)
    {
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(uri.Host, out IPAddress? address) && IPAddress.IsLoopback(address);
    }

    private void LogChangedTargetDiagnostic(JsonElement targets)
    {
        var urls = new List<string>();
        if (targets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement target in targets.EnumerateArray())
            {
                if (urls.Count >= 8) break;
                if (target.TryGetProperty("url", out JsonElement url) &&
                    !string.IsNullOrWhiteSpace(url.GetString()))
                    urls.Add(TruncateDiagnosticValue(url.GetString()!));
            }
        }

        string signature = urls.Count == 0 ? "none" : string.Join(" | ", urls);
        if (string.Equals(signature, _lastTargetDiagnosticSignature, StringComparison.Ordinal)) return;
        _lastTargetDiagnosticSignature = signature;
        DiagnosticLogger.Warn($"FiveM DevTools target check found no root NUI target. Exposed target URLs: {signature}");
    }

    private void LogChangedFrameDiagnostic(JsonElement frameTree)
    {
        var urls = new List<string>();
        CollectFrameUrls(frameTree, urls);
        string signature = urls.Count == 0 ? "none" : string.Join(" | ", urls);
        if (string.Equals(signature, _lastFrameDiagnosticSignature, StringComparison.Ordinal)) return;
        _lastFrameDiagnosticSignature = signature;
        DiagnosticLogger.Warn($"FiveM root NUI was reached without a client chat frame. Exposed frame URLs: {signature}");
    }

    private static void CollectFrameUrls(JsonElement value, ICollection<string> urls)
    {
        if (urls.Count >= 8 || value.ValueKind != JsonValueKind.Object) return;
        if (value.TryGetProperty("frameTree", out JsonElement nestedFrameTree))
            CollectFrameUrls(nestedFrameTree, urls);
        if (value.TryGetProperty("frame", out JsonElement frame) &&
            frame.TryGetProperty("url", out JsonElement url) &&
            !string.IsNullOrWhiteSpace(url.GetString()))
            urls.Add(TruncateDiagnosticValue(url.GetString()!));

        if (!value.TryGetProperty("childFrames", out JsonElement children) ||
            children.ValueKind != JsonValueKind.Array) return;
        foreach (JsonElement child in children.EnumerateArray())
        {
            CollectFrameUrls(child, urls);
            if (urls.Count >= 8) break;
        }
    }

    private static string TruncateDiagnosticValue(string value)
        => value.Length <= 180 ? value : value[..180] + "…";

    private async Task<JsonElement> RequestAsync(string method, object parameters, CancellationToken cancellationToken)
    {
        if (_lagMode is not null) AfterlineLagDiagnostics.CountRequest(method);
        ClientWebSocket? socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open)
            throw new IOException("FiveM DevTools is not connected.");

        int id = Interlocked.Increment(ref _requestId);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pendingRequests.TryAdd(id, completion))
            throw new IOException("FiveM DevTools request identifier collision.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await _sendGate.WaitAsync(linked.Token);
            try
            {
                await socket.SendAsync(
                    payload.AsMemory(),
                    WebSocketMessageType.Text,
                    true,
                    linked.Token);
            }
            finally
            {
                _sendGate.Release();
            }

            JsonElement response = await completion.Task.WaitAsync(linked.Token);

            if (response.TryGetProperty("error", out _))
                throw new IOException($"FiveM DevTools rejected {method}.");

            return response.TryGetProperty("result", out JsonElement result)
                ? result.Clone()
                : EmptyResult;
        }
        finally
        {
            _pendingRequests.TryRemove(id, out _);
        }
    }

    private async Task ReceivePumpAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested &&
                   socket.State == WebSocketState.Open)
            {
                JsonElement message = await ReceiveAsync(socket, cancellationToken);
                if (message.TryGetProperty("id", out JsonElement responseId) &&
                    responseId.TryGetInt32(out int id) &&
                    _pendingRequests.TryRemove(id, out TaskCompletionSource<JsonElement>? completion))
                {
                    completion.TrySetResult(message);
                    continue;
                }

                HandleProtocolEvent(message);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            Exception reason = failure ?? new IOException("FiveM DevTools connection closed.");
            foreach ((int id, TaskCompletionSource<JsonElement> completion) in _pendingRequests)
            {
                if (_pendingRequests.TryRemove(id, out _))
                    completion.TrySetException(reason);
            }

            if (failure is not null)
            {
                try { socket.Abort(); }
                catch { }
            }
        }
    }

    private void HandleProtocolEvent(JsonElement message)
    {
        if (!message.TryGetProperty("method", out JsonElement method) ||
            !string.Equals(method.GetString(), "Runtime.bindingCalled", StringComparison.Ordinal) ||
            !message.TryGetProperty("params", out JsonElement parameters) ||
            !parameters.TryGetProperty("name", out JsonElement name) ||
            !string.Equals(name.GetString(), ChatChangedBinding, StringComparison.Ordinal) ||
            !parameters.TryGetProperty("payload", out JsonElement payloadElement))
        {
            return;
        }

        try
        {
            if (!TryDecodeObserverPayload(
                    payloadElement.GetString() ?? string.Empty,
                    out ObservedChatSnapshot? snapshot) ||
                snapshot is null)
                return;

            using var envelope=JsonDocument.Parse(payloadElement.GetString()??"{}");
            var body=envelope.RootElement;
            if(!body.TryGetProperty("StreamId",out var stream)||!body.TryGetProperty("Sequence",out var sequence))return;
            lock(_admissionGate)
            {
                if(stream.GetString()!=_streamId||sequence.GetInt64()<=_streamSequence){_staleEvents++;return;}
                if(sequence.GetInt64()!=_streamSequence+1)_streamGap=true;
                _streamSequence=sequence.GetInt64();
                Admit(snapshot with {ReaderGeneration=Interlocked.Read(ref _readerGeneration),Server=_currentServer});
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Error("FiveM chat-change event could not be decoded.", ex);
        }
    }

    private static bool TryDecodeObserverPayload(
        string payload,
        out ObservedChatSnapshot? snapshot)
    {
        snapshot = null;
        try
        {
            ObserverEnvelope? envelope = JsonSerializer.Deserialize<ObserverEnvelope>(payload);
            if (envelope is null || string.IsNullOrWhiteSpace(envelope.LinesJson))
                return false;

            CapturedChatLine[] lines = JsonSerializer.Deserialize<CapturedChatLine[]>(
                envelope.LinesJson) ?? Array.Empty<CapturedChatLine>();
            DateTimeOffset observedAt = envelope.ObservedAtUnixMilliseconds > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(envelope.ObservedAtUnixMilliseconds)
                : DateTimeOffset.UtcNow;
            CapturedChatLine[] added = string.IsNullOrWhiteSpace(envelope.AddedLinesJson)
                ? Array.Empty<CapturedChatLine>()
                : JsonSerializer.Deserialize<CapturedChatLine[]>(envelope.AddedLinesJson)
                    ?? Array.Empty<CapturedChatLine>();
            snapshot = new ObservedChatSnapshot(
                lines,
                observedAt,
                added,
                envelope.IsBaseline,
                0,
                envelope.IsChatSurfaceUnavailable);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static void RunEventCaptureSmokeTest()
    {
        var line = new CapturedChatLine(
            "[15:27:41] (( test ))",
            new[] { new ChatColorRun(0, 23, 220, 30, 40) });
        const long observedMilliseconds = 1_788_797_261_250;
        string payload = JsonSerializer.Serialize(new ObserverEnvelope
        {
            ObservedAtUnixMilliseconds = observedMilliseconds,
            LinesJson = JsonSerializer.Serialize(new[] { line }),
            AddedLinesJson = JsonSerializer.Serialize(new[] { line })
        });

        if (!TryDecodeObserverPayload(payload, out ObservedChatSnapshot? snapshot) ||
            snapshot is null ||
            snapshot.ObservedAtUtc != DateTimeOffset.FromUnixTimeMilliseconds(observedMilliseconds) ||
            snapshot.Lines.Count != 1 ||
            snapshot.AddedLines?.Count != 1 ||
            snapshot.Lines[0].Text != line.Text ||
            snapshot.AddedLines[0].Text != line.Text ||
            snapshot.Lines[0].ColorRuns.Count != 1)
        {
            throw new InvalidOperationException("Immediate FiveM chat event decoding failed.");
        }

        string livePayload=JsonSerializer.Serialize(new{LinesJson=Array.Empty<CapturedChatLine>(),AddedLinesJson=JsonSerializer.Serialize(new[]{line,line}),ObservedAtUnixMilliseconds=observedMilliseconds});
        if(!TryDecodeObserverPayload(livePayload,out var live)||live is null||live.Lines.Count!=0||live.AddedLines?.Count!=2||live.AddedLines[1].ColorRuns.Count!=1)
            throw new InvalidOperationException("Live empty-array batched observer decoding failed.");

        string baselinePayload = JsonSerializer.Serialize(new ObserverEnvelope
        {
            ObservedAtUnixMilliseconds = observedMilliseconds,
            LinesJson = JsonSerializer.Serialize(new[] { line }),
            IsBaseline = true
        });
        if (!TryDecodeObserverPayload(baselinePayload, out ObservedChatSnapshot? baseline) ||
            baseline is null ||
            !baseline.IsBaseline ||
            baseline.AddedLines is not { Count: 0 })
        {
            throw new InvalidOperationException(
                "FiveM chat baseline was not kept separate from appended events.");
        }

        string unavailablePayload = JsonSerializer.Serialize(new ObserverEnvelope
        {
            ObservedAtUnixMilliseconds = observedMilliseconds,
            LinesJson = "[]",
            IsChatSurfaceUnavailable = true
        });
        if (!TryDecodeObserverPayload(unavailablePayload, out ObservedChatSnapshot? unavailable) ||
            unavailable is null ||
            !unavailable.IsChatSurfaceUnavailable)
        {
            throw new InvalidOperationException(
                "FiveM chat surface loss was not surfaced to the capture coordinator.");
        }

        string[] requiredObserverFeatures =
        {
            "new MutationObserver",
            "requestAnimationFrame",
            "ObservedAtUnixMilliseconds:Date.now()",
            "getComputedStyle(node,'::before')",
            "state.knownRows=new WeakSet()",
            "function readAddedRow(row)",
            "window.__afterlineReadChatRow=readRow",
            "state.isBaseline&&state.pendingRows.length===0",
            "var lines=baseline?",
            "AddedLinesJson:JSON.stringify(added)",
            "IsBaseline:baseline",
            "IsChatSurfaceUnavailable:true",
            ChatChangedBinding,
            "function schedule(){if(!state.frame)state.frame=requestAnimationFrame(emit);}"
        };
        if (requiredObserverFeatures.Any(feature =>
                !InstallChatObserverExpression.Contains(feature, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Immediate FiveM chat observer is incomplete.");
        }

        if (InstallChatObserverExpression.Contains("quietDelay", StringComparison.Ordinal) ||
            InstallChatObserverExpression.Contains("window.addEventListener('message'", StringComparison.Ordinal) ||
            InstallChatObserverExpression.Contains("rows.indexOf(row)", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Immediate FiveM chat observer still batches or reacts to unrelated window messages.");
        }
    }

    private async Task<JsonElement> ReceiveAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        ValueWebSocketReceiveResult first = await socket.ReceiveAsync(
            _receiveBuffer.AsMemory(),
            cancellationToken);
        if (first.MessageType == WebSocketMessageType.Close)
            throw new IOException("FiveM DevTools connection closed.");

        if (first.EndOfMessage)
        {
            using JsonDocument document = JsonDocument.Parse(
                _receiveBuffer.AsMemory(0, first.Count));
            return document.RootElement.Clone();
        }

        using var stream = new MemoryStream(Math.Max(16 * 1024, first.Count * 2));
        stream.Write(_receiveBuffer, 0, first.Count);

        while (true)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(
                _receiveBuffer.AsMemory(),
                cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new IOException("FiveM DevTools connection closed.");

            stream.Write(_receiveBuffer, 0, result.Count);
            if (result.EndOfMessage) break;
        }

        using JsonDocument doc = JsonDocument.Parse(
            stream.GetBuffer().AsMemory(0, checked((int)stream.Length)));
        return doc.RootElement.Clone();
    }

    private sealed class ObserverEnvelope
    {
        public long ObservedAtUnixMilliseconds { get; set; }
        [System.Text.Json.Serialization.JsonConverter(typeof(ObserverLinesConverter))]
        public string LinesJson { get; set; } = string.Empty;
        public string AddedLinesJson { get; set; } = string.Empty;
        public bool IsBaseline { get; set; }
        public bool IsChatSurfaceUnavailable { get; set; }
    }

    // Baselines historically carry a JSON string; live data carries an empty
    // array. Accept both protocol shapes without changing any durable format.
    private sealed class ObserverLinesConverter : System.Text.Json.Serialization.JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {
            if(reader.TokenType==JsonTokenType.String)return reader.GetString()??string.Empty;
            if(reader.TokenType!=JsonTokenType.StartArray)throw new JsonException("Observer LinesJson must be a string or array.");
            using var value=JsonDocument.ParseValue(ref reader);return value.RootElement.GetRawText();
        }
        public override void Write(Utf8JsonWriter writer,string value,JsonSerializerOptions options)=>writer.WriteStringValue(value);
    }

    private static JsonElement CreateEmptyResult()
    {
        using JsonDocument document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static string? FindClientFrameId(JsonElement result)
    {
        if (!result.TryGetProperty("frameTree", out JsonElement frameTree)) return null;
        return FindClientFrameIdRecursive(frameTree);
    }

    private static string? FindClientFrameIdRecursive(JsonElement tree)
    {
        if (tree.TryGetProperty("frame", out JsonElement frame) &&
            frame.TryGetProperty("url", out JsonElement url) &&
            url.GetString()?.StartsWith(ClientFramePrefix, StringComparison.OrdinalIgnoreCase) == true &&
            frame.TryGetProperty("id", out JsonElement id))
            return id.GetString();

        if (!tree.TryGetProperty("childFrames", out JsonElement children) || children.ValueKind != JsonValueKind.Array)
            return null;

        foreach (JsonElement child in children.EnumerateArray())
        {
            string? match = FindClientFrameIdRecursive(child);
            if (match is not null) return match;
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        await ResetAsync();
        _connectionGate.Dispose();
        _sendGate.Dispose();
        _http.Dispose();
    }

    private sealed class ServerHint
    {
        public string? Address { get; set; }
        public string? Name { get; set; }
    }

    private sealed record ServerTimeZoneHint(
        string? TimeZoneId,
        int? UtcOffsetMinutes)
    {
        public static ServerTimeZoneHint Empty { get; } = new(null, null);
    }
}
