using Bit.Pam.Entities;
using Bit.Pam.Enums;

namespace Bit.Seeder.Factories;

/// <summary>
/// Builds PAM credential rotation rows in the shapes the rotation commands write them, which live in bitwarden_license
/// and cannot be referenced from the Seeder.
/// </summary>
internal static class RotationSeeder
{
    /// <summary>
    /// Stored as the sealed data, which only the web vault can seal. The server never reads it; the web vault lists the
    /// row and shows its sealed fields as unreadable.
    /// </summary>
    internal const string UnsealedPlaceholder = "seeded-unsealed";

    internal static PamTargetSystem CreateTargetSystem(Guid organizationId, string name, PamTargetSystemMethod method,
        DateTime now)
    {
        var target = new PamTargetSystem
        {
            OrganizationId = organizationId,
            Name = name,
            Method = method,
            SealedData = UnsealedPlaceholder,
            WrappedKey = UnsealedPlaceholder,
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
            SealedData = UnsealedPlaceholder,
            WrappedKey = UnsealedPlaceholder,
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
