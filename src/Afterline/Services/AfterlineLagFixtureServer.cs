// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
namespace Afterline.Services;
    internal sealed class AfterlineLagFixtureServer:IAsyncDisposable
    {
        private readonly HttpListener _http=new();private readonly CancellationTokenSource _stop=new();private readonly Task _loop;
        private readonly ConcurrentBag<Task> _sockets=new();
        private readonly SemaphoreSlim _fixtureSend=new(1,1);
        private volatile bool _observing;
        private string _stream="";private long _sequence;
        private async Task Send(WebSocket socket,byte[] bytes)
        {
            await _fixtureSend.WaitAsync(_stop.Token);
            try{await socket.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,_stop.Token);}
            finally{_fixtureSend.Release();}
        }
        private object[] Rows(int start,int count)=>Enumerable.Range(start,count).Select(index=>
        {
            string text=index==1?"[12:00:01] Synthetic Afterline":$"[12:00:{index:00}] Synthetic Afterline {index}";
            int split=MixedColors?text.Length/2:text.Length;
            var runs=new List<object>{new{Start=0,Length=split,Red=255,Green=0,Blue=0,Alpha=255,Italic=false}};
            if(MixedColors)runs.Add(new{Start=split,Length=text.Length-split,Red=0,Green=255,Blue=0,Alpha=255,Italic=false});
            return (object)new{Text=text,ColorRuns=runs};
        }).ToArray();
        private async Task Events(WebSocket socket)
        {
            int previous=0;
            try
            {
                while(_observing&&socket.State==WebSocketState.Open&&!_stop.IsCancellationRequested)
                {
                    int count=Volatile.Read(ref ChatRowCount);
                    if(previous==0||count>previous)
                    {
                        bool baseline=previous==0;
                        string payload=JsonSerializer.Serialize(new{StreamId=_stream,Sequence=Interlocked.Increment(ref _sequence),LinesJson=baseline?(object)JsonSerializer.Serialize(Rows(1,count)):Array.Empty<object>(),AddedLinesJson=baseline?"[]":JsonSerializer.Serialize(Rows(previous+1,count-previous)),IsBaseline=baseline,ObservedAtUnixMilliseconds=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()});
                        await Send(socket,JsonSerializer.SerializeToUtf8Bytes(new{method="Runtime.bindingCalled",@params=new{name="afterlineChatChanged",payload}}));
                        previous=count;
                    }
                    await Task.Delay(20,_stop.Token);
                }
            }
            catch(OperationCanceledException){}catch(WebSocketException){}catch(ObjectDisposedException){}
        }
        public ConcurrentQueue<string> Methods=new();
        public ConcurrentQueue<string> MetadataPaths=new();
        internal readonly TaskCompletionSource<bool> MetadataStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string HintName="Fixture Server";
        internal bool MissingAddress,MissingMetadataName,DynamicNameOnly,MetadataTimeout;
        internal string? AddressOverride;
        internal int ChatRowCount = 1;
        internal int FrameFailureBudget;
        internal bool ObserverDisabled,AckMismatch;
        internal int AckDelayMs;
        internal int HintInjectionAt,HintRows,HintCalls,ViewportReads;
        internal bool MixedColors;
        public string TargetsUrl{get;}
        private readonly int _port;
        public AfterlineLagFixtureServer()
        {
            var reserve=new TcpListener(IPAddress.Loopback,0);reserve.Start();_port=((IPEndPoint)reserve.LocalEndpoint).Port;reserve.Stop();
            if(_port==13172)throw new IOException("Fixture port overlaps real DevTools port.");
            _http.Prefixes.Add($"http://127.0.0.1:{_port}/");_http.Start();TargetsUrl=$"http://127.0.0.1:{_port}/json";_loop=ListenAsync();
        }
        private async Task ListenAsync()
        {
            try
            {
                while(!_stop.IsCancellationRequested)
                {
                    var context=await _http.GetContextAsync().WaitAsync(_stop.Token);
                    if(context.Request.IsWebSocketRequest){var ws=await context.AcceptWebSocketAsync(null);_sockets.Add(SocketAsync(ws.WebSocket));}
                    else
                    {
                        _sockets.Add(HttpAsync(context));
                    }
                }
            }
            catch(OperationCanceledException){}catch(HttpListenerException) when(_stop.IsCancellationRequested){}catch(ObjectDisposedException) when(_stop.IsCancellationRequested){}
        }
        private async Task HttpAsync(HttpListenerContext context)
        {
            try
            {
                string path=context.Request.Url!.AbsolutePath;string json;
                if(path=="/json")json=JsonSerializer.Serialize(new[]{new{url="nui://game/ui/root.html",webSocketDebuggerUrl=$"ws://127.0.0.1:{_port}/socket"}});
                else if(path is "/info.json" or "/dynamic.json")
                {
                    MetadataPaths.Enqueue(path);
                    MetadataStarted.TrySetResult(true);
                    if(MetadataTimeout)await Task.Delay(1800,_stop.Token);
                    json=path=="/dynamic.json" ? JsonSerializer.Serialize(new{hostname=MissingMetadataName?"":"Fixture Resolved"}) :
                        JsonSerializer.Serialize(new{vars=new{sv_projectName=MissingMetadataName||DynamicNameOnly?"":"Fixture Resolved",sv_timezone="UTC"}});
                }
                else throw new InvalidOperationException("Unexpected fixture path: "+path);
                var bytes=Encoding.UTF8.GetBytes(json);context.Response.ContentType="application/json";context.Response.ContentLength64=bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);context.Response.Close();
            }
            catch(OperationCanceledException)when(_stop.IsCancellationRequested){}
            catch(HttpListenerException){}
            catch(IOException){}
            catch(ObjectDisposedException){}
        }
        private async Task SocketAsync(WebSocket socket)
        {
            using(socket)
            try
            {
                Task? events=null;
                byte[] buffer=new byte[8192];
                while(!_stop.IsCancellationRequested)
                {
                    using var payload=new MemoryStream();WebSocketReceiveResult frame;
                    do{frame=await socket.ReceiveAsync(new ArraySegment<byte>(buffer),_stop.Token);if(frame.MessageType==WebSocketMessageType.Close)return;payload.Write(buffer,0,frame.Count);}while(!frame.EndOfMessage);
                    using var request=JsonDocument.Parse(payload.ToArray());int id=request.RootElement.GetProperty("id").GetInt32();string method=request.RootElement.GetProperty("method").GetString()!;Methods.Enqueue(method);
                    if(method=="Page.getFrameTree" && Volatile.Read(ref FrameFailureBudget)>0)
                    {
                        Interlocked.Decrement(ref FrameFailureBudget);
                        byte[] failure=JsonSerializer.SerializeToUtf8Bytes(new{id,error=new{code=-32000,message="Synthetic frame failure"}});
                        await Send(socket,failure);
                        continue;
                    }
                    if(method=="Runtime.evaluate"&&request.RootElement.GetProperty("params").GetProperty("expression").GetString()!.Contains("delete window.__afterlineChatObserver")){_observing=false;if(events is not null)await events;if(AckDelayMs>0)await Task.Delay(AckDelayMs,_stop.Token);}
                    if(method=="Runtime.evaluate"&&request.RootElement.GetProperty("params").GetProperty("expression").GetString()!.Contains("nuiHandoverData"))
                    {
                        if(Interlocked.Increment(ref HintCalls)==HintInjectionAt){ChatRowCount=HintRows;await Task.Delay(60,_stop.Token);}
                    }
                    object result=method switch
                    {
                        "Page.getFrameTree"=>new{frameTree=new{frame=new{id="fixture",url="https://cfx-nui-client/web/index.html"}}},
                        "Page.createIsolatedWorld"=>new{executionContextId=17},
                        "Runtime.enable" or "Runtime.addBinding" => new { },
                        "Runtime.evaluate" => Evaluate(request.RootElement.GetProperty("params").GetProperty("expression").GetString()!),
                        _=>throw new InvalidOperationException("Unexpected fixture method: "+method)
                    };
                    byte[] response=JsonSerializer.SerializeToUtf8Bytes(new{id,result});await Send(socket,response);
                    if(method=="Runtime.evaluate")
                    {
                        string expression=request.RootElement.GetProperty("params").GetProperty("expression").GetString()!;
                        if(expression.Contains("new MutationObserver")&&!ObserverDisabled){_observing=true;events=Events(socket);_sockets.Add(events);}
                        else if(expression.Contains("delete window.__afterlineChatObserver"))_observing=false;
                    }
                }
            }
            catch(OperationCanceledException){}catch(WebSocketException){}catch(ObjectDisposedException){}
        }
        private object Evaluate(string expression)
        {
            if(expression.Contains("new MutationObserver")){
                _stream=System.Text.RegularExpressions.Regex.Match(expression,@"streamId:'([a-f0-9]+)'").Groups[1].Value;_sequence=0;
                return new{result=new{value=!ObserverDisabled}};
            }
            if(expression.Contains("delete window.__afterlineChatObserver")){_observing=false;return new{result=new{value=new{StreamId=AckMismatch?"stale-stream":_stream,Sequence=Interlocked.Read(ref _sequence)}}};}
            if(expression.Contains("nuiHandoverData"))return new{result=new{value=JsonSerializer.Serialize(new{address=MissingAddress?"":AddressOverride??$"http://127.0.0.1:{_port}",name=HintName})}};
            Interlocked.Increment(ref ViewportReads);
            const string text="[12:00:01] Synthetic Afterline";
            return new { result = new { value = JsonSerializer.Serialize(Enumerable.Range(1, Volatile.Read(ref ChatRowCount)).Select(index =>
            {
                string row = index == 1 ? text : $"[12:00:{index:00}] Synthetic Afterline {index}";
                int split=MixedColors?row.Length/2:row.Length;
                var runs=new List<object>{new {Start=0,Length=split,Red=255,Green=0,Blue=0,Alpha=255,Italic=false}};
                if(MixedColors)runs.Add(new {Start=split,Length=row.Length-split,Red=0,Green=255,Blue=0,Alpha=255,Italic=false});
                return new { Text = row, ColorRuns = runs };
            })) } };
        }
        public async ValueTask DisposeAsync(){_stop.Cancel();_http.Close();await _loop;await Task.WhenAll(_sockets);_stop.Dispose();}
    }
