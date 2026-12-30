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
                using var document = await JsonDocument.ParseAsync(
                    stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                var root = document.RootElement;
                if (!TryReadMetadata(root, out var metadata) ||
                    !metadata.TryGetProperty("RecordingId", out var idElement) ||
                    !Guid.TryParse(idElement.GetString(), out var recordingId) ||
                    recordingId == Guid.Empty ||
                    recordingId != fileId)
                {
                    continue;
                }

                var summary = root.TryGetProperty("Summary", out var summaryElement)
                    ? summaryElement
                    : default;
                var metrics = root.TryGetProperty("Metrics", out var metricsElement)
                    ? metricsElement
                    : default;
                var mode = root.TryGetProperty("Mode", out var modeElement)
                    ? modeElement.GetString()
                    : null;

                var status = metadata.TryGetProperty("Status", out var statusElement) &&
                    statusElement.ValueKind == JsonValueKind.String &&
                    Enum.TryParse<SwarmRunStatus>(statusElement.GetString(), out var parsedStatus)
                        ? parsedStatus
                        : (SwarmRunStatus?)null;
                var runId = metadata.TryGetProperty("RunId", out var runElement) &&
                    runElement.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(runElement.GetString(), out var parsedRun)
                        ? parsedRun
                        : (Guid?)null;
                var started = metadata.GetProperty("StartedAt").GetDateTimeOffset();
                var completed = metadata.TryGetProperty("CompletedAt", out var completedElement) &&
                    completedElement.ValueKind == JsonValueKind.String
                        ? completedElement.GetDateTimeOffset()
                        : (DateTimeOffset?)null;
                var durationText = metadata.GetProperty("Duration").GetString();
                var duration = TimeSpan.TryParse(durationText, out var parsedDuration)
                    ? parsedDuration
                    : TimeSpan.Zero;
                var objective = mode == nameof(SwarmRecordingMode.IncludeContent) &&
                    root.TryGetProperty("Objective", out var objectiveElement) &&
                    objectiveElement.ValueKind == JsonValueKind.String
                        ? CreatePreview(objectiveElement.GetString())
                        : null;

                result.Add(new(
                    recordingId,
                    runId,
                    status,
                    started,
                    completed,
                    duration,
                    Enum.TryParse<SwarmRecordingMode>(mode, out var parsedMode)
                        ? parsedMode
                        : SwarmRecordingMode.Disabled,
                    summary.ValueKind == JsonValueKind.Object &&
                    summary.TryGetProperty("AgentCount", out var agentCount)
                        ? agentCount.GetInt32()
                        : 0,
                    summary.ValueKind == JsonValueKind.Object &&
                    summary.TryGetProperty("TaskCount", out var taskCount)
                        ? taskCount.GetInt32()
                        : 0,
                    summary.ValueKind == JsonValueKind.Object &&
                    summary.TryGetProperty("CompletedTaskCount", out var completedTasks)
                        ? completedTasks.GetInt32()
                        : 0,
                    summary.ValueKind == JsonValueKind.Object &&
                    summary.TryGetProperty("MessageCount", out var messageCount)
                        ? messageCount.GetInt32()
                        : 0,
                    metrics.ValueKind == JsonValueKind.Object &&
                    metrics.TryGetProperty("TotalTokenCount", out var totalTokens) &&
                    totalTokens.ValueKind == JsonValueKind.Number
                        ? totalTokens.GetInt64()
                        : null,
                    summary.ValueKind == JsonValueKind.Object &&
                    summary.TryGetProperty("ModelCallCount", out var modelCalls) &&
                    modelCalls.ValueKind == JsonValueKind.Number
                        ? modelCalls.GetInt32()
                        : null,
                    fileInfo.Length,
                    objective));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (JsonException)
            {
            }
            catch (InvalidOperationException)
            {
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

    private static string GetDefaultDirectory()
    {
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
