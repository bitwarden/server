namespace Bit.AppHost.Configuration;

/// <summary>
/// Settings for the optional Key Connector service from the sibling key-connector repository.
/// </summary>
internal sealed record KeyConnectorSettings
{
    /// <summary>
    /// Path to <c>KeyConnector.csproj</c>, relative to the AppHost directory. The resource is skipped when the
    /// file doesn't exist.
    /// </summary>
    internal required string ProjectPath { get; init; }

    /// <summary>
    /// HTTP port.
    /// </summary>
    internal required int Port { get; init; }
}
