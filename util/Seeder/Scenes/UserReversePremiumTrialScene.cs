using System.ComponentModel.DataAnnotations;
using Bit.Core.Billing.Enums;
using Bit.Core.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;
using Microsoft.EntityFrameworkCore;

namespace Bit.Seeder.Scenes;

public struct UserReversePremiumTrialSceneResult
{
    public Guid UserId { get; init; }
    public DateTime CreationDate { get; init; }
    public ReversePremiumTrialGroup? ReversePremiumTrialGroup { get; init; }
    public DateTime? ReversePremiumTrialEndDate { get; init; }
}

/// <summary>
/// Moves an existing user to another reverse Premium trial state by rewriting its creation date, group and end date.
/// </summary>
public class UserReversePremiumTrialScene(
    IUserRepository userRepository,
    DatabaseContext db,
    IManglerService manglerService) : IScene<UserReversePremiumTrialScene.Request, UserReversePremiumTrialSceneResult>
{
    public class Request
    {
        [Required]
        public required Guid UserId { get; set; }
        /// <summary>
        /// Backdates the account by this many days (CreationDate = now - N). Null or 0 leaves the creation date
        /// as it is.
        /// </summary>
        public int? AccountAgeDays { get; set; }
        /// <summary>
        /// Moves the user into the Trial group with this many days left: the end date is now + N and the creation date
        /// is the end date minus the trial length. 0 or less moves the trial to ended that many days ago.
        /// </summary>
        public int? TrialDaysLeft { get; set; }
        /// <summary>
        /// The reverse Premium trial end date, in UTC when it has no offset. Wins over <see cref="TrialDaysLeft"/>.
        /// Valid only with the Trial group.
        /// </summary>
        public DateTime? ReversePremiumTrialEndDate { get; set; }
        /// <summary>
        /// The reverse Premium trial group. With <see cref="TrialDaysLeft"/> it must be Trial. Control and Ineligible
        /// clear the end date.
        /// </summary>
        public ReversePremiumTrialGroup? ReversePremiumTrialGroup { get; set; }
        /// <summary>
        /// Returns the user to never evaluated by clearing the group and end date. Wins over the other trial values.
        /// </summary>
        public bool ClearReversePremiumTrial { get; set; }
    }

    public async Task<SceneResult<UserReversePremiumTrialSceneResult>> SeedAsync(Request request)
    {
        var user = await userRepository.GetUserOrThrowAsync(request.UserId);

        UserSeeder.SetReversePremiumTrial(
            user,
            DateTime.UtcNow,
            request.AccountAgeDays,
            request.TrialDaysLeft,
            request.ReversePremiumTrialEndDate,
            request.ReversePremiumTrialGroup);

        if (request.ClearReversePremiumTrial)
        {
            UserSeeder.ClearReversePremiumTrial(user);
        }

        if (user.ReversePremiumTrialGroup == ReversePremiumTrialGroup.Trial && user.ReversePremiumTrialEndDate is null)
        {
            throw new InvalidOperationException(
                "A Trial group needs an end date. Set ReversePremiumTrialEndDate or TrialDaysLeft.");
        }

        if (user.ReversePremiumTrialGroup != ReversePremiumTrialGroup.Trial && user.ReversePremiumTrialEndDate is not null)
        {
            throw new InvalidOperationException(
                "A reverse Premium trial end date is only valid with the Trial group, " +
                $"but the group is {user.ReversePremiumTrialGroup?.ToString() ?? "not set"}.");
        }

        var now = DateTime.UtcNow;
        user.RevisionDate = user.AccountRevisionDate = now;

        // An exception, not the pattern to copy: scenes change users through the repositories. Both trial columns are
        // insert-only there, so only a direct update can move an existing user between trial states.
        await db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.CreationDate, user.CreationDate)
                .SetProperty(u => u.ReversePremiumTrialGroup, user.ReversePremiumTrialGroup)
                .SetProperty(u => u.ReversePremiumTrialEndDate, user.ReversePremiumTrialEndDate)
                .SetProperty(u => u.RevisionDate, user.RevisionDate)
                .SetProperty(u => u.AccountRevisionDate, user.AccountRevisionDate));

        return new SceneResult<UserReversePremiumTrialSceneResult>(
            result: new UserReversePremiumTrialSceneResult
            {
                UserId = user.Id,
                CreationDate = user.CreationDate,
                ReversePremiumTrialGroup = user.ReversePremiumTrialGroup,
                ReversePremiumTrialEndDate = user.ReversePremiumTrialEndDate
            },
            mangleMap: manglerService.GetMangleMap());
    }
}
