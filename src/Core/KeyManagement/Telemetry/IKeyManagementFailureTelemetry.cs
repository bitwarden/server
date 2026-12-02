namespace Bit.Core.KeyManagement.Telemetry;

/// <summary>
/// Records key management request failures as a metric, a warning log and tags on the current trace.
/// Server faults get no warning log, because the exception filter logs them at Error.
/// </summary>
public interface IKeyManagementFailureTelemetry
{
    /// <summary>
    /// Records <paramref name="exception"/> when it is a key management exception. Does nothing for other exceptions.
    /// </summary>
    /// <param name="exception">The exception that ended the request.</param>
    /// <param name="route">The route template of the request, without parameter values.</param>
    void Record(Exception exception, string? route);
}
