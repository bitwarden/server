using System.Diagnostics.Metrics;
using Bit.Core.Auth.Enums;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Billing.Premium.Services;

public class ReversePremiumTrialEnrollmentTests : IDisposable
{
    private static readonly DateTime _creationDate = new(2027, 1, 1, 8, 30, 0, DateTimeKind.Utc);

    /// <summary>
    /// Replaces the random draw so each test decides which side of the split the account lands on.
    /// </summary>
    private class FixedDrawEnrollment(
        IGlobalSettings globalSettings,
        IFeatureService featureService,
        ReversePremiumTrialEnrollmentMetrics metrics,
        ILogger<ReversePremiumTrialEnrollment> logger,
        int draw) : ReversePremiumTrialEnrollment(globalSettings, featureService, metrics, logger)
    {
        protected override int DrawPercentile() => draw;
    }

    private class CapturingLogger : ILogger<ReversePremiumTrialEnrollment>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private readonly ServiceProvider _serviceProvider;
    private readonly MetricCollector<long> _enrollments;
    private readonly ReversePremiumTrialEnrollmentMetrics _metrics;

    public ReversePremiumTrialEnrollmentTests()
    {
        _serviceProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _serviceProvider.GetRequiredService<IMeterFactory>();
        _enrollments = new MetricCollector<long>(meterFactory, ReversePremiumTrialEnrollmentMetrics.MeterName,
            ReversePremiumTrialEnrollmentMetrics.EnrollmentsCounterName);
        _metrics = new ReversePremiumTrialEnrollmentMetrics(meterFactory);
    }

    public void Dispose()
    {
        _enrollments.Dispose();
        _serviceProvider.Dispose();
    }

    private (ReversePremiumTrialEnrollment Sut, CapturingLogger Logger) CreateSut(
        bool flagEnabled = true, bool selfHosted = false, int? percentage = null, int? draw = 0)
    {
        var globalSettings = Substitute.For<IGlobalSettings>();
        globalSettings.SelfHosted.Returns(selfHosted);

        var featureService = Substitute.For<IFeatureService>();
        featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial).Returns(flagEnabled);
        featureService
            .GetIntVariation(FeatureFlagKeys.PM35254_ReversePremiumTrialPercentage, Arg.Any<int>())
            .Returns(callInfo => percentage ?? callInfo.ArgAt<int>(1));

        var logger = new CapturingLogger();
        ReversePremiumTrialEnrollment sut = draw.HasValue
            ? new FixedDrawEnrollment(globalSettings, featureService, _metrics, logger, draw.Value)
            : new ReversePremiumTrialEnrollment(globalSettings, featureService, _metrics, logger);
        return (sut, logger);
    }

    private static User NewUser(bool emailVerified = true) => new()
    {
        Id = Guid.NewGuid(),
        Email = $"new-user+{Guid.NewGuid()}@example.com",
        EmailVerified = emailVerified,
        CreationDate = _creationDate,
    };

    [Theory]
    [InlineData(RegistrationPath.EmailVerification, RegistrationSource.Standard)]
    [InlineData(RegistrationPath.EmergencyAccessInvite, null)]
    public void Assign_EligiblePath_DrawBelowPercentage_AssignsTrialEndingThirtyDaysAfterCreation(
        RegistrationPath path, RegistrationSource? source)
    {
        var (sut, _) = CreateSut(percentage: 50, draw: 49);
        var user = NewUser();

        sut.Assign(user, path, source);

        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.Equal(_creationDate.AddDays(30), user.ReversePremiumTrialEndDate);
        // The trial is its own access source. It must never set paid personal Premium.
        Assert.False(user.Premium);
        Assert.Null(user.GatewayCustomerId);
        Assert.Null(user.GatewaySubscriptionId);
    }

    [Theory]
    [InlineData(RegistrationPath.EmailVerification, RegistrationSource.Standard)]
    [InlineData(RegistrationPath.EmergencyAccessInvite, null)]
    public void Assign_EligiblePath_DrawAtOrAbovePercentage_AssignsControlWithoutEndDate(
        RegistrationPath path, RegistrationSource? source)
    {
        var (sut, _) = CreateSut(percentage: 50, draw: 50);
        var user = NewUser();

        sut.Assign(user, path, source);

        Assert.Equal(ReversePremiumTrialGroup.Control, user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
    }

    [Theory]
    [InlineData(RegistrationPath.EmailVerification, RegistrationSource.PremiumIntent, "premium-intent")]
    [InlineData(RegistrationPath.EmailVerification, RegistrationSource.PaidPlanTrial, "paid-plan-trial")]
    [InlineData(RegistrationPath.EmailVerification, null, "source-unknown")]
    [InlineData(RegistrationPath.EmailVerification, (RegistrationSource)200, "source-unknown")]
    [InlineData(RegistrationPath.EmailVerification, default(RegistrationSource), "source-unknown")]
    [InlineData(RegistrationPath.EmailVerificationWithOpenOrganizationInvite, RegistrationSource.Standard, "organization-invite")]
    [InlineData(RegistrationPath.OrganizationInvite, null, "organization-invite")]
    [InlineData(RegistrationPath.SponsoredFamilies, null, "sponsored-families")]
    [InlineData(RegistrationPath.ProviderInvite, null, "provider-invite")]
    [InlineData(RegistrationPath.SalesAssisted, null, "sales-assisted")]
    [InlineData(RegistrationPath.SsoProvisioned, null, "sso-provisioned")]
    [InlineData(RegistrationPath.Other, RegistrationSource.Standard, "unsupported-path")]
    [InlineData((RegistrationPath)999, RegistrationSource.Standard, "unsupported-path")]
    public void Assign_IneligiblePathOrSource_AssignsIneligibleEvenWhenEveryEligibleAccountGetsTheTrial(
        RegistrationPath path, RegistrationSource? source, string expectedReason)
    {
        var (sut, logger) = CreateSut(percentage: 100, draw: 0);
        var user = NewUser();

        var assignment = sut.Assign(user, path, source);

        Assert.Equal(ReversePremiumTrialGroup.Ineligible, user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
        Assert.Equal(new ReversePremiumTrialAssignment(ReversePremiumTrialGroup.Ineligible, expectedReason, path), assignment);
        // Assign never logs: the account may still fail to be created.
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public void Assign_EmailVerificationWithUnverifiedEmail_AssignsIneligible()
    {
        var (sut, logger) = CreateSut(percentage: 100, draw: 0);
        var user = NewUser(emailVerified: false);

        var assignment = sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);

        Assert.Equal(ReversePremiumTrialGroup.Ineligible, user.ReversePremiumTrialGroup);
        Assert.Equal("email-not-verified", assignment?.Reason);
        Assert.Empty(logger.Messages);
    }

    /// <summary>
    /// The end date alone grants access and is never written again after the insert, so no outcome
    /// other than the trial group may leave one on the user, whatever the user arrived with.
    /// </summary>
    [Theory]
    [InlineData(true, false, 100, RegistrationSource.PremiumIntent, ReversePremiumTrialGroup.Ineligible)]
    [InlineData(true, false, 0, RegistrationSource.Standard, ReversePremiumTrialGroup.Control)]
    [InlineData(false, false, 100, RegistrationSource.Standard, null)] // flag off: not evaluated
    [InlineData(true, true, 100, RegistrationSource.Standard, null)]   // self-hosted: not evaluated
    public void Assign_WhenUserArrivesWithTrialValues_ClearsEndDateUnlessAssignedTrial(
        bool flagEnabled, bool selfHosted, int percentage, RegistrationSource source,
        ReversePremiumTrialGroup? expectedGroup)
    {
        var (sut, _) = CreateSut(flagEnabled, selfHosted, percentage, draw: 0);
        var user = NewUser();
        user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial;
        user.ReversePremiumTrialEndDate = _creationDate.AddDays(365);

        sut.Assign(user, RegistrationPath.EmailVerification, source);

        Assert.Equal(expectedGroup, user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
    }

    [Fact]
    public void Assign_WhenUserArrivesWithAnEndDate_TrialGroupGetsTheComputedEndDate()
    {
        var (sut, _) = CreateSut(percentage: 100, draw: 0);
        var user = NewUser();
        user.ReversePremiumTrialEndDate = _creationDate.AddDays(365);

        sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);

        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.Equal(_creationDate.AddDays(30), user.ReversePremiumTrialEndDate);
    }

    [Theory]
    [InlineData(false, false)] // flag off
    [InlineData(true, true)]   // self-hosted
    [InlineData(false, true)]
    public void Assign_FlagOffOrSelfHosted_LeavesUserNotEvaluatedAndLogsNothing(bool flagEnabled, bool selfHosted)
    {
        var (sut, logger) = CreateSut(flagEnabled, selfHosted, percentage: 100, draw: 0);
        var user = NewUser();

        var assignment = sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);
        sut.RecordEnrollment(assignment);

        Assert.Null(assignment);
        Assert.Null(user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
        Assert.Empty(logger.Messages);
    }

    [Theory]
    [InlineData(0, 0, ReversePremiumTrialGroup.Control)]     // 0%: nobody gets the trial
    [InlineData(100, 99, ReversePremiumTrialGroup.Trial)]    // 100%: everybody gets the trial
    [InlineData(-20, 0, ReversePremiumTrialGroup.Control)]   // out-of-range values are clamped
    [InlineData(250, 99, ReversePremiumTrialGroup.Trial)]
    public void Assign_HonorsConfiguredPercentage(int percentage, int draw, ReversePremiumTrialGroup expected)
    {
        var (sut, _) = CreateSut(percentage: percentage, draw: draw);
        var user = NewUser();

        sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);

        Assert.Equal(expected, user.ReversePremiumTrialGroup);
    }

    [Theory]
    [InlineData(49, ReversePremiumTrialGroup.Trial)]
    [InlineData(50, ReversePremiumTrialGroup.Control)]
    public void Assign_WhenPercentageFlagHasNoValue_SplitsFiftyFifty(int draw, ReversePremiumTrialGroup expected)
    {
        var (sut, _) = CreateSut(percentage: null, draw: draw);
        var user = NewUser();

        sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);

        Assert.Equal(expected, user.ReversePremiumTrialGroup);
    }

    [Fact]
    public void Assign_WithRealDraw_SplitsEligibleAccountsRoughlyEvenly()
    {
        // 4,000 independent draws at 50%. The 40%-60% band is more than 12 standard deviations wide,
        // so this fails only if the draw is broken, not by chance.
        var (sut, _) = CreateSut(percentage: 50, draw: null);
        var trialCount = 0;
        const int total = 4000;

        for (var i = 0; i < total; i++)
        {
            var user = NewUser();
            sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);
            Assert.NotNull(user.ReversePremiumTrialGroup);
            Assert.NotEqual(ReversePremiumTrialGroup.Ineligible, user.ReversePremiumTrialGroup);
            if (user.ReversePremiumTrialGroup == ReversePremiumTrialGroup.Trial)
            {
                trialCount++;
            }
        }

        Assert.InRange(trialCount, total * 40 / 100, total * 60 / 100);
    }

    [Theory]
    [InlineData(0)]   // trial
    [InlineData(99)]  // control
    public void Assign_LogsNothing_RecordEnrollmentLogsOutcomeWithoutIdentifyingTheUser(int draw)
    {
        var (sut, logger) = CreateSut(percentage: 50, draw: draw);
        var user = NewUser();

        var assignment = sut.Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);

        // Nothing is logged until the caller confirms the account was created.
        Assert.Empty(logger.Messages);
        Assert.Equal(
            new ReversePremiumTrialAssignment(
                user.ReversePremiumTrialGroup!.Value, "eligible", RegistrationPath.EmailVerification),
            assignment);

        sut.RecordEnrollment(assignment);

        var message = Assert.Single(logger.Messages);
        Assert.Contains(user.ReversePremiumTrialGroup.ToString()!, message);
        Assert.Contains("eligible", message);
        Assert.Contains(nameof(RegistrationPath.EmailVerification), message);
        Assert.DoesNotContain(user.Email, message);
        Assert.DoesNotContain(user.Id.ToString(), message);
    }

    [Fact]
    public void RecordEnrollment_IneligibleAssignment_LogsTheReason()
    {
        var (sut, logger) = CreateSut();

        sut.RecordEnrollment(new ReversePremiumTrialAssignment(
            ReversePremiumTrialGroup.Ineligible, "premium-intent", RegistrationPath.EmailVerification));

        Assert.Contains("premium-intent", Assert.Single(logger.Messages));
    }

    [Theory]
    [InlineData(0, ReversePremiumTrialGroup.Trial)]
    [InlineData(99, ReversePremiumTrialGroup.Control)]
    public void RecordEnrollment_EligibleAssignment_CountsItByResultReasonAndPath(
        int draw, ReversePremiumTrialGroup expectedGroup)
    {
        var (sut, _) = CreateSut(percentage: 50, draw: draw);
        var user = NewUser();

        var assignment = sut.Assign(user, RegistrationPath.EmergencyAccessInvite);

        // Nothing is counted until the caller confirms the account was created.
        Assert.Empty(_enrollments.GetMeasurementSnapshot());

        sut.RecordEnrollment(assignment);

        var measurement = Assert.Single(_enrollments.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(3, measurement.Tags.Count);
        Assert.Equal(expectedGroup.ToString(), measurement.Tags[ReversePremiumTrialEnrollmentMetrics.ResultTagName]);
        Assert.Equal("eligible", measurement.Tags[ReversePremiumTrialEnrollmentMetrics.ReasonTagName]);
        Assert.Equal(nameof(RegistrationPath.EmergencyAccessInvite),
            measurement.Tags[ReversePremiumTrialEnrollmentMetrics.RegistrationPathTagName]);
    }

    [Fact]
    public void RecordEnrollment_IneligibleAssignment_CountsTheReason()
    {
        var (sut, _) = CreateSut();

        sut.RecordEnrollment(new ReversePremiumTrialAssignment(
            ReversePremiumTrialGroup.Ineligible, "premium-intent", RegistrationPath.EmailVerification));

        var measurement = Assert.Single(_enrollments.GetMeasurementSnapshot());
        Assert.Equal(nameof(ReversePremiumTrialGroup.Ineligible),
            measurement.Tags[ReversePremiumTrialEnrollmentMetrics.ResultTagName]);
        Assert.Equal("premium-intent", measurement.Tags[ReversePremiumTrialEnrollmentMetrics.ReasonTagName]);
    }

    [Fact]
    public void RecordEnrollment_NotEvaluated_CountsNothing()
    {
        var (sut, _) = CreateSut(flagEnabled: false);

        sut.RecordEnrollment(sut.Assign(NewUser(), RegistrationPath.EmailVerification, RegistrationSource.Standard));

        Assert.Empty(_enrollments.GetMeasurementSnapshot());
    }
}
