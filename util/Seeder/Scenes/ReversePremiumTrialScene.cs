using System.ComponentModel.DataAnnotations;
using Bit.Core.Billing.Enums;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Services;
using Microsoft.EntityFrameworkCore;

namespace Bit.Seeder.Scenes;

public struct ReversePremiumTrialSceneResult
{
    public Guid UserId { get; init; }
    public DateTime CreationDate { get; init; }
    public ReversePremiumTrialGroup? ReversePremiumTrialGroup { get; init; }
    public DateTime? ReversePremiumTrialEndDate { get; init; }
}

/// <summary>
/// Moves an existing user to another reverse Premium trial state by rewriting its creation date, group and end date.
/// </summary>
public class ReversePremiumTrialScene(
    IUserRepository userRepository,
    DatabaseContext db,
    IGlobalSettings globalSettings,
    IManglerService manglerService) : IScene<ReversePremiumTrialScene.Request, ReversePremiumTrialSceneResult>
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
    }

    public async Task<SceneResult<ReversePremiumTrialSceneResult>> SeedAsync(Request request)
    {
        var user = await userRepository.GetUserOrThrowAsync(request.UserId);

        var trial = ReversePremiumTrialValues.Resolve(
            globalSettings,
            DateTime.UtcNow,
            request.AccountAgeDays,
            request.TrialDaysLeft,
            request.ReversePremiumTrialEndDate,
            request.ReversePremiumTrialGroup,
            user.ReversePremiumTrialGroup,
            user.ReversePremiumTrialEndDate);

        var creationDate = trial.CreationDate ?? user.CreationDate;

        // Both trial columns are insert-only in the repositories, so the update goes straight to the table.
        await db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.CreationDate, creationDate)
                .SetProperty(u => u.ReversePremiumTrialGroup, trial.Group)
                .SetProperty(u => u.ReversePremiumTrialEndDate, trial.EndDate));

        return new SceneResult<ReversePremiumTrialSceneResult>(
            result: new ReversePremiumTrialSceneResult
            {
                UserId = user.Id,
                CreationDate = creationDate,
                ReversePremiumTrialGroup = trial.Group,
                ReversePremiumTrialEndDate = trial.EndDate
            },
            mangleMap: manglerService.GetMangleMap());
    }
}
