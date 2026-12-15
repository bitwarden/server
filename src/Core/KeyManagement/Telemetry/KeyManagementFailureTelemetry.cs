using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Bit.Core.KeyManagement.Exceptions;
using Microsoft.Extensions.Logging;

namespace Bit.Core.KeyManagement.Telemetry;

public sealed class KeyManagementFailureTelemetry : IKeyManagementFailureTelemetry
{
    // The Bitwarden.Server.Sdk exports meters named "Bitwarden.*".
    public const string MeterName = "Bitwarden.KeyManagement";
    public const string FailuresCounterName = "key_management.failures";
    public const string FlowTagName = "flow";
    public const string FailureReasonTagName = "failure_reason";
    public const string FlowActivityTagName = "bitwarden.key_management.flow";
    public const string FailureReasonActivityTagName = "bitwarden.key_management.failure_reason";
    public const string AccountKeyRotationFlow = "AccountKeyRotation";

    private readonly Counter<long> _failures;
    private readonly ILogger<KeyManagementFailureTelemetry> _logger;

    public KeyManagementFailureTelemetry(IMeterFactory meterFactory, ILogger<KeyManagementFailureTelemetry> logger)
    {
        _failures = meterFactory.Create(MeterName).CreateCounter<long>(
            FailuresCounterName,
            unit: "{failure}",
            description: "Key management requests rejected with a key management exception.");
        _logger = logger;
    }

    public void Record(Exception exception, string? route)
    {
        if (!TryGetFailure(exception, out var flow, out var reason, out var isServerFault))
        {
            return;
        }

        _failures.Add(1,
            new KeyValuePair<string, object?>(FlowTagName, flow),
            new KeyValuePair<string, object?>(FailureReasonTagName, reason));

        // A server fault falls to the exception filter's 500 branch, which already logs it at Error.
        if (!isServerFault)
        {
            _logger.LogWarning(exception, "Key management {Flow} failed with reason {FailureReason} on {Route}",
                flow, reason, route);
        }

        Activity.Current?.SetTag(FlowActivityTagName, flow);
        Activity.Current?.SetTag(FailureReasonActivityTagName, reason);
    }

    private static bool TryGetFailure(Exception exception,
        [NotNullWhen(true)] out string? flow,
        [NotNullWhen(true)] out string? reason,
        out bool isServerFault)
    {
        (flow, reason, isServerFault) = exception switch
        {
            AccountKeyRotationException e => (AccountKeyRotationFlow, e.Reason.ToString(), false),
            AccountKeyRotationConflictException e => (AccountKeyRotationFlow, e.Reason.ToString(), false),
            AccountKeyRotationDataIntegrityException e => (AccountKeyRotationFlow, e.Reason.ToString(), true),
            _ => ((string?)null, (string?)null, false),
        };

        return flow is not null && reason is not null;
    }
}
