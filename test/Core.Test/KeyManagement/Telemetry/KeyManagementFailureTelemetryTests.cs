using System.Diagnostics;
using System.Diagnostics.Metrics;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Exceptions;
using Bit.Core.KeyManagement.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Bit.Core.Test.KeyManagement.Telemetry;

public class KeyManagementFailureTelemetryTests : IDisposable
{
    private const string Route = "accounts/key-management/rotate-user-account-keys";

    private readonly ServiceProvider _serviceProvider;
    private readonly MetricCollector<long> _failures;
    private readonly FakeLogger<KeyManagementFailureTelemetry> _logger = new();
    private readonly KeyManagementFailureTelemetry _sut;

    public KeyManagementFailureTelemetryTests()
    {
        _serviceProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _serviceProvider.GetRequiredService<IMeterFactory>();
        _failures = new MetricCollector<long>(meterFactory, KeyManagementFailureTelemetry.MeterName,
            KeyManagementFailureTelemetry.FailuresCounterName);
        _sut = new KeyManagementFailureTelemetry(meterFactory, _logger);
    }

    public void Dispose()
    {
        _failures.Dispose();
        _serviceProvider.Dispose();
    }

    [Fact]
    public void Record_WithAccountKeyRotationException_IncrementsFailuresCounter()
    {
        var exception = new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingCipher, "message");

        _sut.Record(exception, Route);

        var measurement = Assert.Single(_failures.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(KeyManagementFailureTelemetry.AccountKeyRotationFlow,
            measurement.Tags[KeyManagementFailureTelemetry.FlowTagName]);
        Assert.Equal(nameof(AccountKeyRotationFailureReason.MissingCipher),
            measurement.Tags[KeyManagementFailureTelemetry.FailureReasonTagName]);
    }

    [Fact]
    public void Record_WithAccountKeyRotationConflictException_IncrementsFailuresCounter()
    {
        var exception = new AccountKeyRotationConflictException(AccountKeyRotationFailureReason.UserKeyNotCurrent,
            "message");

        _sut.Record(exception, Route);

        var measurement = Assert.Single(_failures.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(KeyManagementFailureTelemetry.AccountKeyRotationFlow,
            measurement.Tags[KeyManagementFailureTelemetry.FlowTagName]);
        Assert.Equal(nameof(AccountKeyRotationFailureReason.UserKeyNotCurrent),
            measurement.Tags[KeyManagementFailureTelemetry.FailureReasonTagName]);
    }

    [Fact]
    public void Record_WithAccountKeyRotationException_LogsWarningWithFlowReasonAndRoute()
    {
        var exception = new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingFolder, "message");

        _sut.Record(exception, Route);

        var record = Assert.Single(_logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Same(exception, record.Exception);
        Assert.Equal(KeyManagementFailureTelemetry.AccountKeyRotationFlow, record.GetStructuredStateValue("Flow"));
        Assert.Equal(nameof(AccountKeyRotationFailureReason.MissingFolder),
            record.GetStructuredStateValue("FailureReason"));
        Assert.Equal(Route, record.GetStructuredStateValue("Route"));
    }

    [Fact]
    public void Record_WithAccountKeyRotationDataIntegrityException_IncrementsFailuresCounterWithoutLogging()
    {
        var exception = new AccountKeyRotationDataIntegrityException(
            AccountKeyRotationFailureReason.MissingStoredSignatureKeyPair, "message");

        _sut.Record(exception, Route);

        var measurement = Assert.Single(_failures.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(KeyManagementFailureTelemetry.AccountKeyRotationFlow,
            measurement.Tags[KeyManagementFailureTelemetry.FlowTagName]);
        Assert.Equal(nameof(AccountKeyRotationFailureReason.MissingStoredSignatureKeyPair),
            measurement.Tags[KeyManagementFailureTelemetry.FailureReasonTagName]);
        Assert.Empty(_logger.Collector.GetSnapshot());
    }

    [Fact]
    public void Record_WithAccountKeyRotationExceptionAndCurrentActivity_TagsActivity()
    {
        using var activitySource = new ActivitySource(nameof(KeyManagementFailureTelemetryTests));
        using var listener = CreateListener(activitySource);
        using var activity = activitySource.StartActivity();
        var exception = new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingSend, "message");

        _sut.Record(exception, Route);

        Assert.NotNull(activity);
        Assert.Equal(KeyManagementFailureTelemetry.AccountKeyRotationFlow,
            activity.GetTagItem(KeyManagementFailureTelemetry.FlowActivityTagName));
        Assert.Equal(nameof(AccountKeyRotationFailureReason.MissingSend),
            activity.GetTagItem(KeyManagementFailureTelemetry.FailureReasonActivityTagName));
    }

    [Fact]
    public void Record_WithBadRequestException_RecordsNothing()
    {
        using var activitySource = new ActivitySource(nameof(KeyManagementFailureTelemetryTests));
        using var listener = CreateListener(activitySource);
        using var activity = activitySource.StartActivity();

        _sut.Record(new BadRequestException("message"), Route);

        Assert.Empty(_failures.GetMeasurementSnapshot());
        Assert.Empty(_logger.Collector.GetSnapshot());
        Assert.NotNull(activity);
        Assert.Empty(activity.Tags);
    }

    private static ActivityListener CreateListener(ActivitySource activitySource)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source == activitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
