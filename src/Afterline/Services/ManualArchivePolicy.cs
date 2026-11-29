// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
namespace Afterline.Services;

// Frozen organizational context only. It never changes Name/Address/StableKey.
internal sealed class ManualArchivePolicy
{
    private readonly PrivateProfile _owner;
    internal string? Label {get;}
    private ManualArchivePolicy(PrivateProfile owner,string? label){_owner=owner;Label=label;}
    internal static ManualArchivePolicy Create(PrivateProfile owner,string? label)
    {
        if(!owner.OwnsLease)throw new IOException("Owned profile required for archive policy.");
        if(label is not null){ValidateLabel(label);if(owner.StorageVersion!=2)throw new IOException("Manual folders require storage version 2.");}
        return new(owner,label);
    }
    internal void ValidateOwner(string root,string? storedLabel)
    {
        if(!_owner.OwnsLease||!PrivateProfile.Same(root,_owner.ArchiveRoot))throw new IOException("Archive policy owner/root mismatch.");
        if(storedLabel is not null){ValidateLabel(storedLabel);if(_owner.StorageVersion!=2)throw new IOException("Manual state requires a version-2 reader.");}
    }
    internal static void ValidateLabel(string label)
    {
        if(label.Length==0||label!=label.Trim()||label.EndsWith('.')||label.EnumerateRunes().Count()>64||label.Any(c=>char.IsControl(c)||"<>:\"/\\|?*".Contains(c)))throw new IOException("Invalid manual label.");
        try{new UTF8Encoding(false,true).GetByteCount(label);}catch(EncoderFallbackException){throw new IOException("Manual label contains invalid Unicode.");}
        string stem=label.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||Regex.IsMatch(stem,@"^(COM|LPT)[0-9¹²³]$"))throw new IOException("Reserved manual label.");
    }
    // The one log file of a day for every kind of session: <root>\yyyy\MM - MMMM\Chatlog dd-MMMM-yyyy.txt (invariant culture, month spelled out).
    internal static string DailyPath(string root,DateTime date)
    {
        string path=Path.Combine(root,date.ToString("yyyy",CultureInfo.InvariantCulture),date.ToString("MM - MMMM",CultureInfo.InvariantCulture),"Chatlog "+date.ToString("dd-MMMM-yyyy",CultureInfo.InvariantCulture)+".txt");
        PrivateProfile.CheckPath(root,path);return path;
    }
    internal static string PathFor(string root,string label,string key,DateTime date,DateTime started)
    {
        ValidateLabel(label);string id=Models.ServerSessionInfo.UnassignedIdFromKey(key)??throw new IOException("Manual paths require an unknown-run key.");
        string path=Path.Combine(root,date.ToString("yyyy",CultureInfo.InvariantCulture),date.ToString("MM - MMMM",CultureInfo.InvariantCulture),"Manual",label,$"Chatlog [Manual {label} {started.ToString("yyyy-MM-dd HH-mm-ss",CultureInfo.InvariantCulture)} {id}] [{date.ToString("dd-MMMM-yyyy",CultureInfo.InvariantCulture)}].txt");
        if(Path.GetFullPath(path).Length>1024)throw new IOException("Manual archive path exceeds its supported length.");
        PrivateProfile.CheckPath(root,path);return path;
    }
    internal static void ValidateStoredPath(string root,string? label,string key,DateTime date,DateTime started,string actual)
    {
        if(!string.IsNullOrEmpty(actual)&&PrivateProfile.Same(actual,DailyPath(root,date))){PrivateProfile.CheckPath(root,actual);return;}
        if(label is null)
        {
            if(!string.IsNullOrEmpty(actual))
            {var parts=Path.GetRelativePath(root,actual).Split(Path.DirectorySeparatorChar);if(parts.Length>=5&&string.Equals(parts[2],"Manual",StringComparison.OrdinalIgnoreCase))throw new IOException("Manual archive lacks frozen label metadata.");}
            return;
        }
        string expected=PathFor(root,label,key,date,started);
        if(string.IsNullOrEmpty(actual))return;
        PrivateProfile.CheckPath(root,actual);
        if(!PrivateProfile.Same(Path.GetDirectoryName(expected)!,Path.GetDirectoryName(actual)!))throw new IOException("Manual archive folder conflicts with frozen policy.");
        string filename=Path.GetFileName(actual),stem=Path.GetFileNameWithoutExtension(expected);
        if(filename!=Path.GetFileName(expected)&&!Regex.IsMatch(filename,"^"+Regex.Escape(stem)+@" \((?:[2-9]|[1-9][0-9]+)\)\.txt$"))throw new IOException("Manual filename conflicts with frozen policy.");
    }
    internal static void ValidateRaw(PrivateProfile profile, string? label, string key)
    {
        if (label is null) return;
        ValidateLabel(label);
        if (profile.StorageVersion != 2 || Models.ServerSessionInfo.UnassignedIdFromKey(key) is null)
            throw new IOException("Raw manual context requires an owned version-2 unknown session.");
    }
    internal static void ValidateCheckpoint(PrivateProfile profile,JsonElement state)
    {
        var fields=new HashSet<string>(StringComparer.Ordinal);foreach(var field in state.EnumerateObject())if(!fields.Add(field.Name))throw new IOException("Duplicate checkpoint field retained.");
        string? label=state.TryGetProperty("ManualArchiveLabel",out var item)&&item.ValueKind!=JsonValueKind.Null?item.GetString():null;
        if(label is not null&&profile.StorageVersion!=2)throw new IOException("Version-1 profile contains manual-folder state.");
        var started=state.GetProperty("StartedAt").GetDateTime();var date=state.TryGetProperty("ArchiveDate",out var d)?d.GetDateTime():started;
        if(date==default)date=started;
        ValidateStoredPath(profile.ArchiveRoot,label,state.GetProperty("ServerKey").GetString()??"",date,started,state.GetProperty("ArchiveFile").GetString()??"");
    }
}
