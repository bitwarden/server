using Bit.Core.Entities;
using Bit.Core.Utilities;

namespace Bit.Seeder.Factories;

internal static class OrganizationDomainSeeder
{
    private const int _verificationIntervalHours = 12;
    private const int _txtRecordLength = 44;

    internal static OrganizationDomain Create(Guid organizationId, string domainName)
    {
        var domain = new OrganizationDomain
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            DomainName = domainName,
            Txt = string.Join("=", "bw", CoreHelpers.SecureRandomString(_txtRecordLength)),
            CreationDate = DateTime.UtcNow,
        };

        domain.SetVerifiedDate();
        domain.SetLastCheckedDate();
        domain.SetNextRunDate(_verificationIntervalHours);

        return domain;
    }
}
