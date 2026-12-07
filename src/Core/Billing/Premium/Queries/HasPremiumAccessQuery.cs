using Bit.Core.Billing.Premium.Models;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;

namespace Bit.Core.Billing.Premium.Queries;

public class HasPremiumAccessQuery : IHasPremiumAccessQuery
{
    private readonly IUserRepository _userRepository;
    private readonly IFeatureService _featureService;
    private readonly TimeProvider _timeProvider;

    public HasPremiumAccessQuery(
        IUserRepository userRepository,
        IFeatureService featureService,
        TimeProvider timeProvider)
    {
        _userRepository = userRepository;
        _featureService = featureService;
        _timeProvider = timeProvider;
    }

    public async Task<bool> HasPremiumAccessAsync(Guid userId)
    {
        var user = await _userRepository.GetPremiumAccessAsync(userId);
        if (user == null)
        {
            throw new NotFoundException();
        }

        return user.HasPremiumAccess || HasActiveReverseTrial(user, GetReverseTrialCutoff());
    }

    public async Task<Dictionary<Guid, bool>> HasPremiumAccessAsync(IEnumerable<Guid> userIds)
    {
        var distinctUserIds = userIds.Distinct().ToList();
        var usersWithPremium = await _userRepository.GetPremiumAccessByIdsAsync(distinctUserIds);

        if (usersWithPremium.Count() != distinctUserIds.Count)
        {
            throw new NotFoundException();
        }

        var reverseTrialCutoff = GetReverseTrialCutoff();

        return usersWithPremium.ToDictionary(
            u => u.Id,
            u => u.HasPremiumAccess || HasActiveReverseTrial(u, reverseTrialCutoff));
    }

    public async Task<bool> HasPremiumFromOrganizationAsync(Guid userId)
    {
        var user = await _userRepository.GetPremiumAccessAsync(userId);
        if (user == null)
        {
            throw new NotFoundException();
        }

        return user.OrganizationPremium;
    }

    /// <summary>
    /// The instant reverse Premium trial end dates are compared against, or null when the reverse
    /// Premium trial is turned off and no trial grants access.
    /// </summary>
    /// <remarks>
    /// The flag is read in the context of the caller, which is not always the user being checked
    /// (the bulk overload checks many users at once). It must be turned on or off for everyone,
    /// not targeted at individual users.
    /// </remarks>
    private DateTime? GetReverseTrialCutoff() =>
        _featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial)
            ? _timeProvider.GetUtcNow().UtcDateTime
            : null;

    /// <summary>
    /// The single definition of "this user's reverse Premium trial grants access right now".
    /// The comparison is strict: access ends at the end date itself.
    /// </summary>
    private static bool HasActiveReverseTrial(UserPremiumAccess user, DateTime? reverseTrialCutoff) =>
        reverseTrialCutoff.HasValue
        && user.ReversePremiumTrialEndDate.HasValue
        && reverseTrialCutoff.Value < user.ReversePremiumTrialEndDate.Value;
}
