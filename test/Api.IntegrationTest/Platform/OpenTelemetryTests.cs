using System.Diagnostics;
using Bit.Api.IntegrationTest.Factories;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

#nullable enable

namespace Bit.Api.IntegrationTest.Platform;

/// <summary>
/// Test hosts turn off the OpenTelemetry SDK. This test turns it back on for one host, so that a broken
/// OpenTelemetry setup still makes a test fail.
/// </summary>
public class OpenTelemetryTests
{
    [Fact]
    public async Task SdkEnabled_HostStarts_BuildsProvidersAndTracesBitwardenSources()
    {
        await using var factory = new ApiApplicationFactory();
        factory.UpdateConfiguration("OTEL_SDK_DISABLED", "false");

        // Building the providers runs every tracing and metrics setup step, so a broken setup throws here.
        factory.GetService<TracerProvider>();
        factory.GetService<MeterProvider>();

        using var activitySource = new ActivitySource("Bitwarden.IntegrationTest");
        Assert.True(activitySource.HasListeners());
    }
}
