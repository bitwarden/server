using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class UserReversePremiumTrialSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private static readonly TimeSpan _trialLength = TimeSpan.FromDays(ReversePremiumTrialEnrollment.TrialLengthDays);

    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public UserReversePremiumTrialSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        await Assert.SuccessResponseAsync(deleteResponse);
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_ActiveTrialMovedToEndedThenControl_RewritesDatesAndGroupOnTheSameAccount()
    {
        var userId = await SeedUserAsync(trialDaysLeft: 5);
        Assert.True(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));

        var seeded = await GetUserAsync(userId);
        var before = DateTime.UtcNow;
        await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request { UserId = userId, TrialDaysLeft = -2 });
        var after = DateTime.UtcNow;

        var ended = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Trial, ended.ReversePremiumTrialGroup);
        Assert.InRange(ended.ReversePremiumTrialEndDate!.Value, before.AddDays(-2), after.AddDays(-2));
        Assert.Equal(_trialLength, ended.ReversePremiumTrialEndDate.Value - ended.CreationDate);
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
        Assert.True(ended.RevisionDate > seeded.RevisionDate);
        Assert.True(ended.AccountRevisionDate > seeded.AccountRevisionDate);

        await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request
        {
            UserId = userId,
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Control
        });

        var control = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Control, control.ReversePremiumTrialGroup);
        Assert.Null(control.ReversePremiumTrialEndDate);
        Assert.Equal(ended.CreationDate, control.CreationDate);
    }

    [Fact]
    public async Task SeedAsync_OnlyEndDateOnTrialUser_MovesTheEndDateAndKeepsGroupAndCreationDate()
    {
        var userId = await SeedUserAsync(trialDaysLeft: 5);
        var seeded = await GetUserAsync(userId);

        await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request
        {
            UserId = userId,
            ReversePremiumTrialEndDate = DateTime.UtcNow.AddDays(-1)
        });

        var user = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.Equal(seeded.CreationDate, user.CreationDate);
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
    }

    [Fact]
    public async Task SeedAsync_NeverEvaluatedUserGivenTrialDaysLeft_EnrollsTheUserInTheTrial()
    {
        var userId = await SeedUserAsync(trialDaysLeft: null);
        Assert.Null((await GetUserAsync(userId)).ReversePremiumTrialGroup);

        await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request { UserId = userId, TrialDaysLeft = 1 });

        var user = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.Equal(_trialLength, user.ReversePremiumTrialEndDate!.Value - user.CreationDate);
        Assert.True(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
    }

    [Fact]
    public async Task SeedAsync_ClearOnTrialUser_ReturnsUserToNeverEvaluatedWithoutAccessAndKeepsCreationDate()
    {
        var userId = await SeedUserAsync(trialDaysLeft: 5);
        var seeded = await GetUserAsync(userId);

        await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request
        {
            UserId = userId,
            ClearReversePremiumTrial = true
        });

        var user = await GetUserAsync(userId);
        Assert.Null(user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
        Assert.Equal(seeded.CreationDate, user.CreationDate);
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
    }

    private async Task<Guid> SeedUserAsync(int? trialDaysLeft)
    {
        var result = await _factory.PostSceneAsync(_playId, nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"move-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf"
        });
        var userId = result.GetProperty("userId").GetGuid();
        if (trialDaysLeft is not null)
        {
            await PostTrialSceneAsync(new UserReversePremiumTrialScene.Request
            {
                UserId = userId,
                TrialDaysLeft = trialDaysLeft
            });
        }
        return userId;
    }

    private Task PostTrialSceneAsync(UserReversePremiumTrialScene.Request request) =>
        _factory.PostSceneAsync(_playId, nameof(UserReversePremiumTrialScene), request);

    private Task<User> GetUserAsync(Guid userId) =>
        _factory.Data.ReadAsync(db => db.Users.SingleAsync(u => u.Id == userId));
}
