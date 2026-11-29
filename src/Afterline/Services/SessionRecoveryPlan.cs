// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

internal sealed record SessionRecoveryPlan(
    bool NeedsReview, int SessionStart, IReadOnlyList<string> SessionLines, IReadOnlyList<string> AppendLines)
{
    // Inputs exclude file headers and blank separator rows. Session markers,
    // full timestamps, ordering and repeated occurrences remain significant.
    public static SessionRecoveryPlan Create(IReadOnlyList<string> archive, IReadOnlyList<string> backup)
    {
        static SessionRecoveryPlan Review() => new(true, 0, Array.Empty<string>(), Array.Empty<string>());
        if (backup.Count == 0 || !IsBoundary(backup[0])) return Review();
        if (archive.Count == 0) return new(false, 0, backup.ToArray(), backup.ToArray());

        int start = -1;
        for (int i = 0; i < archive.Count; i++)
        {
            if (!string.Equals(archive[i], backup[0], StringComparison.Ordinal)) continue;
            if (start >= 0) return Review(); // Same-second/reused markers cannot identify a unique scene.
            start = i;
        }
        if (start < 0) return Review();
        int end = start + 1;
        while (end < archive.Count && !IsBoundary(archive[end])) end++;
        string[] scene = archive.Skip(start).Take(end - start).ToArray();
        int common = 0;
        while (common < scene.Length && common < backup.Count &&
            string.Equals(scene[common], backup[common], StringComparison.Ordinal)) common++;
        if (common < Math.Min(scene.Length, backup.Count)) return Review();

        if (scene.Length >= backup.Count)
            return new(false, start, scene, Array.Empty<string>());
        // Never append an older scene's missing rows after a later login.
        if (end != archive.Count) return Review();
        return new(false, start, backup.ToArray(), backup.Skip(common).ToArray());
    }

    private static bool IsBoundary(string line) =>
        line.StartsWith("==================== [NEW LOGIN] - ", StringComparison.Ordinal) ||
        line.StartsWith("==================== [CAPTURE STARTED] - ", StringComparison.Ordinal) ||
        line.StartsWith("==================== [DATE ROLLOVER] - ", StringComparison.Ordinal);
}
