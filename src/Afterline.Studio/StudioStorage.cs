// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;
using Afterline.Models;

namespace Afterline.Studio
{
    internal static class StudioPaths
    {
        private static string? _root;
        internal static string LocalDataRoot => _root ?? throw new InvalidOperationException("Studio storage has not been selected.");
        internal static string EditorDictionaryFile => Path.Combine(LocalDataRoot, "dictionary.lex");
        internal static void Configure(string path)
        {
            if (_root is not null) throw new InvalidOperationException("Studio storage is immutable for this process.");
            _root = Path.GetFullPath(path);
        }
    }

    internal sealed class StudioSettings
    {
        public EditorPreferences Editor { get; set; } = new();
    }

    internal sealed class StudioSettingsStore
    {
        private string FilePath => Path.Combine(StudioPaths.LocalDataRoot, "editor-settings.json");
        internal StudioSettings Load()
        {
            if (!File.Exists(FilePath)) return new();
            var settings = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(FilePath))
                ?? throw new InvalidDataException("Studio settings could not be read.");
            if (settings.Editor is null || settings.Editor.ProjectAutosaveMinutes is not (0 or 1 or 5 or 10 or 15 or 30))
                throw new InvalidDataException("Studio settings contain an unsupported autosave interval.");
            return settings;
        }
        internal void Save(StudioSettings settings)
        {
            Directory.CreateDirectory(StudioPaths.LocalDataRoot);
            string temporary = FilePath + ".writing";
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(true);
            }
            File.Move(temporary, FilePath, true);
        }
    }
}

namespace Afterline.Services
{
    // Studio never opens the capture diagnostics/profile. Errors remain visible
    // in its own UI and the fixture can inspect this bounded list.
    internal static class DiagnosticLogger
    {
        internal static readonly Queue<string> Errors = new();
        internal static void Error(string text, Exception? exception = null)
        {
            lock (Errors) { if (Errors.Count == 32) Errors.Dequeue(); Errors.Enqueue(text + " " + exception?.Message); }
        }
        internal static void Warn(string text) => Error(text);
        internal static void Info(string text) { }
    }
}
