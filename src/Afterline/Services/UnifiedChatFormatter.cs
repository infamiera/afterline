// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.RegularExpressions;
using System.Windows.Media;
using Afterline.Models;

namespace Afterline.Services;

internal static class UnifiedChatFormatter
{
    private static readonly Regex TimestampPrefix = new(
        @"^\s*(?<timestamp>\[(?:captured )?\d{1,2}:\d{2}:\d{2}\])\s*(?<body>.*)$",
        RegexOptions.Compiled);

    internal static IReadOnlyList<EditorChatLine> FormatLines(
        string input,
        bool showTimestamps,
        IReadOnlyDictionary<int, Color>? lineOverrides = null,
        IReadOnlyDictionary<int, ChatColorLineRecord>? exactColors = null,
        IReadOnlyList<EditorTextColorOverride>? textOverrides = null,
        IReadOnlyList<EditorTextBlurOverride>? blurOverrides = null)
    {
        IReadOnlyList<EditorChatLine> baseLines = EditorChatFormatter.FormatLines(input, showTimestamps, lineOverrides);
        if (baseLines.Count == 0) return baseLines;

        string normalized = (input ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        string[] sourceLines = normalized.Split('\n');
        var result = new List<EditorChatLine>(baseLines.Count);

        foreach (EditorChatLine line in baseLines)
        {
            if (lineOverrides is not null && lineOverrides.ContainsKey(line.SourceIndex))
            {
                result.Add(line);
                continue;
            }

            if (exactColors is not null &&
                exactColors.TryGetValue(line.SourceIndex, out ChatColorLineRecord? exact) &&
                line.SourceIndex >= 0 &&
                line.SourceIndex < sourceLines.Length &&
                TryFormatExactColors(
                    sourceLines[line.SourceIndex],
                    showTimestamps,
                    exact,
                    out IReadOnlyList<EditorChatSegment> exactSegments))
            {
                result.Add(new EditorChatLine(
                    line.SourceIndex,
                    line.PlainText,
                    "Captured / automatic",
                    exactSegments));
                continue;
            }

            IReadOnlyList<EditorChatSegment> recognizedSegments;
            if (ChatColorRefinementsV045.TryFormat(line.PlainText, out IReadOnlyList<EditorChatSegment> refinements))
            {
                recognizedSegments = refinements;
            }
            else if (CharacterStatsChatFormatter.TryFormat(line.PlainText, out IReadOnlyList<EditorChatSegment> statsSegments))
            {
                recognizedSegments = statsSegments;
            }
            else
            {
                result.Add(line);
                continue;
            }

            IReadOnlyList<EditorChatSegment> finalSegments = recognizedSegments;
            if (showTimestamps && line.SourceIndex >= 0 && line.SourceIndex < sourceLines.Length)
            {
                Match timestamp = TimestampPrefix.Match(sourceLines[line.SourceIndex]);
                if (timestamp.Success)
                {
                    var withTimestamp = new List<EditorChatSegment>(recognizedSegments.Count + 1)
                    {
                        new(timestamp.Groups["timestamp"].Value + " ", EditorChatFormatter.MutedTimestamp)
                    };
                    withTimestamp.AddRange(recognizedSegments);
                    finalSegments = withTimestamp;
                }
            }

            string style = finalSegments.Select(segment => segment.Color).Distinct().Skip(1).Any()
                ? "Mixed"
                : "Automatic";
            result.Add(new EditorChatLine(
                line.SourceIndex,
                line.PlainText,
                style,
                ChatTypographyService.ApplySlashItalics(finalSegments)));
        }

        if ((textOverrides is null || textOverrides.Count == 0) &&
            (blurOverrides is null || blurOverrides.Count == 0))
            return result;

        return result.Select(line =>
        {
            string rawLine = line.SourceIndex >= 0 && line.SourceIndex < sourceLines.Length
                ? sourceLines[line.SourceIndex]
                : string.Empty;
            EditorChatLine colored = textOverrides is { Count: > 0 }
                ? ApplyTextColorOverrides(line, rawLine, showTimestamps, textOverrides)
                : line;
            return blurOverrides is { Count: > 0 }
                ? ApplyTextBlurOverrides(colored, rawLine, showTimestamps, blurOverrides)
                : colored;
        }).ToArray();
    }

    private static EditorChatLine ApplyTextColorOverrides(
        EditorChatLine line,
        string rawLine,
        bool showTimestamps,
        IReadOnlyList<EditorTextColorOverride> overrides)
    {
        IReadOnlyList<EditorChatSegment> segments = line.Segments;
        bool changed = false;
        foreach (EditorTextColorOverride value in overrides.Where(value => value.SourceIndex == line.SourceIndex))
        {
            if (!TryMapTextOverrideToVisibleRange(
                    rawLine,
                    showTimestamps,
                    value,
                    out int visibleStart,
                    out int visibleLength))
                continue;

            segments = ApplyColorToSegmentRange(segments, visibleStart, visibleLength, value.Color);
            changed = true;
        }

        return changed
            ? line with { AutoStyle = "Manual text color", Segments = segments }
            : line;
    }

    private static EditorChatLine ApplyTextBlurOverrides(
        EditorChatLine line,
        string rawLine,
        bool showTimestamps,
        IReadOnlyList<EditorTextBlurOverride> overrides)
    {
        IReadOnlyList<EditorChatSegment> segments = line.Segments;
        bool changed = false;
        foreach (EditorTextBlurOverride value in overrides.Where(value => value.SourceIndex == line.SourceIndex))
        {
            if (!TryMapTextOverrideToVisibleRange(
                    rawLine,
                    showTimestamps,
                    value.Start,
                    value.Length,
                    value.Text,
                    out int visibleStart,
                    out int visibleLength))
                continue;

            segments = ApplyBlurToSegmentRange(
                segments,
                visibleStart,
                visibleLength,
                Math.Clamp(value.Radius, 1, 16),
                Math.Clamp(value.OffsetX, -80, 80),
                Math.Clamp(value.OffsetY, -40, 40),
                Math.Clamp(value.ExpandX, -8, 28),
                Math.Clamp(value.ExpandY, -4, 20));
            changed = true;
        }

        return changed
            ? line with { AutoStyle = "Manual text blur", Segments = segments }
            : line;
    }

    private static bool TryMapTextOverrideToVisibleRange(
        string rawLine,
        bool showTimestamps,
        EditorTextColorOverride value,
        out int visibleStart,
        out int visibleLength)
        => TryMapTextOverrideToVisibleRange(
            rawLine,
            showTimestamps,
            value.Start,
            value.Length,
            value.Text,
            out visibleStart,
            out visibleLength);

    private static bool TryMapTextOverrideToVisibleRange(
        string rawLine,
        bool showTimestamps,
        int start,
        int length,
        string text,
        out int visibleStart,
        out int visibleLength)
    {
        visibleStart = 0;
        visibleLength = 0;
        string source = rawLine.TrimEnd();
        int end = start + length;
        if (start < 0 || length <= 0 || end > source.Length ||
            !string.Equals(source.Substring(start, length), text, StringComparison.Ordinal))
            return false;

        Match timestamp = TimestampPrefix.Match(source);
        if (!timestamp.Success)
        {
            visibleStart = start;
            visibleLength = length;
            return true;
        }

        Group timestampGroup = timestamp.Groups["timestamp"];
        Group bodyGroup = timestamp.Groups["body"];
        if (start >= bodyGroup.Index)
        {
            visibleStart = showTimestamps
                ? timestampGroup.Length + 1 + start - bodyGroup.Index
                : start - bodyGroup.Index;
            visibleLength = length;
            return true;
        }

        if (showTimestamps && start >= timestampGroup.Index && end <= timestampGroup.Index + timestampGroup.Length)
        {
            visibleStart = start - timestampGroup.Index;
            visibleLength = length;
            return true;
        }

        return false;
    }

    private static IReadOnlyList<EditorChatSegment> ApplyColorToSegmentRange(
        IReadOnlyList<EditorChatSegment> source,
        int start,
        int length,
        Color color)
    {
        int end = start + length;
        int cursor = 0;
        var result = new List<EditorChatSegment>(source.Count + 4);
        foreach (EditorChatSegment segment in source)
        {
            int segmentStart = cursor;
            int segmentEnd = cursor + segment.Text.Length;
            if (segmentEnd <= start || segmentStart >= end)
            {
                AppendMerged(result, segment);
                cursor = segmentEnd;
                continue;
            }

            int localStart = Math.Max(0, start - segmentStart);
            int localEnd = Math.Min(segment.Text.Length, end - segmentStart);
            if (localStart > 0)
                AppendMerged(result, segment with { Text = segment.Text[..localStart] });
            if (localEnd > localStart)
                AppendMerged(result, segment with
                {
                    Text = segment.Text.Substring(localStart, localEnd - localStart),
                    Color = color
                });
            if (localEnd < segment.Text.Length)
                AppendMerged(result, segment with { Text = segment.Text[localEnd..] });
            cursor = segmentEnd;
        }
        return result;
    }

    private static IReadOnlyList<EditorChatSegment> ApplyBlurToSegmentRange(
        IReadOnlyList<EditorChatSegment> source,
        int start,
        int length,
        double radius,
        double offsetX,
        double offsetY,
        double expandX,
        double expandY)
    {
        int end = start + length;
        int cursor = 0;
        var result = new List<EditorChatSegment>(source.Count + 4);
        foreach (EditorChatSegment segment in source)
        {
            int segmentStart = cursor;
            int segmentEnd = cursor + segment.Text.Length;
            if (segmentEnd <= start || segmentStart >= end)
            {
                AppendMerged(result, segment);
                cursor = segmentEnd;
                continue;
            }

            int localStart = Math.Max(0, start - segmentStart);
            int localEnd = Math.Min(segment.Text.Length, end - segmentStart);
            if (localStart > 0)
                AppendMerged(result, segment with { Text = segment.Text[..localStart] });
            if (localEnd > localStart)
                AppendMerged(result, segment with
                {
                    Text = segment.Text.Substring(localStart, localEnd - localStart),
                    BlurRadius = radius,
                    BlurOffsetX = offsetX,
                    BlurOffsetY = offsetY,
                    BlurExpandX = expandX,
                    BlurExpandY = expandY
                });
            if (localEnd < segment.Text.Length)
                AppendMerged(result, segment with { Text = segment.Text[localEnd..] });
            cursor = segmentEnd;
        }
        return result;
    }

    private static void AppendMerged(List<EditorChatSegment> target, EditorChatSegment segment)
    {
        if (segment.Text.Length == 0) return;
        if (target.Count > 0 &&
            target[^1].Color == segment.Color &&
            target[^1].IsItalic == segment.IsItalic &&
            Math.Abs(target[^1].BlurRadius - segment.BlurRadius) < 0.001 &&
            Math.Abs(target[^1].BlurOffsetX - segment.BlurOffsetX) < 0.001 &&
            Math.Abs(target[^1].BlurOffsetY - segment.BlurOffsetY) < 0.001 &&
            Math.Abs(target[^1].BlurExpandX - segment.BlurExpandX) < 0.001 &&
            Math.Abs(target[^1].BlurExpandY - segment.BlurExpandY) < 0.001)
        {
            target[^1] = target[^1] with { Text = target[^1].Text + segment.Text };
            return;
        }
        target.Add(segment);
    }

    private static bool TryFormatExactColors(
        string rawLine,
        bool showTimestamps,
        ChatColorLineRecord exact,
        out IReadOnlyList<EditorChatSegment> segments)
    {
        segments = Array.Empty<EditorChatSegment>();
        string source = rawLine.TrimEnd();
        if (!string.Equals(source, exact.Text, StringComparison.Ordinal))
            return false;

        int sourceStart = 0;
        string visibleText = source;
        if (!showTimestamps)
        {
            Match timestamp = TimestampPrefix.Match(source);
            if (timestamp.Success)
            {
                sourceStart = timestamp.Groups["body"].Index;
                visibleText = timestamp.Groups["body"].Value;
            }
        }

        IReadOnlyList<ChatColorRun> reliableRuns = ChatColorReliabilityService.ResolveDisplayColors(
            source,
            exact.ColorRuns,
            useAutomaticColors: true);
        IReadOnlyList<ChatColorRun> runs = ChatColorData.SliceRuns(
            source,
            reliableRuns,
            sourceStart,
            visibleText.Length);
        if (runs.Count == 0 || !ChatColorData.HasCompleteCoverage(visibleText, runs))
            return false;

        var formatted = new List<EditorChatSegment>();
        int cursor = 0;
        foreach (ChatColorRun run in runs)
        {
            if (run.Start > cursor)
                formatted.Add(new EditorChatSegment(visibleText[cursor..run.Start], EditorChatFormatter.White));

            formatted.Add(new EditorChatSegment(
                visibleText.Substring(run.Start, run.Length),
                Color.FromArgb(run.Alpha, run.Red, run.Green, run.Blue),
                run.Italic));
            cursor = run.End;
        }

        if (cursor < visibleText.Length)
            formatted.Add(new EditorChatSegment(visibleText[cursor..], EditorChatFormatter.White));

        segments = ChatTypographyService.ApplySlashItalics(formatted);
        return formatted.Count > 0;
    }
}
