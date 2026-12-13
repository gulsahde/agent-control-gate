namespace Gate.Erp;

/// <summary>The message is safe to show to the agent; details belong in the inner exception.</summary>
public sealed class ErpException(string message, Exception? innerException = null)
    : Exception(message, innerException);
