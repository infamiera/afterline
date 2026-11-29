// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Afterline.Models;

public enum ChatTimestampSource
{
    VisibleChat,
    ServerObservation,
    Application
}

public sealed class ChatEntry
{
    private static readonly Regex TimestampPrefix = new(
        @"^\[(?<hour>\d{1,2}):(?<minute>\d{2}):(?<second>\d{2})\]\s*",
        RegexOptions.Compiled);

    // Display-only observation labels must not become part of the message body
    // when mapping captured runs. Source timestamps still use TimestampPrefix.
    private static readonly Regex DisplayTimestampPrefix = new(
        @"^\[(?:captured )?\d{1,2}:\d{2}:\d{2}\]\s*",
        RegexOptions.Compiled);

    private static readonly Regex PrivateMessagePrefix = new(
        @"^(?:\(\(\s*PM\s+(?:to|from)\b|/pm\b)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex OocCommandPrefix = new(
        @"^/b(?:\s|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AdminPunishmentNotice = new(
        @"^Admin\s+.+?\s+(?:(?:permanently|temporarily)\s+)?(?:Rockstar\s+)?(?:banned|kicked|jailed|muted|warned)\s+.+?\s+for reason:\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex GameplayNotificationNotice = new(
        @"^(?:You (?:unlocked|locked) the door\. This door will automatically close in \d+ seconds\.?|.+ is now furnishing the property \(build mode\)\. Report any abuse with /report\.?|You have set the action gradients status to (?:ENABLED|DISABLED)\.?)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PosterManagementNotice = new(
        @"^(?:\|-----\s*Posters\s*-----\||\|-+\||\d+:\s*Created at \d{2}/\d{2}/\d{4} \d{2}:\d{2}:\d{2} by .+ \(https?://[^)]+\))$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PropertyInformationNotice = new(
        @"^(?:\[PROPERTY\]\s+.+\s+info:|(?:Property ID|Interior ID|Market Price|Purchase Date|Furniture Worth|Business|Alarm|Security firm|Fire alarm installed|Lock Level|Home EV Charger):\s*.+|Leased by .+\.|Conditioned Property, cannot be sold - Contact LFM\.|https://ucp\.gta\.world/view/property/\d+|Furniture Amount:\s*\d+\s*\|\s*Furniture Worth:\s*\$?.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex OocStatusPrefix = new(
        @"^(?:\[(?:INFO|MAPPING|SUCCESS|ERROR|PM|ANTI-FALL|FRIEND|PAYPHONE|AFK\s+CHECK|CHARACTER\s+KILL)\]\s*:?(?:\s|$)|INFO:\s*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex OocStandaloneStatus = new(
        @"^(?:WARNING:|Weather forecast:|Temperature:|Wind:|Online faction members:|Faction Members (?:Online|On-Duty):|Number:\s*\d|Costs:\s*Initialize Call:|Commands:\s*/payphonecall|⚠+\s*You have\s+\d+\s+pending notification(?:s|\(s\))?\.|⚠+\s*These notifications? are extremely important\b|---\s*(?:Your Notifications|End of Notifications)\s*---|\d{5,}:\s+Your property\b|This is your first weekly payment\.|(?:Chief Executive Officer|Chief Operating Officer|Content Creator)\s+\S+(?:\s+\S+)+(?:\s+\(AFK\))?$|You (?:unlocked|locked) the (?:property door|door lock)\.?|Trucking rank:\s+.+\(\(\d+/\d+\)\)$|Stats for\s+|Wallet:\s*|Health\s*\||Organization:\s*|Business\s+\d+:|Bank Account Routing:|Current job:|Time\s*\||Properties:\s*Owned:|Custom Number:|Monthly remaining|Premium:|World Points:|Panda Points:|Current Time:|Time spent online|Time remaining on vacation:|You can only tackle one person every\s+\d+\s+seconds!?|You were missclicked, your health \(and/or armour\) has been restored\.?|Your vehicle has been teleported to your location\..*|The door is locked\.?|Vehicle has been flipped!?|Vehicle parked\.?|We've placed a blip on your map to help you locate your vehicle\.?|.*:\s*Press Y to browse (?:ammunation|ammunition)\.?|.*:\s*Press Y to open store\.?|.* changed their character and quit this one\.?|Type /ar \[id\] to handle a report or /tr \[id\] to trash a report\.?|\*\s*\(A\)\s+.*|\*\s*You have de-spawned your pet\.?|You have loaded .+ their settings\.?|\[\(\d{1,2}:\d{2}:\d{2}\)\s+id:\s*\d+\s*,\s*by:\s*\(\d+\).*\]:|.*\bhas gone on admin duty\.?|\|\s+\S|={8,})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Brush RoleplayBrush = CreateFrozenBrush(0xC2, 0xA2, 0xDA);
    private static readonly Brush PrivateMessageBrush = CreateFrozenBrush(0xFB, 0xF7, 0x24);
    private static readonly Brush OocBrush = CreateFrozenBrush(0xB8, 0xBE, 0xC7);
    private static readonly Brush WarningBrush = CreateFrozenBrush(0xFF, 0x00, 0x00);
    private static readonly Brush DefaultBrush = CreateFrozenBrush(0xED, 0xF2, 0xF7);

    public static bool ShowTimestamps { get; set; } = true;
    public static bool ColorizeRoleplayLines { get; set; } = true;
    // The main app's Colors toggle off: every line is drawn in the plain default color (session markers stay blue).
    public static bool PlainText { get; set; }
    // The main app shows "[hh:mm:ss]" for every line; the older "[captured hh:mm:ss]" label stays for other callers.
    public static bool ShortCapturedLabel { get; set; }

    public DateTime CapturedAt { get; }
    public string Text { get; }
    public bool IsSystemMessage { get; }
    public ChatTimestampSource TimestampSource { get; }
    // A catch-up snapshot can preserve message order without exposing the
    // original in-game clock for each row. Keep that distinction explicit so
    // a single observation time is never presented as an event time.
    public bool IsEstimatedCaptureTime { get; }
    public Guid? PotentialDuplicateGroupId { get; }
    public bool IsPotentialDuplicate { get; private set; }
    public bool IsPotentialDuplicateReviewClone { get; }
    public IReadOnlyList<ChatColorRun> CapturedColorRuns { get; }

    public string ContentWithoutTimestamp => TimestampPrefix.Replace(Text, string.Empty).TrimStart();

    public bool IsRoleplayLine
    {
        get
        {
            if (IsSystemMessage) return false;
            string content = ContentWithoutTimestamp;
            return content.StartsWith("*", StringComparison.Ordinal) ||
                   content.StartsWith(">", StringComparison.Ordinal);
        }
    }

    public bool IsPrivateMessage
        => !IsSystemMessage && PrivateMessagePrefix.IsMatch(ContentWithoutTimestamp);

    public bool IsInfoLine
    {
        get
        {
            if (IsSystemMessage) return false;
            string content = ContentWithoutTimestamp.TrimStart();
            if (IsSessionBoundary(content)) return false;
            return OocStatusPrefix.IsMatch(content) ||
                   OocStandaloneStatus.IsMatch(content) ||
                   GameplayNotificationNotice.IsMatch(content) ||
                   PosterManagementNotice.IsMatch(content) ||
                   PropertyInformationNotice.IsMatch(content) ||
                   AdminPunishmentNotice.IsMatch(content) ||
                   content.Contains("[Admin Alert]", StringComparison.OrdinalIgnoreCase) ||
                   content.Contains("[Ticket]", StringComparison.OrdinalIgnoreCase) ||
                   content.Contains("[AdmREPORT]", StringComparison.OrdinalIgnoreCase) ||
                   content.Contains(" just toggled the mapping mode ", StringComparison.OrdinalIgnoreCase) ||
                   content.Contains(" triggered a reload of the property", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool IsOocChatLine
    {
        get
        {
            if (IsSystemMessage || IsPrivateMessage) return false;
            string content = ContentWithoutTimestamp.Trim();
            return content.StartsWith("((", StringComparison.Ordinal) ||
                   OocCommandPrefix.IsMatch(content);
        }
    }

    public bool IsOocLine => IsPrivateMessage || IsOocChatLine || IsInfoLine;

    private static bool IsSessionBoundary(string content)
        => content.Contains("[NEW LOGIN]", StringComparison.OrdinalIgnoreCase) ||
           content.Contains("[DISCONNECTED]", StringComparison.OrdinalIgnoreCase) ||
           content.Contains("[DAY ENDED]", StringComparison.OrdinalIgnoreCase) ||
           content.Contains("[DATE ROLLOVER]", StringComparison.OrdinalIgnoreCase) ||
           content.Contains("[LOGOUT]", StringComparison.OrdinalIgnoreCase);

    public string Display
    {
        get
        {
            if (IsSystemMessage) return Text;
            string content = ContentWithoutTimestamp;
            if (!ShowTimestamps) return content;
            return IsEstimatedCaptureTime && !ShortCapturedLabel
                ? $"[captured {CapturedAt:HH:mm:ss}] {content}"
                : $"[{CapturedAt:HH:mm:ss}] {content}";
        }
    }

    public Brush Foreground
    {
        get
        {
            if (PlainText) return DefaultBrush;
            if (IsPrivateMessage) return PrivateMessageBrush;
            if (ChatColorReliabilityService.IsVehicleOoc(ContentWithoutTimestamp))
                return PrivateMessageBrush;
            if (ChatColorReliabilityService.IsFixVehicleWarning(ContentWithoutTimestamp))
                return WarningBrush;
            if (IsOocChatLine) return OocBrush;
            if (ColorizeRoleplayLines && IsRoleplayLine) return RoleplayBrush;
            return DefaultBrush;
        }
    }

    public IReadOnlyList<ChatColorRun> DisplayColorRuns
        => GetColorRunsForText(Display);

    public ChatEntry(
        DateTime capturedAt,
        string text,
        bool isSystemMessage = false,
        IEnumerable<ChatColorRun>? capturedColorRuns = null,
        Guid? potentialDuplicateGroupId = null,
        bool isPotentialDuplicateReviewClone = false,
        bool isEstimatedCaptureTime = false)
    {
        Text = text ?? string.Empty;
        IsSystemMessage = isSystemMessage;
        TimestampSource = isSystemMessage
            ? ChatTimestampSource.Application
            : TimestampPrefix.IsMatch(Text)
                ? ChatTimestampSource.VisibleChat
                : ChatTimestampSource.ServerObservation;
        PotentialDuplicateGroupId = potentialDuplicateGroupId;
        IsPotentialDuplicate = potentialDuplicateGroupId is not null;
        IsPotentialDuplicateReviewClone = isPotentialDuplicateReviewClone;
        IsEstimatedCaptureTime = !isSystemMessage &&
            !TimestampPrefix.IsMatch(Text) &&
            isEstimatedCaptureTime;
        CapturedAt = isSystemMessage ? capturedAt : ResolveTimestamp(capturedAt, Text);
        CapturedColorRuns = isSystemMessage
            ? Array.Empty<ChatColorRun>()
            : ChatColorData.NormalizeRuns(Text, capturedColorRuns);
    }

    public void ClearPotentialDuplicateFlag() => IsPotentialDuplicate = false;

    public static ChatEntry System(DateTime timestamp, string text) => new(timestamp, text, true);

    public IReadOnlyList<ChatColorRun> GetColorRunsForText(string targetText)
    {
        if (IsSystemMessage || CapturedColorRuns.Count == 0 || string.IsNullOrEmpty(targetText))
            return Array.Empty<ChatColorRun>();

        if (string.Equals(Text, targetText, StringComparison.Ordinal))
            return CapturedColorRuns;

        Match sourceTimestamp = TimestampPrefix.Match(Text);
        Match targetTimestamp = DisplayTimestampPrefix.Match(targetText);
        int sourceBodyStart = sourceTimestamp.Success ? sourceTimestamp.Length : 0;
        int targetBodyStart = targetTimestamp.Success ? targetTimestamp.Length : 0;
        string sourceBody = Text[sourceBodyStart..].TrimStart();
        string targetBody = targetText[targetBodyStart..].TrimStart();
        sourceBodyStart = Text.Length - sourceBody.Length;
        targetBodyStart = targetText.Length - targetBody.Length;

        if (!string.Equals(sourceBody, targetBody, StringComparison.Ordinal))
            return Array.Empty<ChatColorRun>();

        var mapped = new List<ChatColorRun>();
        if (sourceBodyStart > 0 && targetBodyStart > 0)
        {
            IReadOnlyList<ChatColorRun> timestampRuns = ChatColorData.SliceRuns(
                Text,
                CapturedColorRuns,
                0,
                sourceBodyStart,
                0);

            if (string.Equals(
                    Text[..sourceBodyStart],
                    targetText[..targetBodyStart],
                    StringComparison.Ordinal))
            {
                mapped.AddRange(timestampRuns);
            }
            else if (timestampRuns.Count > 0)
            {
                ChatColorRun color = timestampRuns[0];
                mapped.Add(color with { Start = 0, Length = targetBodyStart });
            }
        }
        else if (sourceBodyStart == 0 && targetBodyStart > 0)
        {
            mapped.Add(new ChatColorRun(
                0,
                targetBodyStart,
                0xA8,
                0xB2,
                0xBE));
        }

        mapped.AddRange(ChatColorData.SliceRuns(
            Text,
            CapturedColorRuns,
            sourceBodyStart,
            sourceBody.Length,
            targetBodyStart));

        return ChatColorData.NormalizeRuns(targetText, mapped);
    }

    private static DateTime ResolveTimestamp(DateTime observedAt, string text)
    {
        Match match = TimestampPrefix.Match(text);
        if (!match.Success) return observedAt;

        if (!int.TryParse(match.Groups["hour"].Value, out int hour) ||
            !int.TryParse(match.Groups["minute"].Value, out int minute) ||
            !int.TryParse(match.Groups["second"].Value, out int second))
            return observedAt;

        try
        {
            DateTime candidate = observedAt.Date.AddHours(hour).AddMinutes(minute).AddSeconds(second);
            if (candidate > observedAt.AddHours(12)) candidate = candidate.AddDays(-1);
            return candidate;
        }
        catch
        {
            return observedAt;
        }
    }

    private static Brush CreateFrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
