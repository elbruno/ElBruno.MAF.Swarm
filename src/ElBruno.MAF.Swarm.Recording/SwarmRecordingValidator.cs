using System.Collections.Immutable;

namespace ElBruno.MAF.Swarm.Recording;

internal static class SwarmRecordingValidator
{
    public static SwarmRecording Validate(SwarmRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        var metadata = recording.Metadata
            ?? throw new SwarmRecordingValidationException("Recording metadata is required.");
        if (metadata.SchemaVersion != 1)
        {
            throw new SwarmRecordingValidationException("The recording schema version is unsupported.");
        }
        if (metadata.RecordingId == Guid.Empty)
        {
            throw new SwarmRecordingValidationException("The recording identifier is invalid.");
        }
        if (metadata.Duration < TimeSpan.Zero)
        {
            throw new SwarmRecordingValidationException("The execution duration is invalid.");
        }

        if (!Enum.IsDefined(recording.Mode))
        {
            throw new SwarmRecordingValidationException("The recording mode is invalid.");
        }
        if (recording.Mode == SwarmRecordingMode.Disabled)
        {
            throw new SwarmRecordingValidationException("Disabled recordings cannot be persisted.");
        }
        if (recording.Mode == SwarmRecordingMode.MetadataOnly)
        {
            if (recording.Objective is not null ||
                recording.FinalOutput is not null ||
                recording.Agents.Any(agent => agent.FinalOutput is not null) ||
                recording.Messages.Any(message => message.Content is not null) ||
                recording.Tasks.Any(task => task.Content is not null) ||
                recording.Events.Any(evt => evt.Output is not null))
            {
                throw new SwarmRecordingValidationException("Metadata-only recordings contain prohibited content.");
            }
        }

        if (recording.Agents.IsDefault ||
            recording.Events.IsDefault ||
            recording.Messages.IsDefault ||
            recording.Tasks.IsDefault)
        {
            throw new SwarmRecordingValidationException("Recording collections are required.");
        }

        var sequence = 0L;
        TimeSpan elapsed = TimeSpan.Zero;
        foreach (var recordedEvent in recording.Events)
        {
            if (recordedEvent.SequenceNumber <= 0 ||
                (sequence != 0 && recordedEvent.SequenceNumber <= sequence))
            {
                throw new SwarmRecordingValidationException("Recording event sequence numbers are invalid.");
            }
            if (recordedEvent.RelativeElapsed < TimeSpan.Zero ||
                recordedEvent.RelativeElapsed < elapsed)
            {
                throw new SwarmRecordingValidationException("Recording event elapsed times are invalid.");
            }

            sequence = recordedEvent.SequenceNumber;
            elapsed = recordedEvent.RelativeElapsed;
        }

        foreach (var agent in recording.Agents)
        {
            if (string.IsNullOrWhiteSpace(agent.Name))
            {
                throw new SwarmRecordingValidationException("A recording agent name is invalid.");
            }
            if (agent.Turns < 0)
            {
                throw new SwarmRecordingValidationException("A recording agent turn count is invalid.");
            }
        }

        foreach (var task in recording.Tasks)
        {
            if (task.Id == Guid.Empty)
            {
                throw new SwarmRecordingValidationException("A recording task identifier is invalid.");
            }
        }

        var lastElapsed = recording.Events.Length == 0
            ? TimeSpan.Zero
            : recording.Events[^1].RelativeElapsed;
        var timeline = metadata.TimelineDuration;
        if (timeline == TimeSpan.Zero)
        {
            timeline = metadata.Duration > lastElapsed ? metadata.Duration : lastElapsed;
        }
        else
        {
            if (timeline < metadata.Duration)
            {
                timeline = metadata.Duration;
            }
            if (timeline < lastElapsed)
            {
                timeline = lastElapsed;
            }
        }

        var normalizedMetadata = metadata with { TimelineDuration = timeline };
        return recording with { Metadata = normalizedMetadata };
    }
}
