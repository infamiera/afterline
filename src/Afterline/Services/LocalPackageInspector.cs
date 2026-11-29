// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Afterline.Services;

public sealed record LocalPackageInfo(string Version,string Candidate,string Comparison);

// Information-only: no extraction, execution, network, profile access or installation.
public static class LocalPackageInspector
{
    private const long MaxZip=256L*1024*1024;
    private const int MaxMetadata=64*1024;
    private static readonly Regex VersionPattern=new(@"^0\.7\.1-local\.[a-z0-9.]+\.(?<date>\d{8})\.(?<build>[1-9]\d{0,5})$",RegexOptions.CultureInvariant);
    private static readonly Regex ReleasePattern=new(@"^0\.7\.1-rc\.(?<build>[1-9]\d{0,5})$",RegexOptions.CultureInvariant);
    private static (bool ReleaseCandidate,DateTime Date,int Build,string Candidate) ParseVersion(string value)
    {
        if(value.Length>160)throw new InvalidDataException("Version is too long.");
        string core=value.Split('+')[0];
        var release=ReleasePattern.Match(core);
        if(release.Success)return (true,DateTime.MinValue,int.Parse(release.Groups["build"].Value,CultureInfo.InvariantCulture),core);
        var match=VersionPattern.Match(core);
        if(!match.Success||!DateTime.TryParseExact(match.Groups["date"].Value,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new InvalidDataException("Unsupported private build version.");
        int build=int.Parse(match.Groups["build"].Value,CultureInfo.InvariantCulture);
        return (false,date,build,$"{date:yyyy-MM-dd}.{build}");
    }
    public static Task<LocalPackageInfo> InspectAsync(string path,string current,CancellationToken token)
        =>Task.Run(()=>Inspect(path,current,token),token);
    private static LocalPackageInfo Inspect(string path,string current,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length<22||file.Length>MaxZip)throw new InvalidDataException("Package size is unsupported.");
        // Bound central-directory allocation before ZipArchive materializes entries.
        byte[] tail=new byte[(int)Math.Min(file.Length,65557)];file.Position=file.Length-tail.Length;file.ReadExactly(tail);
        int end=-1;
        for(int n=tail.Length-22;n>=0;n--)if(BitConverter.ToUInt32(tail,n)==0x06054b50&&n+22+BitConverter.ToUInt16(tail,n+20)==tail.Length){end=n;break;}
        if(end<0||BitConverter.ToUInt16(tail,end+4)!=0||BitConverter.ToUInt16(tail,end+6)!=0)throw new InvalidDataException("Unsupported ZIP directory.");
        int count=BitConverter.ToUInt16(tail,end+10);
        long size=BitConverter.ToUInt32(tail,end+12),offset=BitConverter.ToUInt32(tail,end+16);
        if(count<1||count>2048||BitConverter.ToUInt16(tail,end+8)!=count||size>1024*1024||offset+size>file.Length-tail.Length+end)
            throw new InvalidDataException("ZIP directory exceeds supported limits.");
        file.Position=0;using var zip=new ZipArchive(file,ZipArchiveMode.Read);
        if(zip.Entries.Count!=count)throw new InvalidDataException("ZIP directory is inconsistent.");
        ZipArchiveEntry? identity=null;
        foreach(var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name=entry.FullName.Replace('\\','/');
            if(name.StartsWith('/')||name.Contains(':')||name.Split('/').Any(part=>part==".."))throw new InvalidDataException("Unsupported archive path.");
            if(!string.Equals(name,"BUILD_IDENTITY.json",StringComparison.OrdinalIgnoreCase))continue;
            if(identity is not null||entry.FullName!="BUILD_IDENTITY.json")throw new InvalidDataException("Ambiguous build identity.");
            identity=entry;
        }
        if(identity is null||identity.Length<2||identity.Length>MaxMetadata)throw new InvalidDataException("Missing or oversized build identity.");
        using var input=identity.Open();using var metadata=new MemoryStream();byte[] buffer=new byte[4096];
        int read;while((read=input.Read(buffer,0,buffer.Length))!=0){token.ThrowIfCancellationRequested();if(metadata.Length+read>MaxMetadata)throw new InvalidDataException("Build identity exceeds supported limits.");metadata.Write(buffer,0,read);}
        using var document=JsonDocument.Parse(metadata.ToArray(),new JsonDocumentOptions{MaxDepth=16});var root=document.RootElement;
        string Field(string name)=>root.GetProperty(name).GetString()??throw new InvalidDataException("Missing identity field.");
        // Duplicate fields are ambiguous even when a JSON reader normally accepts them.
        var fields=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in root.EnumerateObject())if(!fields.Add(item.Name))throw new InvalidDataException("Duplicate identity field.");
        string version=Field("Version"),candidate=Field("Candidate");var parsed=ParseVersion(version);
        if(Field("Format")!="Self-contained portable Windows x64"||Field("PrivateLauncher")!=(parsed.ReleaseCandidate?"Afterline.exe":"17-Private-profile.cmd")||!root.GetProperty("NormalStartupBlocked").GetBoolean())
            throw new InvalidDataException("Not a supported private portable package.");
        if(candidate!=parsed.Candidate)throw new InvalidDataException("Candidate and version disagree.");
        string comparison="Current build cannot be compared.";
        try
        {
            var installed=ParseVersion(current);int order=parsed.ReleaseCandidate.CompareTo(installed.ReleaseCandidate);
            if(order==0)order=parsed.Date.CompareTo(installed.Date);if(order==0)order=parsed.Build.CompareTo(installed.Build);
            comparison=order>0?"Newer build selected.":order<0?"Older build selected.":"Same build selected.";
        }
        catch(InvalidDataException){}
        token.ThrowIfCancellationRequested();return new(version,candidate,comparison);
    }
}
