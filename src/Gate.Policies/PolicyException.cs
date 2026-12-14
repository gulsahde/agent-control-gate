namespace Gate.Policies;

/// <summary>A policy file is missing or invalid. The gate must not start with it.</summary>
public sealed class PolicyException(string message, Exception? innerException = null)
    : Exception(message, innerException);
