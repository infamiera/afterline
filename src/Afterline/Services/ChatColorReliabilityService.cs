// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.RegularExpressions;
using System.Windows.Media;
using Afterline.Models;

namespace Afterline.Services;

internal static class ChatColorReliabilityService
{
    private static readonly Regex TimestampPrefix = new(
        @"^\s*\[(?:captured )?\d{1,2}:\d{2}:\d{2}\]\s*", RegexOptions.Compiled);
    private static readonly Regex NeutralLowSpeech = new(
        @"^\s*.+?\s+says\s+\[(?:low|lower)\]:", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex GlobalOoc = new(
        @"^\s*\(\(\s*Global\s+OOC:\s*\(\d+\)\s*[^:]+?:\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex VehicleOoc = new(
        @"^\s*\(\(\s*[^:\r\n()]+\s+\[ID:\s*\d+\]:\s*.+\)\)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FixVehicleWarning = new(
        @"^\s*\(\(\s*ANY MISUSAGE OF /FIXVEH IS BANNABLE\b.*\)\)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static bool IsNeutralLowSpeech(string body) => NeutralLowSpeech.IsMatch(body);
    internal static bool IsGlobalOoc(string body) => GlobalOoc.IsMatch(body);
    internal static bool IsVehicleOoc(string body) => VehicleOoc.IsMatch(body);
    internal static bool IsFixVehicleWarning(string body) => FixVehicleWarning.IsMatch(body);

    internal static Color? WholeLineColor(string text)
    {
        string body = TimestampPrefix.Replace(text, string.Empty);
        return IsVehicleOoc(body) ? EditorChatFormatter.Yellow
            : IsFixVehicleWarning(body) ? EditorChatFormatter.Red : null;
    }

    // Presentation output must never replace raw capture metadata in storage.
    internal static IReadOnlyList<ChatColorRun> ResolveDisplayColors(
        string text, IEnumerable<ChatColorRun>? capturedRuns, bool useAutomaticColors)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<ChatColorRun>();
        IReadOnlyList<ChatColorRun> raw = ChatColorData.NormalizeRuns(text, capturedRuns);
        Color? special = useAutomaticColors ? WholeLineColor(text) : null;
        if (ChatColorData.HasCompleteCoverage(text, raw)) return raw;

        IReadOnlyList<ChatColorRun> fallback;
        if (special is Color color)
        {
            fallback = new[] { new ChatColorRun(0, text.Length, color.R, color.G, color.B) };
            // Keep captured typography while applying the explicit line rule.
            raw = raw.Select(run => run with
            {
                Red = color.R, Green = color.G, Blue = color.B, Alpha = color.A
            }).ToArray();
        }
        else
        {
            fallback = new[] { new ChatColorRun(0, text.Length, 255, 255, 255) };
            if (useAutomaticColors)
            {
                // No exactColors argument means this uses inference only.
                EditorChatLine? line = UnifiedChatFormatter.FormatLines(text, showTimestamps: true).FirstOrDefault();
                if (line is not null && string.Concat(line.Segments.Select(segment => segment.Text)) == text)
                {
                    int offset = 0;
                    fallback = line.Segments.Select(segment =>
                    {
                        var run = new ChatColorRun(offset, segment.Text.Length, segment.Color.R,
                            segment.Color.G, segment.Color.B, segment.Color.A, segment.IsItalic);
                        offset += segment.Text.Length;
                        return run;
                    }).ToArray();
                }
            }
        }

        var resolved = new List<ChatColorRun>();
        int cursor = 0;
        foreach (ChatColorRun run in raw)
        {
            if (run.Start > cursor)
                resolved.AddRange(ChatColorData.SliceRuns(text, fallback, cursor, run.Start - cursor, cursor));
            resolved.Add(run);
            cursor = run.End;
        }
        if (cursor < text.Length)
            resolved.AddRange(ChatColorData.SliceRuns(text, fallback, cursor, text.Length - cursor, cursor));
        return ChatColorData.NormalizeRuns(text, resolved);
    }
}
