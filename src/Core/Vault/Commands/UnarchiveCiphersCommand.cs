using Bit.Core.Exceptions;
using Bit.Core.Vault.Commands.Interfaces;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;

namespace Bit.Core.Vault.Commands;

public class UnarchiveCiphersCommand : IUnarchiveCiphersCommand
{
    private readonly ICipherRepository _cipherRepository;
    private readonly ICipherSyncPushService _cipherSyncPushService;

    public UnarchiveCiphersCommand(
        ICipherRepository cipherRepository,
        ICipherSyncPushService cipherSyncPushService
    )
    {
        _cipherRepository = cipherRepository;
        _cipherSyncPushService = cipherSyncPushService;
    }

    public async Task<ICollection<CipherDetails>> UnarchiveManyAsync(IEnumerable<Guid> cipherIds,
        Guid unarchivingUserId)
    {
        var cipherIdEnumerable = cipherIds as Guid[] ?? cipherIds.ToArray();
        if (cipherIds == null || cipherIdEnumerable.Length == 0)
            throw new BadRequestException("No cipher ids provided.");

        var cipherIdsSet = new HashSet<Guid>(cipherIdEnumerable);

        var ciphers = await _cipherRepository.GetManyByUserIdAsync(unarchivingUserId);

        if (ciphers == null || ciphers.Count == 0)
        {
            return [];
        }

        var unarchivingCiphers = ciphers
            .Where(c => cipherIdsSet.Contains(c.Id) && c is { ArchivedDate: not null })
            .ToList();

        await _cipherRepository.UnarchiveAsync(unarchivingCiphers.Select(c => c.Id), unarchivingUserId);

        unarchivingCiphers.ForEach(c =>
        {
            c.ArchivedDate = null;
        });
        // Will not log an event because the archive feature is limited to individual ciphers, and event logs only apply to organization ciphers.

        // ExcludeCurrentContext to avoid double syncing when unarchiving a cipher

        await _cipherSyncPushService.PushSyncCipherUserFieldsAsync(unarchivingUserId, unarchivingCiphers, true);

        return unarchivingCiphers;
    }
}
