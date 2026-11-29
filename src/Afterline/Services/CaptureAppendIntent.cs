// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Afterline.Models;

namespace Afterline.Services;

// One prepared append per session checkpoint. Positions and byte fingerprints,
// rather than chat text equality, distinguish a replay from a legitimate repeat.
internal sealed class CaptureAppendIntent
{
    public DateTime SessionStartedAt { get; set; }
    public string EventId { get; set; } = string.Empty;
    public int MessageCount { get; set; }
    public DateTime CapturedAt { get; set; }
    public Target Archive { get; set; } = new();
    public Target? Backup { get; set; }
    public Target? Colors { get; set; }

    internal sealed class Target
    {
        public string Path { get; set; } = string.Empty;
        public long Offset { get; set; }
        public long? CreatedUtcTicks { get; set; }
        public string PrefixHash { get; set; } = string.Empty;
        public string TailHash { get; set; } = string.Empty;
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
    }

    private sealed class Envelope
    {
        public int Version { get; set; } = 1;
        public string Payload { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
    }

    internal static string FilePath(string checkpoint) => checkpoint + ".append.json";
    internal static bool Exists(string checkpoint)
        => File.Exists(FilePath(checkpoint)) || File.Exists(FilePath(checkpoint) + ".tmp");

    internal static async Task<CaptureAppendIntent> PrepareAsync(
        string checkpoint, DateTime sessionStartedAt, string eventId, int count,
        DateTime capturedAt, string archive, string? backup, string line,
        IReadOnlyList<ChatColorRun> colors, CancellationToken cancellationToken, Action<string> report)
    {
        if (Exists(checkpoint)) throw new IOException("A capture append is still awaiting recovery.");
        byte[] bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
        var intent = new CaptureAppendIntent
        {
            SessionStartedAt = sessionStartedAt, EventId = eventId,
            MessageCount = count, CapturedAt = capturedAt,
            Archive = await DescribeAsync(archive, bytes, false, cancellationToken),
            Backup = backup is not null && File.Exists(backup)
                ? await DescribeAsync(backup, bytes, false, cancellationToken) : null
        };
        if (colors.Count > 0)
        {
            try
            {
                string record = JsonSerializer.Serialize(new ChatColorLineRecord { Text = line, ColorRuns = colors.ToList() });
                intent.Colors = await DescribeAsync(ChatColorSidecarService.GetSidecarPath(archive),
                    Encoding.UTF8.GetBytes(record + Environment.NewLine), true, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                report("Chat capture can continue, but optional color metadata is unavailable: " + ex.Message);
            }
        }
        string payload = JsonSerializer.Serialize(intent);
        byte[] envelope = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Envelope
        {
            Payload = payload, Sha256 = Hash(Encoding.UTF8.GetBytes(payload))
        }));
        string path = FilePath(checkpoint), temporary = path + ".tmp";
        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
            FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await stream.WriteAsync(envelope, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        File.Move(temporary, path);
        return intent;
    }

    internal static async Task<CaptureAppendIntent?> LoadAsync(
        string checkpoint, DateTime sessionStartedAt, string archive, string? backup,
        CancellationToken cancellationToken)
    {
        string path = FilePath(checkpoint), temporary = path + ".tmp";
        bool mainExists = File.Exists(path), tempExists = File.Exists(temporary);
        if (!mainExists && !tempExists) return null;
        if (mainExists && tempExists) throw Review("Both prepared and temporary append records exist.");
        CaptureAppendIntent? intent;
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(await File.ReadAllTextAsync(
                mainExists ? path : temporary, cancellationToken));
            if (envelope is null || envelope.Version != 1 ||
                Hash(Encoding.UTF8.GetBytes(envelope.Payload)) != envelope.Sha256)
                throw Review("The capture append record is invalid or unsupported.");
            intent = JsonSerializer.Deserialize<CaptureAppendIntent>(envelope.Payload);
            if (intent is null || intent.SessionStartedAt != sessionStartedAt ||
                string.IsNullOrWhiteSpace(intent.EventId) || intent.MessageCount < 1 ||
                intent.Archive is null || !SamePath(intent.Archive.Path, archive) ||
                (intent.Backup is not null && (backup is null || !SamePath(intent.Backup.Path, backup))) ||
                (intent.Colors is not null && !SamePath(intent.Colors.Path, ChatColorSidecarService.GetSidecarPath(archive))))
                throw Review("The capture append record does not match its session.");
            foreach (Target target in intent.Targets())
                if (target.Offset < 0 || target.Bytes is null || target.Bytes.Length == 0 ||
                    target.PrefixHash is null || target.TailHash is null)
                    throw Review("The capture append boundary is invalid.");
        }
        catch (JsonException ex) { throw Review("The capture append record is damaged.", ex); }
        // A fully written prepare-temp can be promoted: no journal bytes are
        // written until this publication has completed.
        if (!mainExists) File.Move(temporary, path);
        return intent;
    }

    internal IEnumerable<Target> Targets()
    {
        yield return Archive;
        if (Backup is not null) yield return Backup;
        if (Colors is not null) yield return Colors;
    }

    internal static async Task ValidateAsync(Target target, CancellationToken cancellationToken)
    {
        if (!File.Exists(target.Path))
        {
            if (target.CreatedUtcTicks.HasValue || target.Offset != 0)
                throw Review("A prepared capture target is missing.");
            return;
        }
        await using var stream = new FileStream(target.Path, FileMode.Open, FileAccess.Read,
            FileShare.Read, 4096, FileOptions.Asynchronous);
        await ValidateStreamAsync(stream, target, cancellationToken);
    }

    internal static async Task ApplyAsync(Target target, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(target.Path, target.CreatedUtcTicks.HasValue ? FileMode.Open : FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await ValidateStreamAsync(stream, target, cancellationToken);
        int present = checked((int)(stream.Length - target.Offset));
        stream.Position = stream.Length;
        await stream.WriteAsync(target.Bytes.AsMemory(present), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task ValidateStreamAsync(FileStream stream, Target target, CancellationToken ct)
    {
        if (stream.Length < target.Offset || stream.Length - target.Offset > target.Bytes.Length ||
            (target.CreatedUtcTicks.HasValue && File.GetCreationTimeUtc(target.Path).Ticks != target.CreatedUtcTicks))
            throw Review("A capture target's identity or length changed beyond the prepared append.");
        int prefixLength = (int)Math.Min(256, target.Offset);
        int tailLength = (int)Math.Min(4096, target.Offset);
        if (Hash(await ReadAsync(stream, 0, prefixLength, ct)) != target.PrefixHash ||
            Hash(await ReadAsync(stream, target.Offset - tailLength, tailLength, ct)) != target.TailHash)
            throw Review("The capture target no longer matches its prepared boundary.");
        int present = checked((int)(stream.Length - target.Offset));
        byte[] existing = await ReadAsync(stream, target.Offset, present, ct);
        if (!existing.AsSpan().SequenceEqual(target.Bytes.AsSpan(0, present)))
            throw Review("The capture target contains an unexpected append suffix.");
    }

    private static async Task<Target> DescribeAsync(string path, byte[] bytes, bool allowMissing, CancellationToken ct)
    {
        if (allowMissing && !File.Exists(path))
            return new Target { Path = path, Bytes = bytes, PrefixHash = Hash(Array.Empty<byte>()), TailHash = Hash(Array.Empty<byte>()) };
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        long length = stream.Length;
        return new Target
        {
            Path = path, Offset = length, CreatedUtcTicks = File.GetCreationTimeUtc(path).Ticks, Bytes = bytes,
            PrefixHash = Hash(await ReadAsync(stream, 0, (int)Math.Min(256, length), ct)),
            TailHash = Hash(await ReadAsync(stream, Math.Max(0, length - 4096), (int)Math.Min(4096, length), ct))
        };
    }

    private static async Task<byte[]> ReadAsync(FileStream stream, long position, int count, CancellationToken ct)
    {
        stream.Position = position;
        byte[] bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, ct);
        return bytes;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static bool SamePath(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
    private static IOException Review(string message, Exception? inner = null) =>
        new("Capture append recovery requires review; files were retained. " + message, inner);
}
