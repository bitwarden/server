namespace Bit.Core.AdminConsole.Services.NoopImplementations;

public class NoopPartnershipReconciliationExportStorageService : IPartnershipReconciliationExportStorageService
{
    /// <summary>
    /// Throws, so an export processed without configured storage ends as failed rather than completed with no file.
    /// </summary>
    public Task<Stream> OpenWriteAsync(string blobName) =>
        throw new InvalidOperationException("Partnership reconciliation export storage is not configured.");

    public Task<string?> GetDownloadUrlAsync(string blobName) => Task.FromResult<string?>(null);

    public Task DeleteAsync(string blobName) => Task.CompletedTask;
}
