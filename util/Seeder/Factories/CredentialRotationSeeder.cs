using Bit.Pam.Entities;
using Bit.Pam.Enums;

namespace Bit.Seeder.Factories;

internal static class CredentialRotationSeeder
{
    /// <summary>
    /// Fills <c>SealedData</c> and <c>WrappedKey</c>, which only the web vault can produce. It is not a valid sealed
    /// value: the server never reads it, and the web vault cannot open it, so it shows the row's sealed settings as
    /// unreadable.
    /// </summary>
    internal const string SealedDataPlaceholder = "seeder-placeholder-not-sealed";

    internal static PamTargetSystem CreateTargetSystem(Guid organizationId, string name, PamTargetSystemMethod method,
        DateTime now)
    {
        var target = new PamTargetSystem
        {
            OrganizationId = organizationId,
            Name = name,
            Method = method,
            SealedData = SealedDataPlaceholder,
            WrappedKey = SealedDataPlaceholder,
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        };
        target.SetNewId();
        return target;
    }

    internal static PamRotationConfig CreateRotationConfig(Guid organizationId, Guid cipherId, Guid targetSystemId,
        DateTime now)
    {
        var config = new PamRotationConfig
        {
            OrganizationId = organizationId,
            CipherId = cipherId,
            TargetSystemId = targetSystemId,
            SealedData = SealedDataPlaceholder,
            WrappedKey = SealedDataPlaceholder,
            ScheduleCron = null,
            RotateOnAccessEnd = false,
            NextRotationDate = null,
            Enabled = true,
            LastRotationDate = null,
            CreationDate = now,
            RevisionDate = now,
        };
        config.SetNewId();
        return config;
    }
}
