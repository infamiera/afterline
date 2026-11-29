// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;
using Afterline.Models;

namespace Afterline.Services;

internal sealed record LeanLogSnapshot(string FilePath, LogReaderLineItem[] Rows, string ServerName,
    int ColoredRows, string ColorStatus);

internal static class LeanLogReaderLoader
{
    internal const int MaxTextBytes=16*1024*1024, MaxColorBytes=32*1024*1024, MaxRows=50000;
    internal static Task<LeanLogSnapshot> LoadAsync(string path,CancellationToken token)
        => Task.Run(()=>Load(path,token),token);

    internal static LeanLogSnapshot Load(string path,CancellationToken token,
        int textLimit=MaxTextBytes,int colorLimit=MaxColorBytes,int rowLimit=MaxRows)
    {
        token.ThrowIfCancellationRequested();
        if(textLimit<=0||textLimit>MaxTextBytes||colorLimit<=0||colorLimit>MaxColorBytes||rowLimit<=0||rowLimit>MaxRows)
            throw new ArgumentOutOfRangeException(nameof(textLimit));
        path=Path.GetFullPath(path);
        if(!string.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a TXT chatlog.");
        DateTime observed=File.GetLastWriteTime(path);
        string[] lines=ReadBounded(path,textLimit,rowLimit,token);
        var records=new List<ChatColorLineRecord>();
        string? note=null;
        string sidecar=ChatColorSidecarService.GetSidecarPath(path);
        if(File.Exists(sidecar))
        {
            try
            {
                foreach(string line in ReadBounded(sidecar,colorLimit,rowLimit,token))
                {
                    token.ThrowIfCancellationRequested();
                    if(string.IsNullOrWhiteSpace(line))continue;
                    var record=ChatColorSidecarService.ParseRecord(line);
                    if(record is null||record.ColorRuns.Count>4096) {note="some metadata unavailable";continue;}
                    records.Add(record);
                }
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                records.Clear();note="metadata unavailable; fallback colors";
            }
        }
        var matches=ChatColorSidecarService.MatchRecords(lines,records,token);
        var rows=new LogReaderLineItem[lines.Length];
        for(int i=0;i<lines.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            string raw=lines[i];
            bool system=string.IsNullOrWhiteSpace(raw)||raw.StartsWith("====================",StringComparison.Ordinal)||raw.StartsWith("[AFTERLINE ",StringComparison.OrdinalIgnoreCase);
            matches.TryGetValue(i,out var colors);
            var entry=system?ChatEntry.System(observed,raw):new ChatEntry(observed,raw,capturedColorRuns:colors?.ColorRuns);
            rows[i]=new LogReaderLineItem(i+1,raw,entry);
        }
        string server=lines.Take(10).FirstOrDefault(line=>line.StartsWith("[SERVER: ",StringComparison.OrdinalIgnoreCase)&&line.EndsWith("]",StringComparison.Ordinal))??"Manually opened log";
        if(server.StartsWith("[SERVER: ",StringComparison.OrdinalIgnoreCase))server=server[9..^1];
        return new(path,rows,server,matches.Count,$"Saved colors: {matches.Count:N0} lines"+(note is null?"":" · "+note));
    }

    // Snapshot the initial byte length; appends after opening require an explicit
    // reopen. Bound actual reads, decoded lines and per-line work, not just metadata.
    private static string[] ReadBounded(string path,int byteLimit,int rowLimit,CancellationToken token)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long remaining=file.Length;
        if(remaining>byteLimit)throw new InvalidDataException("File exceeds this lightweight reader's size limit (TXT 16 MiB; colors 32 MiB). Choose a smaller log.");
        using var bytes=new MemoryStream();
        byte[] buffer=new byte[65536];
        while(remaining>0)
        {
            token.ThrowIfCancellationRequested();
            int count=file.Read(buffer,0,(int)Math.Min(buffer.Length,remaining));
            if(count==0)break;
            bytes.Write(buffer,0,count);remaining-=count;
        }
        bytes.Position=0;
        using var reader=new StreamReader(bytes,Encoding.UTF8,true);
        var lines=new List<string>();
        while(reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if(lines.Count>=rowLimit||line.Length>65536)
                throw new InvalidDataException("File exceeds this lightweight reader's line limit (50,000 rows; 65,536 characters per line). Choose a smaller log.");
            lines.Add(line);
        }
        return lines.ToArray();
    }
}
