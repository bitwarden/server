using Bit.Pam;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Partitions rotation configs the way the client's row status does: a running job beats paused, which beats awaiting a
/// manual rotation, which beats active. Overdue and never-rotated are overlays on that partition.
/// </summary>
public static class GovernanceRotationCalculator
{
    public static GovernanceRotationSummary Calculate(IEnumerable<PamRotationConfigDetails> configs, DateTime now)
    {
        int total = 0, active = 0, rotating = 0, paused = 0, awaitingManual = 0, overdue = 0, neverRotated = 0;

        foreach (var config in configs)
        {
            total++;
            neverRotated += config.LastRotationDate is null ? 1 : 0;

            if (config.HasActiveJob)
            {
                rotating++;
            }
            else if (!config.Enabled)
            {
                paused++;
            }
            else
            {
                if (PamRotationRules.AwaitingManualRotation(config, config.TargetSystemMethod, now))
                {
                    awaitingManual++;
                }
                else
                {
                    active++;
                }

                // Past due while neither paused nor running.
                overdue += config.NextRotationDate is { } next && next <= now ? 1 : 0;
            }
        }

        return new GovernanceRotationSummary(total, active, rotating, paused, awaitingManual, overdue, neverRotated);
    }
}
