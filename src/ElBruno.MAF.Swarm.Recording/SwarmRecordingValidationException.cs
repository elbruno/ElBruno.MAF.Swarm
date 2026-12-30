namespace ElBruno.MAF.Swarm.Recording;

public sealed class SwarmRecordingValidationException : Exception
{
    public SwarmRecordingValidationException(string message)
        : base(message) { }

    public SwarmRecordingValidationException(string message, Exception innerException)
        : base(message, innerException) { }
}
