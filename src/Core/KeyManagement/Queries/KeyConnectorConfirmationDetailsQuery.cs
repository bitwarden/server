using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Queries.Interfaces;
using Bit.Core.Repositories;

namespace Bit.Core.KeyManagement.Queries;

public class KeyConnectorConfirmationDetailsQuery : IKeyConnectorConfirmationDetailsQuery
{
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IGetOrganizationUserForUserQuery _getOrganizationUserForUserQuery;

    public KeyConnectorConfirmationDetailsQuery(IOrganizationRepository organizationRepository,
        IGetOrganizationUserForUserQuery getOrganizationUserForUserQuery)
    {
        _organizationRepository = organizationRepository;
        _getOrganizationUserForUserQuery = getOrganizationUserForUserQuery;
    }

    public async Task<KeyConnectorConfirmationDetails> Run(string orgSsoIdentifier, User user)
    {
        var org = await _organizationRepository.GetByIdentifierAsync(orgSsoIdentifier);
        if (org is not { UseKeyConnector: true })
        {
            throw new NotFoundException();
        }

        var orgUser = await _getOrganizationUserForUserQuery.GetAsync(org.Id, user);
        if (orgUser == null)
        {
            throw new NotFoundException();
        }

        return new KeyConnectorConfirmationDetails { OrganizationName = org.Name, };
    }
}
