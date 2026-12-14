namespace MESI_Simulator;

/// <summary>Thrown when the simulated system reaches a state MESI does not allow. Always a simulator bug.</summary>
public sealed class ProtocolViolationException(string message) : Exception(message);
