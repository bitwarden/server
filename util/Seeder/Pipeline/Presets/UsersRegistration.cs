using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class UsersRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Users is not null)
        {
            yield return "users";
        }
    }

    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var users = preset.Blocks.Users;
        if (users is null)
        {
            return;
        }

        if (users.StatusMix is not null)
        {
            if (users.RealisticStatusMix)
            {
                throw preset.Rejected(
                    "sets both 'users.statusMix' and 'users.realisticStatusMix'. " +
                    "Use one: 'statusMix' gives explicit weights, 'realisticStatusMix' the built-in 85/5/5/5 mix.");
            }

            ValidateStatusMixWeights(preset, users.StatusMix);
        }

        if (users.AdminCount < 0 || users.AdminCount > users.Count)
        {
            throw preset.Rejected(
                $"has 'users.adminCount' {users.AdminCount}; " +
                $"it must be between 0 and 'users.count' ({users.Count}).");
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Blocks.Users is { } users)
        {
            builder.AddUsers(users.Count, users.RealisticStatusMix, preset.StatusMix, users.AdminCount);
        }
    }

    /// <summary>
    /// A negative weight gives a negative bucket count, and an all-zero mix divides by zero.
    /// </summary>
    private static void ValidateStatusMixWeights(OrganizationPreset preset, SeedPresetStatusMix mix)
    {
        (string Field, double Weight)[] weights =
        [
            ("confirmed", mix.Confirmed),
            ("invited", mix.Invited),
            ("accepted", mix.Accepted),
            ("revoked", mix.Revoked)
        ];

        var negative = weights.Where(w => w.Weight < 0).Select(w => w.Field).ToList();
        if (negative.Count > 0)
        {
            throw preset.Rejected(
                $"has 'users.statusMix' with a negative weight for {string.Join(", ", negative)}. " +
                "Weights must be 0 or more.");
        }

        if (weights.All(w => w.Weight <= 0))
        {
            throw preset.Rejected(
                "has 'users.statusMix' with no positive weight. " +
                "Give at least one of confirmed, invited, accepted, revoked a weight above 0.");
        }
    }
}
