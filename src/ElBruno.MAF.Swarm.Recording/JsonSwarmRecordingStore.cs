using System.Text.Json;

namespace ElBruno.MAF.Swarm.Recording;

public sealed record SwarmRecordingInfo(
    Guid RecordingId,
    Guid? RunId,
    SwarmRunStatus? Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    TimeSpan Duration,
    SwarmRecordingMode Mode,
    int AgentCount,
    int TaskCount,
    int CompletedTaskCount,
    int MessageCount,
    long? TotalTokenCount,
    int? ModelCallCount,
    long FileSize,
    string? ObjectivePreview);

public sealed class JsonSwarmRecordingStore
{
    private readonly string _root;
    public int InvalidRecordingCount { get; private set; }

    public JsonSwarmRecordingStore()
        : this(GetDefaultDirectory()) { }

    public JsonSwarmRecordingStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _root = Path.GetFullPath(directoryPath);
    }

    public string StorageDirectory => _root;

    public async Task SaveAsync(SwarmRecording recording,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);
        recording = recording.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_root);
        var finalPath = Path.Combine(_root, recording.Metadata.RecordingId.ToString("N") + ".json");
        var tempPath = Path.Combine(_root,
            "." + recording.Metadata.RecordingId.ToString("N") + "." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            var json = recording.ToJson();
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var writer = new StreamWriter(stream))
            {
                await writer.WriteAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (File.Exists(finalPath))
            {
                throw new IOException("A recording with the same identifier already exists.");
            }

            File.Move(tempPath, finalPath, overwrite: false);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }
            throw;
        }
    }

    public async Task<SwarmRecording> LoadAsync(Guid recordingId,
        CancellationToken cancellationToken = default)
    {
        if (recordingId == Guid.Empty)
        {
            throw new ArgumentException("The recording identifier is invalid.", nameof(recordingId));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.Combine(_root, recordingId.ToString("N") + ".json");
        if (!IsStrictlyBeneathRoot(path))
        {
            throw new ArgumentException("The recording identifier is invalid.", nameof(recordingId));
        }
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The requested recording was not found.", path);
        }
        if (HasReparsePoint(path))
        {
            throw new IOException("The recording file cannot be accessed through a symbolic link or reparse point.");
        }

        string json;
        await using (var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        using (var reader = new StreamReader(stream))
        {
            json = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new SwarmRecordingValidationException("The recording file is empty.");
        }

        var recording = SwarmRecording.FromJson(json);
        if (recording.Metadata.RecordingId != recordingId)
        {
            throw new SwarmRecordingValidationException("The recording identifier does not match the file.");
        }
        return recording;
    }

    public async Task<IReadOnlyList<SwarmRecordingInfo>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        InvalidRecordingCount = 0;
        if (!Directory.Exists(_root))
        {
            return [];
        }

        var result = new List<SwarmRecordingInfo>();
        foreach (var path in Directory.EnumerateFiles(_root, "*.json", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out var fileId))
            {
                InvalidRecordingCount++;
                continue;
            }
            if (HasReparsePoint(path))
            {
                continue;
            }

            try
            {
                var fileInfo = new FileInfo(path);
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var projection = await JsonSerializer.DeserializeAsync<SwarmRecordingListProjection>(
                    stream,
                    new JsonSerializerOptions
                    {
                        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
                    },
                    cancellationToken).ConfigureAwait(false);
                if (projection?.Metadata is null ||
                    projection.Metadata.SchemaVersion != 1 ||
                    projection.Metadata.RecordingId == Guid.Empty ||
                    projection.Metadata.RecordingId != fileId ||
                    projection.Summary is null)
                {
                    continue;
                }
                var objective = projection.Mode == SwarmRecordingMode.IncludeContent
                    ? CreatePreview(projection.Objective)
                    : null;

                result.Add(new(
                    projection.Metadata.RecordingId,
                    projection.Metadata.RunId,
                    projection.Metadata.Status,
                    projection.Metadata.StartedAt,
                    projection.Metadata.CompletedAt,
                    projection.Metadata.Duration,
                    projection.Mode,
                    projection.Summary.AgentCount,
                    projection.Summary.TaskCount,
                    projection.Summary.CompletedTaskCount,
                    projection.Summary.MessageCount,
                    projection.Metrics?.TotalTokenCount,
                    projection.Summary.ModelCallCount,
                    fileInfo.Length,
                    objective));
            }
            catch (IOException)
            {
                InvalidRecordingCount++;
            }
            catch (UnauthorizedAccessException)
            {
                InvalidRecordingCount++;
            }
            catch (JsonException)
            {
                InvalidRecordingCount++;
            }
            catch (InvalidOperationException)
            {
                InvalidRecordingCount++;
            }
        }

        return result
            .OrderByDescending(item => item.StartedAt)
            .ThenBy(item => item.RecordingId)
            .ToArray();
    }

    public async Task<bool> DeleteAsync(Guid recordingId,
        CancellationToken cancellationToken = default)
    {
        if (recordingId == Guid.Empty)
        {
            throw new ArgumentException("The recording identifier is invalid.", nameof(recordingId));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.Combine(_root, recordingId.ToString("N") + ".json");
        if (!IsStrictlyBeneathRoot(path))
        {
            throw new ArgumentException("The recording identifier is invalid.", nameof(recordingId));
        }
        if (HasReparsePoint(path))
        {
            throw new IOException("The recording file cannot be accessed through a symbolic link or reparse point.");
        }
        if (!File.Exists(path))
        {
            return false;
        }

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(path);
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private bool IsStrictlyBeneathRoot(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(_root);
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasReparsePoint(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    private static bool TryReadMetadata(JsonElement root, out JsonElement metadata)
    {
        metadata = default;
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("Metadata", out metadata);
    }

    private static string? CreatePreview(string? objective)
    {
        if (string.IsNullOrWhiteSpace(objective))
        {
            return null;
        }
        const int limit = 160;
        return objective.Length <= limit ? objective : objective[..limit];
    }

    private sealed record SwarmRecordingListProjection
    {
        public SwarmRecordingMetadata? Metadata { get; init; }
        public SwarmRecordingMode Mode { get; init; }
        public SwarmRecordingSummary? Summary { get; init; }
        public SwarmRecordingMetrics? Metrics { get; init; }
        public string? Objective { get; init; }
    }

    private static string GetDefaultDirectory()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(
            "ELBRUNO_MAF_SWARM_RECORDINGS");
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return Path.GetFullPath(overrideDirectory);
        }
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            throw new InvalidOperationException(
                "The platform-specific local application data directory could not be resolved.");
        }
        return Path.Combine(localAppData, "ElBruno.MAF.Swarm", "Recordings");
    }
}
