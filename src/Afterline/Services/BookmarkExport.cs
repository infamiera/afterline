// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;

namespace Afterline.Services;

// Turns bookmarks into plain text or Markdown for the user to keep or share. Pure text building: nothing here touches the logs.
internal static class BookmarkExport
{
    internal static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (char c in text) { if ("\\`*_[]<>#|".IndexOf(c) >= 0) builder.Append('\\'); builder.Append(c); }
        return builder.ToString();
    }

    // onlyLog null = every log. Returns the file text, or "" when there is nothing to export.
    internal static string Build(LogBookmarks.Book book, string? onlyLog, bool markdown, DateTime nowUtc)
    {
        string? only = onlyLog is null ? null : LogBookmarks.NormalizePath(onlyLog);
        var logs = book.Logs.Where(log => onlyLog is null || string.Equals(log.Path, only, StringComparison.OrdinalIgnoreCase)).ToList();
        if (logs.Count == 0) return "";
        var text = new StringBuilder();
        text.Append(markdown ? "# Afterline bookmarks\n\n" : "Afterline bookmarks\n\n");
        text.Append("Exported ").Append(nowUtc.ToString("yyyy-MM-dd HH:mm")).Append(" UTC\n\n");
        foreach (var log in logs)
        {
            string name = Path.GetFileName(log.Path);
            if (markdown) text.Append("## ").Append(Escape(name)).Append("\n\n").Append("Path: `").Append(log.Path.Replace("`", "'")).Append("`\n\n");
            else text.Append("Log: ").Append(name).Append('\n').Append("Path: ").Append(log.Path).Append('\n');
            foreach (var mark in log.Bookmarks.OrderBy(item => item.Line))
            {
                string snippet = mark.Snippet.Length == 0 ? "(blank line)" : mark.Snippet;
                if (markdown)
                {
                    text.Append("- **Line ").Append(mark.Line).Append("** - ").Append(Escape(snippet)).Append('\n');
                    if (mark.Note.Length > 0) text.Append("  - Note: ").Append(Escape(mark.Note)).Append('\n');
                }
                else
                {
                    text.Append("  Line ").Append(mark.Line).Append(": ").Append(snippet).Append('\n');
                    if (mark.Note.Length > 0) text.Append("    Note: ").Append(mark.Note).Append('\n');
                }
            }
            text.Append('\n');
        }
        return text.ToString();
    }
}
