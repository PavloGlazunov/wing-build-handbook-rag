namespace WingBuildHandbook.Core;

/// <summary>
/// A setting is missing or wrong. The message says what to set, so a UI may show it as it is; any other exception
/// may carry a provider's response body and stays in the log.
/// </summary>
public sealed class AdvisorConfigurationException(string message) : InvalidOperationException(message);
