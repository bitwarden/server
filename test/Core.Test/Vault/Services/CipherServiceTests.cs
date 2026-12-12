using System.Text.Json;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Pricing.Premium;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Pam.Services;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.CipherFixtures;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Core.Test.Services;

[UserCipherCustomize]
[SutProviderCustomize]
public class CipherServiceTests
{
    [Theory, BitAutoData]
    public async Task SaveAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        var lastKnownRevisionDate = cipher.RevisionDate.AddDays(-1);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SaveAsync(cipher, cipher.UserId.Value, lastKnownRevisionDate));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task SaveDetailsAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider,
        CipherDetails cipherDetails)
    {
        var lastKnownRevisionDate = cipherDetails.RevisionDate.AddDays(-1);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SaveDetailsAsync(cipherDetails, cipherDetails.UserId.Value, lastKnownRevisionDate));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ShareAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider, Cipher cipher,
        Organization organization, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        var lastKnownRevisionDate = cipher.RevisionDate.AddDays(-1);
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [Guid.NewGuid().ToString()] = new CipherAttachment.MetaData { }
        });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ShareAsync(cipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId)
            .Returns(new Organization
            {
                PlanType = PlanType.EnterpriseAnnually,
                MaxStorageGb = 100
            });

        var cipherInfos = ciphers.Select(c => (c, (DateTime?)c.RevisionDate.AddDays(-1)));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, ciphers.First().UserId.Value));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task SaveAsync_CorrectRevisionDate_Passes(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;

        await sutProvider.Sut.SaveAsync(cipher, cipher.UserId.Value, lastKnownRevisionDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).ReplaceAsync(cipher);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task SaveDetailsAsync_CorrectRevisionDate_Passes(string revisionDateString,
        SutProvider<CipherService> sutProvider, CipherDetails cipherDetails)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipherDetails.RevisionDate;

        await sutProvider.Sut.SaveDetailsAsync(cipherDetails, cipherDetails.UserId.Value, lastKnownRevisionDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).ReplaceAsync(cipherDetails);
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        var lastKnownRevisionDate = cipher.RevisionDate.AddDays(-1);
        var stream = new MemoryStream();
        var fileName = "test.txt";
        var key = "test-key";

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.CreateAttachmentAsync(cipher, stream, fileName, key, 100, savingUserId, false, lastKnownRevisionDate));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task CreateAttachmentAsync_CorrectRevisionDate_DoesNotThrow(string revisionDateString,
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var stream = new MemoryStream(new byte[100]);
        var fileName = "test.txt";
        var key = "test-key";

        // Setup cipher with user ownership
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        // Mock user storage and premium access
        var user = new User { Id = savingUserId, MaxStorageGb = 1 };
        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, Arg.Any<CipherAttachment.MetaData>(), Arg.Any<long>())
            .Returns((true, 100L));

        sutProvider.GetDependency<ICipherRepository>()
            .UpdateAttachmentAsync(Arg.Any<CipherAttachment>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<ICipherRepository>()
            .ReplaceAsync(Arg.Any<CipherDetails>())
            .Returns(Task.CompletedTask);

        await sutProvider.Sut.CreateAttachmentAsync(cipher, stream, fileName, key, 100, savingUserId, false, lastKnownRevisionDate);

        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1)
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>());
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogCipherEventAsync(cipher, EventType.Cipher_AttachmentCreated);
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentForDelayedUploadAsync_WrongRevisionDate_Throws(SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        var lastKnownRevisionDate = cipher.RevisionDate.AddDays(-1);
        var key = "test-key";
        var fileName = "test.txt";
        var fileSize = 100L;

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.CreateAttachmentForDelayedUploadAsync(cipher, key, fileName, fileSize, false, savingUserId, lastKnownRevisionDate));
        Assert.Contains("out of date", exception.Message);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task CreateAttachmentForDelayedUploadAsync_CorrectRevisionDate_DoesNotThrow(string revisionDateString,
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var key = "test-key";
        var fileName = "test.txt";
        var fileSize = 100L;

        // Setup cipher with user ownership
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        // Mock user storage and premium access
        var user = new User { Id = savingUserId, MaxStorageGb = 1 };
        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .GetAttachmentUploadUrlAsync(cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns("https://example.com/upload");

        sutProvider.GetDependency<ICipherRepository>()
            .UpdateAttachmentAsync(Arg.Any<CipherAttachment>())
            .Returns(Task.CompletedTask);

        var result = await sutProvider.Sut.CreateAttachmentForDelayedUploadAsync(cipher, key, fileName, fileSize, false, savingUserId, lastKnownRevisionDate);

        Assert.NotNull(result.attachmentId);
        Assert.NotNull(result.uploadUrl);
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogCipherEventAsync(cipher, EventType.Cipher_AttachmentCreated);
    }

    [Theory]
    [BitAutoData]
    public async Task SaveDetailsAsync_PersonalVault_WithOrganizationDataOwnershipPolicyEnabled_Throws(
        SutProvider<CipherService> sutProvider,
        CipherDetails cipher,
        Guid savingUserId)
    {
        cipher.Id = default;
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(savingUserId)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(
                OrganizationDataOwnershipState.Enabled,
                [new PolicyDetails()]));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SaveDetailsAsync(cipher, savingUserId, null));
        Assert.Contains("restricted from saving items to your personal vault", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task SaveDetailsAsync_PersonalVault_WithOrganizationDataOwnershipPolicyDisabled_Succeeds(
        SutProvider<CipherService> sutProvider,
        CipherDetails cipher,
        Guid savingUserId)
    {
        cipher.Id = default;
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(savingUserId)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(
                OrganizationDataOwnershipState.Disabled,
                []));

        await sutProvider.Sut.SaveDetailsAsync(cipher, savingUserId, null);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .CreateAsync(cipher);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_CorrectRevisionDate_Passes(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [Guid.NewGuid().ToString()] = new CipherAttachment.MetaData { }
        });
        await sutProvider.Sut.ShareAsync(cipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate);
        await cipherRepository.Received(1).ReplaceAsync(cipher, collectionIds);
    }

    [Theory]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_FailReplace_Throws(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(false);
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [Guid.NewGuid().ToString()] = new CipherAttachment.MetaData { }
        });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ShareAsync(cipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate));
        Assert.Contains("Unable to save", exception.Message);
    }

    [Theory]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_HasV0Attachments_ReplaceAttachmentMetadataWithNewOneBeforeSavingCipher(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var originalCipher = CoreHelpers.CloneObject(cipher);
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(true);
        var cipherSyncPushService = sutProvider.GetDependency<ICipherSyncPushService>();
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));
        var pushNotificationService = sutProvider.GetDependency<IPushNotificationService>();

        var v0AttachmentId = Guid.NewGuid().ToString();
        var anotherAttachmentId = Guid.NewGuid().ToString();
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted"
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        originalCipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        await sutProvider.Sut.ShareAsync(originalCipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate);

        await cipherRepository.Received().ReplaceAsync(Arg.Is<Cipher>(c =>
                c.GetAttachments()[v0AttachmentId].Key == "NewAttachmentKey"
                &&
                c.GetAttachments()[v0AttachmentId].FileName == "AFileNameRe-EncryptedWithOrgKey")
            , collectionIds);

        await cipherSyncPushService.Received(1).PushSyncCipherUpdateAsync(cipher, collectionIds);
    }

    [Theory]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_HasV0Attachments_StartSharingThoseAttachments(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var originalCipher = CoreHelpers.CloneObject(cipher);
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));
        var attachmentStorageService = sutProvider.GetDependency<IAttachmentStorageService>();

        var v0AttachmentId = Guid.NewGuid().ToString();
        var anotherAttachmentId = Guid.NewGuid().ToString();
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        originalCipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        await sutProvider.Sut.ShareAsync(originalCipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate);

        await attachmentStorageService.Received().StartShareAttachmentAsync(cipher.Id,
            organization.Id,
            Arg.Is<CipherAttachment.MetaData>(m => m.Key == "NewAttachmentKey" && m.FileName == "AFileNameRe-EncryptedWithOrgKey"));

        await attachmentStorageService.Received(0).StartShareAttachmentAsync(cipher.Id,
            organization.Id,
            Arg.Is<CipherAttachment.MetaData>(m => m.Key == "AwesomeKey" && m.FileName == "AnotherFilename"));

        await attachmentStorageService.Received().CleanupAsync(cipher.Id);
    }

    [Theory]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_HasV0Attachments_StartShareThrows_PerformsRollback_Rethrows(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var originalCipher = CoreHelpers.CloneObject(cipher);
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));
        var attachmentStorageService = sutProvider.GetDependency<IAttachmentStorageService>();
        var collectionCipherRepository = sutProvider.GetDependency<ICollectionCipherRepository>();
        collectionCipherRepository.GetManyByUserIdCipherIdAsync(cipher.UserId.Value, cipher.Id).Returns(
            Task.FromResult((ICollection<CollectionCipher>)new List<CollectionCipher>
            {
                new CollectionCipher
                {
                    CipherId = cipher.Id,
                    CollectionId = collectionIds[0]
                },
                new CollectionCipher
                {
                    CipherId = cipher.Id,
                    CollectionId = Guid.NewGuid()
                }
            }));

        var v0AttachmentId = Guid.NewGuid().ToString();
        var anotherAttachmentId = Guid.NewGuid().ToString();
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        originalCipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        attachmentStorageService.StartShareAttachmentAsync(cipher.Id,
            organization.Id,
            Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == v0AttachmentId))
            .Returns(Task.FromException(new InvalidOperationException("ex from StartShareAttachmentAsync")));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.ShareAsync(cipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate));
        Assert.Contains("ex from StartShareAttachmentAsync", exception.Message);

        await collectionCipherRepository.Received().UpdateCollectionsAsync(cipher.Id, cipher.UserId.Value,
            Arg.Is<List<Guid>>(ids => ids.Count == 1 && ids[0] != collectionIds[0]));

        await cipherRepository.Received().ReplaceAsync(Arg.Is<Cipher>(c =>
                c.GetAttachments()[v0AttachmentId].Key == null
                &&
                c.GetAttachments()[v0AttachmentId].FileName == "AFileNameEncrypted"
                &&
                c.GetAttachments()[v0AttachmentId].TempMetadata == null)
        );
    }

    [Theory]
    [BitAutoData("Correct Time")]
    public async Task ShareAsync_HasSeveralV0Attachments_StartShareThrowsOnSecondOne_PerformsRollback_Rethrows(string revisionDateString,
        SutProvider<CipherService> sutProvider, Cipher cipher, Organization organization, List<Guid> collectionIds)
    {
        var lastKnownRevisionDate = string.IsNullOrEmpty(revisionDateString) ? (DateTime?)null : cipher.RevisionDate;
        var originalCipher = CoreHelpers.CloneObject(cipher);
        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.ReplaceAsync(cipher, collectionIds).Returns(true);
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));
        var attachmentStorageService = sutProvider.GetDependency<IAttachmentStorageService>();
        var userRepository = sutProvider.GetDependency<IUserRepository>();
        var collectionCipherRepository = sutProvider.GetDependency<ICollectionCipherRepository>();
        collectionCipherRepository.GetManyByUserIdCipherIdAsync(cipher.UserId.Value, cipher.Id).Returns(
            Task.FromResult((ICollection<CollectionCipher>)new List<CollectionCipher>
            {
                new CollectionCipher
                {
                    CipherId = cipher.Id,
                    CollectionId = collectionIds[0]
                },
                new CollectionCipher
                {
                    CipherId = cipher.Id,
                    CollectionId = Guid.NewGuid()
                }
            }));

        var v0AttachmentId1 = Guid.NewGuid().ToString();
        var v0AttachmentId2 = Guid.NewGuid().ToString();
        var anotherAttachmentId = Guid.NewGuid().ToString();
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId1] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId1,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId1,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [v0AttachmentId2] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId2,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted2",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId2,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey2",
                    Key = "NewAttachmentKey2"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        originalCipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            [v0AttachmentId1] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId1,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId1,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey",
                    Key = "NewAttachmentKey"
                }
            },
            [v0AttachmentId2] = new CipherAttachment.MetaData
            {
                AttachmentId = v0AttachmentId2,
                ContainerName = "attachments",
                FileName = "AFileNameEncrypted2",
                TempMetadata = new CipherAttachment.MetaData
                {
                    AttachmentId = v0AttachmentId2,
                    ContainerName = "attachments",
                    FileName = "AFileNameRe-EncryptedWithOrgKey2",
                    Key = "NewAttachmentKey2"
                }
            },
            [anotherAttachmentId] = new CipherAttachment.MetaData
            {
                AttachmentId = anotherAttachmentId,
                Key = "AwesomeKey",
                FileName = "AnotherFilename",
                ContainerName = "attachments",
                Size = 300,
                Validated = true
            }
        });

        attachmentStorageService.StartShareAttachmentAsync(cipher.Id,
            organization.Id,
            Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == v0AttachmentId2))
            .Returns(Task.FromException(new InvalidOperationException("ex from StartShareAttachmentAsync")));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.ShareAsync(cipher, cipher, organization.Id, collectionIds, cipher.UserId.Value,
            lastKnownRevisionDate));
        Assert.Contains("ex from StartShareAttachmentAsync", exception.Message);

        await collectionCipherRepository.Received().UpdateCollectionsAsync(cipher.Id, cipher.UserId.Value,
            Arg.Is<List<Guid>>(ids => ids.Count == 1 && ids[0] != collectionIds[0]));

        await cipherRepository.Received().ReplaceAsync(Arg.Is<Cipher>(c =>
                c.GetAttachments()[v0AttachmentId1].Key == null
                &&
                c.GetAttachments()[v0AttachmentId1].FileName == "AFileNameEncrypted"
                &&
                c.GetAttachments()[v0AttachmentId1].TempMetadata == null)
        );

        await cipherRepository.Received().ReplaceAsync(Arg.Is<Cipher>(c =>
                c.GetAttachments()[v0AttachmentId2].Key == null
                &&
                c.GetAttachments()[v0AttachmentId2].FileName == "AFileNameEncrypted2"
                &&
                c.GetAttachments()[v0AttachmentId2].TempMetadata == null)
        );

        await userRepository.UpdateStorageAsync(cipher.UserId.Value);
        await organizationRepository.UpdateStorageAsync(organization.Id);

        await attachmentStorageService.Received().RollbackShareAttachmentAsync(cipher.Id, organization.Id,
            Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == v0AttachmentId1), Arg.Any<string>());

        await attachmentStorageService.Received().CleanupAsync(cipher.Id);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("Correct Time")]
    public async Task ShareManyAsync_CorrectRevisionDate_Passes(string revisionDateString,
        SutProvider<CipherService> sutProvider, IEnumerable<CipherDetails> ciphers, Organization organization, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id)
            .Returns(new Organization
            {
                PlanType = PlanType.EnterpriseAnnually,
                MaxStorageGb = 100
            });

        var cipherInfos = ciphers.Select(c => (c,
            string.IsNullOrEmpty(revisionDateString) ? null : (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        await sutProvider.Sut.ShareManyAsync(cipherInfos, organization.Id, collectionIds, sharingUserId);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpdateCiphersAsync(sharingUserId,
            Arg.Is<IEnumerable<Cipher>>(arg => !arg.Except(ciphers).Any()));
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreAsync_UpdatesUserCipher(Guid restoringUserId, CipherDetails cipher, SutProvider<CipherService> sutProvider)
    {
        cipher.UserId = restoringUserId;
        cipher.OrganizationId = null;

        var initialRevisionDate = new DateTime(1970, 1, 1, 0, 0, 0);
        cipher.DeletedDate = initialRevisionDate;
        cipher.RevisionDate = initialRevisionDate;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(new User
            {
                Id = restoringUserId,
            });

        await sutProvider.Sut.RestoreAsync(cipher, restoringUserId);

        Assert.Null(cipher.DeletedDate);
        Assert.NotEqual(initialRevisionDate, cipher.RevisionDate);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreAsync_UpdatesOrganizationCipher(Guid restoringUserId, CipherDetails cipher, User user, SutProvider<CipherService> sutProvider)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.Edit = false;
        cipher.Manage = true;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipher.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipher.OrganizationId.Value,
                LimitItemDeletion = true
            });

        var initialRevisionDate = new DateTime(1970, 1, 1, 0, 0, 0);
        cipher.DeletedDate = initialRevisionDate;
        cipher.RevisionDate = initialRevisionDate;

        await sutProvider.Sut.RestoreAsync(cipher, restoringUserId);

        Assert.Null(cipher.DeletedDate);
        Assert.NotEqual(initialRevisionDate, cipher.RevisionDate);
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreAsync_WithAlreadyRestoredCipher_SkipsOperation(
        Guid restoringUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.DeletedDate = null;

        await sutProvider.Sut.RestoreAsync(cipherDetails, restoringUserId, true);

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs().PushSyncCipherUpdateAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreAsync_WithPersonalCipherBelongingToDifferentUser_ThrowsBadRequestException(
        Guid restoringUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = Guid.NewGuid();
        cipherDetails.OrganizationId = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(new User
            {
                Id = restoringUserId,
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreAsync(cipherDetails, restoringUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs().PushSyncCipherUpdateAsync(default, default);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreAsync_WithOrgAdminOverride_RestoresCipher(
        Guid restoringUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.DeletedDate = DateTime.UtcNow;

        await sutProvider.Sut.RestoreAsync(cipherDetails, restoringUserId, true);

        Assert.Null(cipherDetails.DeletedDate);
        Assert.NotEqual(DateTime.UtcNow, cipherDetails.RevisionDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpsertAsync(cipherDetails);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_Restored);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1).PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreAsync_WithManagePermission_RestoresCipher(
        Guid restoringUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.DeletedDate = DateTime.UtcNow;
        cipherDetails.Edit = false;
        cipherDetails.Manage = true;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.RestoreAsync(cipherDetails, restoringUserId);

        Assert.Null(cipherDetails.DeletedDate);
        Assert.NotEqual(DateTime.UtcNow, cipherDetails.RevisionDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpsertAsync(cipherDetails);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_Restored);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1).PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreAsync_WithoutManagePermission_ThrowsBadRequestException(
        Guid restoringUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.DeletedDate = DateTime.UtcNow;
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreAsync(cipherDetails, restoringUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs().PushSyncCipherUpdateAsync(default, default);
    }



    [Theory]
    [BitAutoData]
    public async Task RestoreManyAsync_WithOrgAdmin_UpdatesCiphers(Guid organizationId, ICollection<CipherOrganizationDetails> ciphers,
        SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        var restoringUserId = ciphers.First().UserId.Value;
        var previousRevisionDate = DateTime.UtcNow;
        foreach (var cipher in ciphers)
        {
            cipher.RevisionDate = previousRevisionDate;
            cipher.OrganizationId = organizationId;
        }

        sutProvider.GetDependency<ICipherRepository>().GetManyOrganizationDetailsByOrganizationIdAsync(organizationId).Returns(ciphers);
        var revisionDate = previousRevisionDate + TimeSpan.FromMinutes(1);
        sutProvider.GetDependency<ICipherRepository>().RestoreByIdsOrganizationIdAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.All(i => cipherIds.Contains(i))), organizationId).Returns(revisionDate);

        await sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId, organizationId, true);

        foreach (var cipher in ciphers)
        {
            Assert.Null(cipher.DeletedDate);
            Assert.Equal(revisionDate, cipher.RevisionDate);
        }

        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventsAsync(Arg.Is<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>(events => events.All(e => cipherIds.Contains(e.Item1.Id))));
        await sutProvider.GetDependency<IPushNotificationService>().Received(1).PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == restoringUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreManyAsync_WithEmptyCipherIdsArray_DoesNothing(Guid restoringUserId,
        SutProvider<CipherService> sutProvider)
    {
        var cipherIds = Array.Empty<Guid>();

        await sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId);

        await AssertNoActionsAsync(sutProvider);
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreManyAsync_WithNullCipherIdsArray_DoesNothing(Guid restoringUserId,
        SutProvider<CipherService> sutProvider)
    {
        await sutProvider.Sut.RestoreManyAsync(null, restoringUserId);

        await AssertNoActionsAsync(sutProvider);
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreManyAsync_WithPersonalCipherBelongingToDifferentUser_DoesNotRestoreCiphers(
        Guid restoringUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        var differentUserId = Guid.NewGuid();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = differentUserId;
            cipher.OrganizationId = null;
            cipher.DeletedDate = DateTime.UtcNow;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(restoringUserId)
            .Returns(new List<CipherDetails>());

        var result = await sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId);

        Assert.Empty(result);
        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .RestoreAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), restoringUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == restoringUserId));
    }





    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreManyAsync_WithManagePermission_RestoresCiphers(
        Guid restoringUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        var previousRevisionDate = DateTime.UtcNow;

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = false;
            cipher.Manage = true;
            cipher.DeletedDate = DateTime.UtcNow;
            cipher.RevisionDate = previousRevisionDate;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(restoringUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        var revisionDate = previousRevisionDate + TimeSpan.FromMinutes(1);
        sutProvider.GetDependency<ICipherRepository>()
            .RestoreAsync(Arg.Any<IEnumerable<Guid>>(), restoringUserId)
            .Returns(revisionDate);

        var result = await sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId);

        Assert.Equal(ciphers.Count, result.Count);
        foreach (var cipher in result)
        {
            Assert.Null(cipher.DeletedDate);
            Assert.Equal(revisionDate, cipher.RevisionDate);
        }

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .RestoreAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), restoringUserId);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == restoringUserId));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task RestoreManyAsync_WithoutManagePermission_DoesNotRestoreCiphers(
        Guid restoringUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = true;
            cipher.Manage = false;
            cipher.DeletedDate = DateTime.UtcNow;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(restoringUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(restoringUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        var result = await sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId);

        Assert.Empty(result);
        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .RestoreAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), restoringUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == restoringUserId));
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_FreeOrgWithAttachment_Throws(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId).Returns(new Organization
        {
            PlanType = PlanType.Free
        });
        ciphers.FirstOrDefault().Attachments =
            "{\"attachment1\":{\"Size\":\"250\",\"FileName\":\"superCoolFile\","
            + "\"Key\":\"superCoolFile\",\"ContainerName\":\"testContainer\",\"Validated\":false}}";

        var cipherInfos = ciphers.Select(c => (c,
           (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, sharingUserId));
        Assert.Contains("This organization cannot use attachments", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_PaidOrgWithAttachment_Passes(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId)
            .Returns(new Organization
            {
                UsePolicies = true,
                PlanType = PlanType.EnterpriseAnnually,
                MaxStorageGb = 100
            });
        ciphers.FirstOrDefault().Attachments =
            "{\"attachment1\":{\"Size\":\"250\",\"FileName\":\"superCoolFile\","
            + "\"Key\":\"superCoolFile\",\"ContainerName\":\"testContainer\",\"Validated\":false}}";

        var cipherInfos = ciphers.Select(c => (c,
           (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(sharingUserId)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        await sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, sharingUserId);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpdateCiphersAsync(sharingUserId,
            Arg.Is<IEnumerable<Cipher>>(arg => !arg.Except(ciphers).Any()));
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_StorageLimitBypass_Passes(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId)
            .Returns(new Organization
            {
                Id = organizationId,
                PlanType = PlanType.EnterpriseAnnually,
                UsePolicies = true,
                MaxStorageGb = 3,
                Storage = 3221225472 // 3 GB used, so 0 remaining
            });
        ciphers.FirstOrDefault().Attachments =
            "{\"attachment1\":{\"Size\":\"250\",\"FileName\":\"superCoolFile\","
            + "\"Key\":\"superCoolFile\",\"ContainerName\":\"testContainer\",\"Validated\":false}}";

        var cipherInfos = ciphers.Select(c => (c,
            (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(sharingUserId)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(
                OrganizationDataOwnershipState.Enabled,
                [new PolicyDetails
                {
                    OrganizationId = organizationId,
                    PolicyType = PolicyType.OrganizationDataOwnership,
                    OrganizationUserStatus = OrganizationUserStatusType.Confirmed,
                }]));

        await sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, sharingUserId);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpdateCiphersAsync(sharingUserId,
            Arg.Is<IEnumerable<Cipher>>(arg => !arg.Except(ciphers).Any()));
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_StorageLimit_Enforced(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId)
            .Returns(new Organization
            {
                Id = organizationId,
                PlanType = PlanType.EnterpriseAnnually,
                UsePolicies = true,
                MaxStorageGb = 3,
                Storage = 3221225472 // 3 GB used, so 0 remaining
            });
        ciphers.FirstOrDefault().Attachments =
            "{\"attachment1\":{\"Size\":\"250\",\"FileName\":\"superCoolFile\","
            + "\"Key\":\"superCoolFile\",\"ContainerName\":\"testContainer\",\"Validated\":false}}";

        var cipherInfos = ciphers.Select(c => (c,
            (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(sharingUserId)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, sharingUserId)
        );
        Assert.Contains("Not enough storage available for this organization.", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceive().UpdateCiphersAsync(sharingUserId,
            Arg.Is<IEnumerable<Cipher>>(arg => !arg.Except(ciphers).Any()));
    }

    [Theory, BitAutoData]
    public async Task ShareManyAsync_StorageLimit_Enforced_WhenUsePoliciesDisabled(SutProvider<CipherService> sutProvider,
        IEnumerable<CipherDetails> ciphers, Guid organizationId, List<Guid> collectionIds)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId)
            .Returns(new Organization
            {
                Id = organizationId,
                PlanType = PlanType.EnterpriseAnnually,
                UsePolicies = false,
                MaxStorageGb = 3,
                Storage = 3221225472 // 3 GB used, so 0 remaining
            });
        ciphers.FirstOrDefault().Attachments =
            "{\"attachment1\":{\"Size\":\"250\",\"FileName\":\"superCoolFile\","
            + "\"Key\":\"superCoolFile\",\"ContainerName\":\"testContainer\",\"Validated\":false}}";

        var cipherInfos = ciphers.Select(c => (c,
            (DateTime?)c.RevisionDate));
        var sharingUserId = ciphers.First().UserId.Value;

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.ShareManyAsync(cipherInfos, organizationId, collectionIds, sharingUserId)
        );
        Assert.Contains("Not enough storage available for this organization.", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceive().UpdateCiphersAsync(sharingUserId,
            Arg.Is<IEnumerable<Cipher>>(arg => !arg.Except(ciphers).Any()));
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAsync_WithPersonalCipherOwner_DeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = deletingUserId;
        cipherDetails.OrganizationId = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        await sutProvider.Sut.DeleteAsync(cipherDetails, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).DeleteAsync(cipherDetails);
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1).DeleteAttachmentsForCipherAsync(cipherDetails.Id);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_Deleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherDeleteAsync(cipherDetails, null);
    }



    [Theory]
    [BitAutoData]
    public async Task DeleteAsync_WithPersonalCipherBelongingToDifferentUser_ThrowsBadRequestException(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = Guid.NewGuid();
        cipherDetails.OrganizationId = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.DeleteAsync(cipherDetails, deletingUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default);
        await sutProvider.GetDependency<IAttachmentStorageService>().DidNotReceiveWithAnyArgs().DeleteAttachmentsForCipherAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs()
            .PushSyncCipherDeleteAsync(default, default);
    }


    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAsync_WithOrgAdminOverride_DeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        await sutProvider.Sut.DeleteAsync(cipherDetails, deletingUserId, true);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).DeleteAsync(cipherDetails);
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1).DeleteAttachmentsForCipherAsync(cipherDetails.Id);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_Deleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherDeleteAsync(cipherDetails, Arg.Any<ICollection<Guid>>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAsync_WithManagePermission_DeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = false;
        cipherDetails.Manage = true;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteAsync(cipherDetails, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).DeleteAsync(cipherDetails);
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1).DeleteAttachmentsForCipherAsync(cipherDetails.Id);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_Deleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherDeleteAsync(cipherDetails, Arg.Any<ICollection<Guid>>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAsync_WithoutManagePermission_ThrowsBadRequestException(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.DeleteAsync(cipherDetails, deletingUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default);
        await sutProvider.GetDependency<IAttachmentStorageService>().DidNotReceiveWithAnyArgs().DeleteAttachmentsForCipherAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs()
            .PushSyncCipherDeleteAsync(default, default);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteManyAsync_WithOrgAdminOverride_DeletesCiphers(
        Guid deletingUserId, List<Cipher> ciphers, Guid organizationId, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(ciphers);

        await sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId, organizationId, true);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteByIdsOrganizationIdAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), organizationId);
        foreach (var cipher in ciphers)
        {
            await sutProvider.GetDependency<IAttachmentStorageService>()
                .Received(1)
                .DeleteAttachmentsForCipherAsync(cipher.Id);
        }
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteManyAsync_WithPersonalCipherOwner_DeletesCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = deletingUserId;
            cipher.OrganizationId = null;
            cipher.Edit = true;
        }

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);

        await sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), deletingUserId);
        foreach (var cipher in ciphers)
        {
            await sutProvider.GetDependency<IAttachmentStorageService>()
                .Received(1)
                .DeleteAttachmentsForCipherAsync(cipher.Id);
        }
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteManyAsync_WithPersonalCipherBelongingToDifferentUser_DoesNotDeleteCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        var differentUserId = Guid.NewGuid();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = differentUserId;
            cipher.OrganizationId = null;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(new List<CipherDetails>());

        await sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }





    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteManyAsync_WithoutManagePermission_DoesNotDeleteCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = true;
            cipher.Manage = false;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        await sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId, organizationId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteManyAsync_WithManagePermission_DeletesCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = false;
            cipher.Manage = true;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        await sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId, organizationId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteManyAsync_WithOrgCipherNotFoundInCache_ThrowsNotFoundException(
        Guid deletingUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var targetOrgId = Guid.NewGuid();
        var orgIdNotInCache = Guid.NewGuid();
        var cipherDetailsNotInCache = new CipherDetails { Id = Guid.NewGuid(), OrganizationId = orgIdNotInCache, Manage = true };

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = targetOrgId;
            cipher.Manage = true;
        }

        var cipherIds = ciphers.Concat([cipherDetailsNotInCache]).Select(c => c.Id).ToArray();

        var allCiphers = ciphers.Concat([cipherDetailsNotInCache]).ToList();

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(allCiphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { targetOrgId, new OrganizationAbility { Id = targetOrgId, LimitItemDeletion = true } }
            });

        // Assert
        var exception = await Assert.ThrowsAsync<Exception>(() =>
             sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId));

        Assert.Contains("Cipher does not belong to the input organization.", exception.Message);

        await sutProvider.GetDependency<IOrganizationAbilityCacheService>()
             .Received(1)
             .GetOrganizationAbilitiesAsync(Arg.Is<IEnumerable<Guid>>(ids =>
                 ids.Contains(targetOrgId) &&
                 ids.Contains(orgIdNotInCache)));
    }

    [Theory]
    [BitAutoData]
    public async Task PurgeAsync_WithOrganizationId_DeletesCiphersAndAttachments(
        Organization org, List<Cipher> ciphers, SutProvider<CipherService> sutProvider)
    {
        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = org.Id;
            cipher.Attachments = JsonSerializer.Serialize(
                new Dictionary<string, CipherAttachment.MetaData> { { "attachment1", new CipherAttachment.MetaData() } });
        }

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(org.Id)
            .Returns(org);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(org.Id)
            .Returns(ciphers);

        await sutProvider.Sut.PurgeAsync(org.Id);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteByOrganizationIdAsync(org.Id);
        foreach (var cipher in ciphers)
        {
            await sutProvider.GetDependency<IAttachmentStorageService>()
                .Received(1)
                .DeleteAttachmentsForCipherAsync(cipher.Id);
        }
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationEventAsync(org, EventType.Organization_PurgedVault);
    }

    [Theory]
    [BitAutoData]
    public async Task PurgeAsync_SkipsAttachmentDeletionForCiphersInADefaultUserCollection(
        Organization org, Cipher defaultCollectionCipher, Cipher regularCipher, Collection defaultCollection,
        SutProvider<CipherService> sutProvider)
    {
        defaultCollection.Type = CollectionType.DefaultUserCollection;

        var attachments = JsonSerializer.Serialize(
            new Dictionary<string, CipherAttachment.MetaData> { { "attachment1", new CipherAttachment.MetaData() } });
        foreach (var cipher in new[] { defaultCollectionCipher, regularCipher })
        {
            cipher.OrganizationId = org.Id;
            cipher.Attachments = attachments;
        }

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(org.Id)
            .Returns(org);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(org.Id)
            .Returns(new List<Cipher> { defaultCollectionCipher, regularCipher });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(org.Id)
            .Returns(new List<Collection> { defaultCollection });
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(org.Id)
            .Returns(new List<CollectionCipher>
            {
                new() { CipherId = defaultCollectionCipher.Id, CollectionId = defaultCollection.Id },
            });

        await sutProvider.Sut.PurgeAsync(org.Id);

        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceive()
            .DeleteAttachmentsForCipherAsync(defaultCollectionCipher.Id);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .Received(1)
            .DeleteAttachmentsForCipherAsync(regularCipher.Id);
        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteByOrganizationIdAsync(org.Id);
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithPersonalCipherOwner_SoftDeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = deletingUserId;
        cipherDetails.OrganizationId = null;
        cipherDetails.DeletedDate = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        await sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId);

        Assert.NotNull(cipherDetails.DeletedDate);
        Assert.Equal(cipherDetails.RevisionDate, cipherDetails.DeletedDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpsertAsync(cipherDetails);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_SoftDeleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1).PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }



    [Theory]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithPersonalCipherBelongingToDifferentUser_ThrowsBadRequestException(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = Guid.NewGuid();
        cipherDetails.OrganizationId = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId));

        Assert.Contains("do not have permissions", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithAlreadySoftDeletedCipher_SkipsOperation(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        // Set up as personal cipher owned by the deleting user
        cipherDetails.UserId = deletingUserId;
        cipherDetails.OrganizationId = null;
        cipherDetails.DeletedDate = DateTime.UtcNow.AddDays(-1);

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        await sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceive().UpsertAsync(Arg.Any<Cipher>());
        await sutProvider.GetDependency<IEventService>().DidNotReceive().LogCipherEventAsync(Arg.Any<Cipher>(), Arg.Any<EventType>());
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceive().PushSyncCipherUpdateAsync(Arg.Any<Cipher>(), Arg.Any<IEnumerable<Guid>>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithOrgAdminOverride_SoftDeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.DeletedDate = null;

        await sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId, true);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpsertAsync(cipherDetails);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_SoftDeleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1).PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithManagePermission_SoftDeletesCipher(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.DeletedDate = null;
        cipherDetails.Edit = false;
        cipherDetails.Manage = true;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId);

        Assert.NotNull(cipherDetails.DeletedDate);
        Assert.Equal(cipherDetails.RevisionDate, cipherDetails.DeletedDate);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).UpsertAsync(cipherDetails);
        await sutProvider.GetDependency<IEventService>().Received(1).LogCipherEventAsync(cipherDetails, EventType.Cipher_SoftDeleted);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1).PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteAsync_WithoutManagePermission_ThrowsBadRequestException(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.DeletedDate = null;
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventAsync(default, default);
        await sutProvider.GetDependency<ICipherSyncPushService>().DidNotReceiveWithAnyArgs().PushSyncCipherUpdateAsync(default, default);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_WithOrgAdminOverride_SoftDeletesCiphers(
        Guid deletingUserId, List<Cipher> ciphers, Guid organizationId, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(ciphers);

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, organizationId, true);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .SoftDeleteByIdsOrganizationIdAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), organizationId);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_WithPersonalCipherOwner_SoftDeletesCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = deletingUserId;
            cipher.OrganizationId = null;
            cipher.Edit = true;
            cipher.DeletedDate = null;
        }

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, null, false);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .SoftDeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_WithPersonalCipherBelongingToDifferentUser_DoesNotDeleteCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        var differentUserId = Guid.NewGuid();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = differentUserId;
            cipher.OrganizationId = null;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(new List<CipherDetails>());

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, null, false);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .SoftDeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_WithoutManagePermission_DoesNotDeleteCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = true;
            cipher.Manage = false;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, organizationId, false);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .SoftDeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_WithManagePermission_SoftDeletesCiphers(
        Guid deletingUserId, List<CipherDetails> ciphers, User user, SutProvider<CipherService> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organizationId;
            cipher.Edit = false;
            cipher.Manage = true;
            cipher.DeletedDate = null;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);
        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                {
                    organizationId, new OrganizationAbility
                    {
                        Id = organizationId,
                        LimitItemDeletion = true
                    }
                }
            });

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, organizationId, false);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .SoftDeleteAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == cipherIds.Count() &&
                ids.All(id => cipherIds.Contains(id))), deletingUserId);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogCipherEventsAsync(Arg.Any<IEnumerable<Tuple<Cipher, EventType, DateTime?>>>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncCiphers && n.TargetId == deletingUserId));
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteAsync_CallsMarkAsCompleteByCipherIds(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.UserId = deletingUserId;
        cipherDetails.OrganizationId = null;
        cipherDetails.DeletedDate = null;

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });

        await sutProvider.Sut.SoftDeleteAsync(cipherDetails, deletingUserId);

        await sutProvider.GetDependency<ISecurityTaskRepository>()
            .Received(1)
            .MarkAsCompleteByCipherIds(Arg.Is<IEnumerable<Guid>>(ids =>
                ids.Count() == 1 && ids.First() == cipherDetails.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task SoftDeleteManyAsync_CallsMarkAsCompleteByCipherIds(
        Guid deletingUserId, List<CipherDetails> ciphers, SutProvider<CipherService> sutProvider)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();

        foreach (var cipher in ciphers)
        {
            cipher.UserId = deletingUserId;
            cipher.OrganizationId = null;
            cipher.Edit = true;
            cipher.DeletedDate = null;
        }

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(new User
            {
                Id = deletingUserId,
            });
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(deletingUserId)
            .Returns(ciphers);

        await sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, null, false);

        await sutProvider.GetDependency<ISecurityTaskRepository>()
            .Received(1)
            .MarkAsCompleteByCipherIds(Arg.Is<IEnumerable<Guid>>(ids =>
                ids.Count() == cipherIds.Length && ids.All(id => cipherIds.Contains(id))));
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_UserWithOrgGrantedPremium_UsesStorageFromPricingClient(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        var stream = new MemoryStream(new byte[100]);
        var fileName = "test.txt";
        var key = "test-key";

        // Setup cipher with user ownership
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        // Setup user WITHOUT personal premium (Premium = false), but with org-granted premium access
        var user = new User
        {
            Id = savingUserId,
            Premium = false, // User does not have personal premium
            MaxStorageGb = null, // No personal storage allocation
            Storage = 0 // No storage used yet
        };

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        // User has premium access through their organization
        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        // Mock GlobalSettings to indicate cloud (not self-hosted)
        sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>().SelfHosted = false;

        // Mock the PricingClient to return a premium plan with 1 GB of storage
        var premiumPlan = new Plan
        {
            Name = "Premium",
            Available = true,
            Seat = new Purchasable { StripePriceId = "price_123", Price = 10, Provided = 1 },
            Storage = new Purchasable { StripePriceId = "price_456", Price = 4, Provided = 1 }
        };
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(premiumPlan);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, Arg.Any<CipherAttachment.MetaData>(), Arg.Any<long>())
            .Returns((true, 100L));

        sutProvider.GetDependency<ICipherRepository>()
            .UpdateAttachmentAsync(Arg.Any<CipherAttachment>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<ICipherRepository>()
            .ReplaceAsync(Arg.Any<CipherDetails>())
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.CreateAttachmentAsync(cipher, stream, fileName, key, 100, savingUserId, false, cipher.RevisionDate);

        // Assert - PricingClient was called to get the premium plan storage
        await sutProvider.GetDependency<IPricingClient>().Received(1).GetAvailablePremiumPlan();

        // Assert - Attachment was uploaded successfully
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1)
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>());
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_UserWithOrgGrantedPremium_ExceedsStorage_ThrowsBadRequest(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        var stream = new MemoryStream(new byte[100]);
        var fileName = "test.txt";
        var key = "test-key";

        // Setup cipher with user ownership
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        // Setup user WITHOUT personal premium, with org-granted access, but storage is full
        var user = new User
        {
            Id = savingUserId,
            Premium = false,
            MaxStorageGb = null,
            Storage = 1073741824 // 1 GB already used (equals the provided storage)
        };

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>().SelfHosted = false;

        // Premium plan provides 1 GB of storage
        var premiumPlan = new Plan
        {
            Name = "Premium",
            Available = true,
            Seat = new Purchasable { StripePriceId = "price_123", Price = 10, Provided = 1 },
            Storage = new Purchasable { StripePriceId = "price_456", Price = 4, Provided = 1 }
        };
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(premiumPlan);

        // Act & Assert - Should throw because storage is full
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.CreateAttachmentAsync(cipher, stream, fileName, key, 100, savingUserId, false, cipher.RevisionDate));
        Assert.Contains("Not enough storage available", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_UserWithOrgGrantedPremium_SelfHosted_UsesConstantStorage(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        var stream = new MemoryStream(new byte[100]);
        var fileName = "test.txt";
        var key = "test-key";

        // Setup cipher with user ownership
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        // Setup user WITHOUT personal premium, but with org-granted premium access
        var user = new User
        {
            Id = savingUserId,
            Premium = false,
            MaxStorageGb = null,
            Storage = 0
        };

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        // Mock GlobalSettings to indicate self-hosted
        sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>().SelfHosted = true;

        sutProvider.GetDependency<IAttachmentStorageService>()
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, Arg.Any<CipherAttachment.MetaData>(), Arg.Any<long>())
            .Returns((true, 100L));

        sutProvider.GetDependency<ICipherRepository>()
            .UpdateAttachmentAsync(Arg.Any<CipherAttachment>())
            .Returns(Task.CompletedTask);

        sutProvider.GetDependency<ICipherRepository>()
            .ReplaceAsync(Arg.Any<CipherDetails>())
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.CreateAttachmentAsync(cipher, stream, fileName, key, 100, savingUserId, false, cipher.RevisionDate);

        // Assert - PricingClient should NOT be called for self-hosted
        await sutProvider.GetDependency<IPricingClient>().DidNotReceive().GetAvailablePremiumPlan();

        // Assert - Attachment was uploaded successfully
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1)
            .UploadNewAttachmentAsync(Arg.Any<Stream>(), cipher, Arg.Any<CipherAttachment.MetaData>());
    }

    private async Task AssertNoActionsAsync(SutProvider<CipherService> sutProvider)
    {
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetManyOrganizationDetailsByOrganizationIdAsync(default);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().RestoreByIdsOrganizationIdAsync(default, default);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().RestoreByIdsOrganizationIdAsync(default, default);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().RestoreAsync(default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogCipherEventsAsync(default);
        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceive().PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task UploadFileForExistingAttachmentAsync_ReadOnlyUser_ThrowsBadRequest(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;

        var attachment = new CipherAttachment.MetaData
        {
            Size = 100,
            FileName = "test.txt",
            Validated = false,
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(false);

        using var stream = new MemoryStream(new byte[100]);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UploadFileForExistingAttachmentAsync(stream, cipher, attachment, savingUserId, false));
        Assert.Equal("You do not have permissions to edit this.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UploadFileForExistingAttachmentAsync_ValidatedAttachment_ThrowsBadRequestAndDoesNotTouchAttachment(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;

        var attachment = new CipherAttachment.MetaData
        {
            AttachmentId = "attachment-id",
            Size = 2 * 1024 * 1024,
            FileName = "test.txt",
            Validated = true,
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(true);

        using var stream = new MemoryStream(new byte[1]);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UploadFileForExistingAttachmentAsync(stream, cipher, attachment, savingUserId, false));
        Assert.Equal("Cipher attachment has already been uploaded.", exception.Message);

        await sutProvider.GetDependency<IAttachmentStorageService>().DidNotReceiveWithAnyArgs()
            .UploadNewAttachmentAsync(default!, default!, default!);
        await sutProvider.GetDependency<IAttachmentStorageService>().DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default!);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default!);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogCipherEventAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task UploadFileForExistingAttachmentAsync_PendingAttachmentSizeMismatch_DeletesAttachment(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;

        var attachment = new CipherAttachment.MetaData
        {
            AttachmentId = "attachment-id",
            Size = 2 * 1024 * 1024,
            FileName = "test.txt",
            Validated = false,
        };
        cipher.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachment.AttachmentId, attachment }
        });

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(cipher.OrganizationId.Value)
            .Returns(new Organization { Id = cipher.OrganizationId.Value, MaxStorageGb = 1, Storage = 0 });
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, attachment, Arg.Any<long>())
            .Returns((false, 1L));

        using var stream = new MemoryStream(new byte[1]);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UploadFileForExistingAttachmentAsync(stream, cipher, attachment, savingUserId, false));
        Assert.Equal("File received does not match expected file length.", exception.Message);

        await sutProvider.GetDependency<ICipherRepository>().Received(1)
            .DeleteAttachmentAsync(cipher.Id, attachment.AttachmentId);
        await sutProvider.GetDependency<IAttachmentStorageService>().Received(1)
            .DeleteAttachmentAsync(cipher.Id, attachment);
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_SizeMismatch_DeletesAttachmentRecord(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(cipher.OrganizationId.Value)
            .Returns(new Organization { Id = cipher.OrganizationId.Value, MaxStorageGb = 1, Storage = 0 });
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, Arg.Any<CipherAttachment.MetaData>(), Arg.Any<long>())
            .Returns((false, 1L));

        using var stream = new MemoryStream(new byte[100]);

        await Assert.ThrowsAsync<Exception>(
            () => sutProvider.Sut.CreateAttachmentAsync(cipher, stream, "test.txt", "key", 100, savingUserId));

        await sutProvider.GetDependency<ICipherRepository>().Received(1)
            .DeleteAttachmentAsync(cipher.Id, Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task CreateAttachmentAsync_Success_PersistsAttachmentAsValidated(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;
        cipher.Attachments = null;

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(cipher.OrganizationId.Value)
            .Returns(new Organization { Id = cipher.OrganizationId.Value, MaxStorageGb = 1, Storage = 0 });
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, Arg.Any<CipherAttachment.MetaData>(), Arg.Any<long>())
            .Returns((true, 100L));

        using var stream = new MemoryStream(new byte[100]);

        await sutProvider.Sut.CreateAttachmentAsync(cipher, stream, "test.txt", "key", 100, savingUserId);

        await sutProvider.GetDependency<ICipherRepository>().Received(1)
            .ReplaceAsync(Arg.Is<CipherDetails>(c =>
                c.GetAttachments().Count == 1 && c.GetAttachments().Values.All(a => a.Validated)));
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherAttachmentFile_ValidatedAttachmentSizeMismatch_ReturnsFalseAndDoesNotDelete(
        SutProvider<CipherService> sutProvider, CipherDetails cipher)
    {
        var attachment = new CipherAttachment.MetaData
        {
            AttachmentId = "attachment-id",
            Size = 2 * 1024 * 1024,
            FileName = "test.txt",
            Validated = true,
        };

        sutProvider.GetDependency<IAttachmentStorageService>()
            .ValidateFileAsync(cipher, attachment, Arg.Any<long>())
            .Returns((false, 1L));

        var result = await sutProvider.Sut.ValidateCipherAttachmentFile(cipher, attachment);

        Assert.False(result);
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default!);
        await sutProvider.GetDependency<IAttachmentStorageService>().DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default!);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogCipherEventAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherEditForAttachmentAsync_ReadOnlyUser_ThrowsBadRequest(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(false);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateCipherEditForAttachmentAsync(cipher, savingUserId, false, 100));
        Assert.Equal("You do not have permissions to edit this.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherEditForAttachmentAsync_OrgAdmin_BypassesEditCheck(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        cipher.OrganizationId = Guid.NewGuid();
        cipher.UserId = null;

        sutProvider.GetDependency<ICipherRepository>()
            .GetCanEditByIdAsync(savingUserId, cipher.Id)
            .Returns(false);

        var organization = new Organization
        {
            Id = cipher.OrganizationId.Value,
            MaxStorageGb = 100
        };
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(cipher.OrganizationId.Value)
            .Returns(organization);

        await sutProvider.Sut.ValidateCipherEditForAttachmentAsync(cipher, savingUserId, true, 100);

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceive()
            .GetCanEditByIdAsync(savingUserId, cipher.Id);
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherEditForAttachmentAsync_ZeroRequestLength_ThrowsBadRequest(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId)
    {
        cipher.UserId = savingUserId;

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateCipherEditForAttachmentAsync(cipher, savingUserId, true, 0));
        Assert.Equal("No data to attach.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherEditForAttachmentAsync_UserWithEditPermission_Succeeds(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, User user)
    {
        cipher.UserId = savingUserId;
        cipher.OrganizationId = null;

        user.Id = savingUserId;
        user.Premium = true;
        user.MaxStorageGb = 1;
        user.Storage = 0;

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(savingUserId)
            .Returns(user);

        sutProvider.GetDependency<IUserService>()
            .CanAccessPremium(user)
            .Returns(true);

        await sutProvider.Sut.ValidateCipherEditForAttachmentAsync(cipher, savingUserId, false, 100);
    }


    [Theory, BitAutoData]
    public async Task GetAttachmentDownloadDataAsync_NullCipher_ThrowsNotFoundException(
    string attachmentId, SutProvider<CipherService> sutProvider)
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetAttachmentDownloadDataAsync(null, attachmentId));
    }

    [Theory, BitAutoData]
    public async Task GetAttachmentDownloadDataAsync_AttachmentNotFound_ThrowsNotFoundException(
        SutProvider<CipherService> sutProvider)
    {
        var cipher = new Cipher { Id = Guid.NewGuid(), Attachments = null };

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetAttachmentDownloadDataAsync(cipher, "nonexistent"));
    }

    [Theory, BitAutoData]
    public async Task GetAttachmentDownloadDataAsync_ReturnsUrlFromStorageService(
        SutProvider<CipherService> sutProvider)
    {
        var cipherId = Guid.NewGuid();
        var attachmentId = Guid.NewGuid().ToString();
        var expectedUrl = "https://example.com/download?token=abc";

        var metaData = new CipherAttachment.MetaData
        {
            AttachmentId = attachmentId,
            FileName = "test.txt",
            Size = 100,
        };

        var cipher = new Cipher
        {
            Id = cipherId,
            Attachments = System.Text.Json.JsonSerializer.Serialize(
                new Dictionary<string, CipherAttachment.MetaData> { { attachmentId, metaData } }),
        };

        sutProvider.GetDependency<IAttachmentStorageService>()
            .GetAttachmentDownloadUrlAsync(cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns(expectedUrl);

        var result = await sutProvider.Sut.GetAttachmentDownloadDataAsync(cipher, attachmentId);

        Assert.Equal(expectedUrl, result.Url);
        Assert.Equal(attachmentId, result.Id);
    }

    [Theory, BitAutoData]
    public async Task DeleteAttachmentsForOrganizationAsync_OnlyDeletesAttachmentsForCiphersWithAttachments(
        SutProvider<CipherService> sutProvider,
        Guid organizationId,
        List<Cipher> ciphersWithAttachments,
        List<Cipher> ciphersWithoutAttachments)
    {
        foreach (var cipher in ciphersWithAttachments)
        {
            cipher.Attachments = JsonSerializer.Serialize(
                new Dictionary<string, CipherAttachment.MetaData> { { "attachment1", new CipherAttachment.MetaData() } });
        }

        foreach (var cipher in ciphersWithoutAttachments)
        {
            cipher.Attachments = null;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(ciphersWithAttachments.Concat(ciphersWithoutAttachments).ToList());

        await sutProvider.Sut.DeleteAttachmentsForOrganizationAsync(organizationId);

        foreach (var cipher in ciphersWithAttachments)
        {
            await sutProvider.GetDependency<IAttachmentStorageService>()
                .Received(1)
                .DeleteAttachmentsForCipherAsync(cipher.Id);
        }

        foreach (var cipher in ciphersWithoutAttachments)
        {
            await sutProvider.GetDependency<IAttachmentStorageService>()
                .DidNotReceive()
                .DeleteAttachmentsForCipherAsync(cipher.Id);
        }
    }

    [Theory, BitAutoData]
    public async Task DeleteAttachmentsForOrganizationAsync_ExcludeDefaultUserCollectionCiphers_SkipsCiphersInADefaultCollection(
        SutProvider<CipherService> sutProvider,
        Guid organizationId,
        Collection defaultCollection,
        Collection sharedCollection,
        Cipher defaultOnlyCipher,
        Cipher mixedMembershipCipher,
        Cipher sharedOnlyCipher)
    {
        defaultCollection.Type = CollectionType.DefaultUserCollection;
        sharedCollection.Type = CollectionType.SharedCollection;

        var attachments = JsonSerializer.Serialize(
            new Dictionary<string, CipherAttachment.MetaData> { { "attachment1", new CipherAttachment.MetaData() } });
        foreach (var cipher in new[] { defaultOnlyCipher, mixedMembershipCipher, sharedOnlyCipher })
        {
            cipher.Attachments = attachments;
        }

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<Cipher> { defaultOnlyCipher, mixedMembershipCipher, sharedOnlyCipher });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<Collection> { defaultCollection, sharedCollection });
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<CollectionCipher>
            {
                new() { CipherId = defaultOnlyCipher.Id, CollectionId = defaultCollection.Id },
                new() { CipherId = mixedMembershipCipher.Id, CollectionId = defaultCollection.Id },
                new() { CipherId = mixedMembershipCipher.Id, CollectionId = sharedCollection.Id },
                new() { CipherId = sharedOnlyCipher.Id, CollectionId = sharedCollection.Id },
            });

        await sutProvider.Sut.DeleteAttachmentsForOrganizationAsync(organizationId, excludeDefaultUserCollectionCiphers: true);

        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceive()
            .DeleteAttachmentsForCipherAsync(defaultOnlyCipher.Id);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceive()
            .DeleteAttachmentsForCipherAsync(mixedMembershipCipher.Id);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .Received(1)
            .DeleteAttachmentsForCipherAsync(sharedOnlyCipher.Id);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAttachmentAsync_WithLimitItemDeletionEnabled_WithEditPermissionOnly_ThrowsBadRequest(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;
        const string attachmentId = "attachment-id";
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, new CipherAttachment.MetaData { AttachmentId = attachmentId } }
        });

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.DeleteAttachmentAsync(cipherDetails, attachmentId, deletingUserId));

        Assert.Contains("do not have permissions", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAttachmentAsync_WithLimitItemDeletionEnabled_WithManagePermission_DeletesAttachment(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = false;
        cipherDetails.Manage = true;
        const string attachmentId = "attachment-id";
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, new CipherAttachment.MetaData { AttachmentId = attachmentId } }
        });

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteAttachmentAsync(cipherDetails, attachmentId, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAttachmentAsync(cipherDetails.Id, attachmentId);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAttachmentAsync_WithLimitItemDeletionDisabled_WithEditPermission_DeletesAttachment(
        Guid deletingUserId, CipherDetails cipherDetails, User user, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;
        const string attachmentId = "attachment-id";
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, new CipherAttachment.MetaData { AttachmentId = attachmentId } }
        });

        sutProvider.GetDependency<IUserService>()
            .GetUserByIdAsync(deletingUserId)
            .Returns(user);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility
            {
                Id = cipherDetails.OrganizationId.Value,
                LimitItemDeletion = false
            });

        await sutProvider.Sut.DeleteAttachmentAsync(cipherDetails, attachmentId, deletingUserId);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAttachmentAsync(cipherDetails.Id, attachmentId);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAttachmentAsync_WithLimitItemDeletionEnabled_AsOrgAdmin_DeletesAttachment(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Edit = false;
        cipherDetails.Manage = false;
        const string attachmentId = "attachment-id";
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, new CipherAttachment.MetaData { AttachmentId = attachmentId } }
        });

        await sutProvider.Sut.DeleteAttachmentAsync(cipherDetails, attachmentId, deletingUserId, orgAdmin: true);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteAttachmentAsync(cipherDetails.Id, attachmentId);
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public async Task DeleteAttachmentAsync_AsOrgAdmin_ReplacesWithPlainCipher_PreservingArchives(
        Guid deletingUserId, CipherDetails cipherDetails, SutProvider<CipherService> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();
        cipherDetails.Archives = "{\"archived\":true}";
        const string attachmentId = "attachment-id";
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, new CipherAttachment.MetaData { AttachmentId = attachmentId } }
        });

        await sutProvider.Sut.DeleteAttachmentAsync(cipherDetails, attachmentId, deletingUserId, orgAdmin: true);

        // Cipher_Update only accepts Cipher's own properties and Dapper builds its parameters from
        // the runtime type, so the org admin path must not hand a CipherDetails to this overload.
        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<Cipher>(c => c.GetType() == typeof(Cipher) && c.Archives == cipherDetails.Archives));
        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<CipherDetails>());
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_CipherInAnotherUsersDefaultCollection_ThrowsNotFound(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection defaultCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        defaultCollection.Type = CollectionType.DefaultUserCollection;

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipher.Id)
            .Returns(cipher);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { defaultCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { defaultCollection });
        // The target collections are not default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(targetCollectionIds)))
            .Returns(new List<Collection>());
        // The acting user owns no default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId));
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_CipherInOwnDefaultCollection_DoesNotThrow(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection defaultCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        defaultCollection.Type = CollectionType.DefaultUserCollection;

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipher.Id)
            .Returns(cipher);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { defaultCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { defaultCollection });
        // The acting user owns the default collection the cipher lives in.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = defaultCollection.Id, Type = CollectionType.DefaultUserCollection }
            });

        await sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId);
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_AddingCipherAlreadyInSharedCollection_DoesNotThrow(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection foreignDefaultCollection,
        Collection sharedCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        foreignDefaultCollection.Type = CollectionType.DefaultUserCollection;
        sharedCollection.Type = CollectionType.SharedCollection;

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipher.Id)
            .Returns(cipher);
        // The cipher already lives in a shared collection alongside another member's default collection.
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { foreignDefaultCollection.Id, sharedCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { foreignDefaultCollection, sharedCollection });
        // The target collections are not default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(targetCollectionIds)))
            .Returns(new List<Collection>());

        await sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId);
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_AddingToAnotherUsersDefaultCollection_ThrowsNotFound(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Guid cipherId,
        Collection foreignDefaultCollection)
    {
        foreignDefaultCollection.Type = CollectionType.DefaultUserCollection;
        var targetCollectionIds = new[] { foreignDefaultCollection.Id };

        // The requested (added) collection is another member's default collection.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { foreignDefaultCollection });
        // The acting user owns no default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipherId }, userId));

        // Rejected from the target collections alone, before any cipher is loaded.
        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_AddingToOwnDefaultCollection_DoesNotThrow(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection ownDefaultCollection)
    {
        cipher.OrganizationId = Guid.NewGuid();
        ownDefaultCollection.Type = CollectionType.DefaultUserCollection;
        var targetCollectionIds = new[] { ownDefaultCollection.Id };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipher.Id)
            .Returns(cipher);
        // The cipher is not in any collection yet.
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid>());
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(targetCollectionIds)))
            .Returns(new List<Collection> { ownDefaultCollection });
        // The acting user owns the requested default collection.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = ownDefaultCollection.Id, Type = CollectionType.DefaultUserCollection }
            });

        await sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId);
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_RemovingAnotherUsersDefaultCollection_ThrowsNotFound(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection defaultCollection)
    {
        defaultCollection.Type = CollectionType.DefaultUserCollection;
        var targetCollectionIds = new[] { defaultCollection.Id };

        // The requested (removed) collection is another member's default collection.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { defaultCollection });
        // The acting user owns no default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId, removeCollections: true));
    }

    [Theory, BitAutoData]
    public async Task ValidateBulkCollectionAssignmentAsync_RemovingSharedCollection_DoesNotThrow(
        SutProvider<CipherService> sutProvider,
        Guid userId,
        Cipher cipher,
        Collection sharedCollection)
    {
        cipher.OrganizationId = Guid.NewGuid();
        sharedCollection.Type = CollectionType.SharedCollection;
        var targetCollectionIds = new[] { sharedCollection.Id };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipher.Id)
            .Returns(cipher);
        // The requested (removed) collection is shared, not a default collection, so removal is allowed
        // even though the cipher may also live in another member's default collection.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { sharedCollection });

        await sutProvider.Sut.ValidateBulkCollectionAssignmentAsync(targetCollectionIds, new[] { cipher.Id }, userId, removeCollections: true);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_OrgAdmin_CipherOnlyInAnotherUsersDefaultCollection_ThrowsNotFound(
        SutProvider<CipherService> sutProvider,
        Guid savingUserId,
        Cipher cipher,
        Collection foreignDefaultCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        foreignDefaultCollection.Type = CollectionType.DefaultUserCollection;

        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { foreignDefaultCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { foreignDefaultCollection });
        // The saving user owns no default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(savingUserId)
            .Returns(new List<CollectionDetails>());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.SaveCollectionsAsync(cipher, targetCollectionIds, savingUserId, true));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateCollectionsForAdminAsync(default, default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_CipherOnlyInAnotherUsersDefaultCollection_ThrowsNotFound(
        SutProvider<CipherService> sutProvider,
        Guid savingUserId,
        Cipher cipher,
        Collection foreignDefaultCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        foreignDefaultCollection.Type = CollectionType.DefaultUserCollection;

        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { foreignDefaultCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { foreignDefaultCollection });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(savingUserId)
            .Returns(new List<CollectionDetails>());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.SaveCollectionsAsync(cipher, targetCollectionIds, savingUserId, false));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateCollectionsAsync(default, default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_OrgAdmin_CipherAlsoInSharedCollection_UpdatesCollections(
        SutProvider<CipherService> sutProvider,
        Guid savingUserId,
        Cipher cipher,
        Collection foreignDefaultCollection,
        Collection sharedCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        foreignDefaultCollection.Type = CollectionType.DefaultUserCollection;
        sharedCollection.Type = CollectionType.SharedCollection;

        // The cipher already lives in a shared collection alongside another member's default collection.
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { foreignDefaultCollection.Id, sharedCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { foreignDefaultCollection, sharedCollection });

        PassesCollectionChangesThrough(sutProvider);

        await sutProvider.Sut.SaveCollectionsAsync(cipher, targetCollectionIds, savingUserId, true);

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .Received(1)
            .UpdateCollectionsForAdminAsync(cipher.Id, cipher.OrganizationId.Value, targetCollectionIds);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_OrgAdmin_UnassignedCipher_UpdatesCollections(
        SutProvider<CipherService> sutProvider,
        Guid savingUserId,
        Cipher cipher,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid>());
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection>());

        PassesCollectionChangesThrough(sutProvider);

        await sutProvider.Sut.SaveCollectionsAsync(cipher, targetCollectionIds, savingUserId, true);

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .Received(1)
            .UpdateCollectionsForAdminAsync(cipher.Id, cipher.OrganizationId.Value, targetCollectionIds);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_OrgAdmin_CipherInOwnDefaultCollection_UpdatesCollections(
        SutProvider<CipherService> sutProvider,
        Guid savingUserId,
        Cipher cipher,
        Collection ownDefaultCollection,
        List<Guid> targetCollectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        ownDefaultCollection.Type = CollectionType.DefaultUserCollection;

        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetCollectionIdsByCipherIdAsync(cipher.Id)
            .Returns(new List<Guid> { ownDefaultCollection.Id });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection> { ownDefaultCollection });
        // The saving user owns the default collection the cipher lives in.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(savingUserId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = ownDefaultCollection.Id, Type = CollectionType.DefaultUserCollection }
            });

        PassesCollectionChangesThrough(sutProvider);

        await sutProvider.Sut.SaveCollectionsAsync(cipher, targetCollectionIds, savingUserId, true);

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .Received(1)
            .UpdateCollectionsForAdminAsync(cipher.Id, cipher.OrganizationId.Value, targetCollectionIds);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_AdminCreateInAnotherUsersDefaultCollection_ThrowsAndDoesNotCreate(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, Collection foreignDefaultCollection)
    {
        var collectionIds = ArrangeAdminCreate(sutProvider, cipher, foreignDefaultCollection, CollectionType.DefaultUserCollection);
        // The saving user owns no default collections.
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(savingUserId)
            .Returns(new List<CollectionDetails>());

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.SaveAsync(
            cipher, savingUserId, null, collectionIds, skipPermissionCheck: true, limitCollectionScope: false));

        // A generic permission message, so the response reveals nothing about the collection.
        Assert.Equal("You do not have permissions to edit this.", exception.Message);
        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().CreateAsync(default(Cipher)!, default(IEnumerable<Guid>)!);
        await sutProvider.GetDependency<ICipherSyncPushService>()
            .DidNotReceiveWithAnyArgs().PushSyncCipherCreateAsync(default!, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_AdminCreateInOwnDefaultCollection_Creates(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, Collection ownDefaultCollection)
    {
        var collectionIds = ArrangeAdminCreate(sutProvider, cipher, ownDefaultCollection, CollectionType.DefaultUserCollection);
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(savingUserId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = ownDefaultCollection.Id, Type = CollectionType.DefaultUserCollection }
            });

        await sutProvider.Sut.SaveAsync(
            cipher, savingUserId, null, collectionIds, skipPermissionCheck: true, limitCollectionScope: false);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).CreateAsync(cipher, collectionIds);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_AdminCreateInSharedCollection_CreatesWithoutOwnershipLookup(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, Collection sharedCollection)
    {
        var collectionIds = ArrangeAdminCreate(sutProvider, cipher, sharedCollection, CollectionType.SharedCollection);

        await sutProvider.Sut.SaveAsync(
            cipher, savingUserId, null, collectionIds, skipPermissionCheck: true, limitCollectionScope: false);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).CreateAsync(cipher, collectionIds);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_AdminCreateWithDefaultCollectionFromAnotherOrganization_IgnoresIt(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, Collection otherOrgDefaultCollection)
    {
        var collectionIds = ArrangeAdminCreate(sutProvider, cipher, otherOrgDefaultCollection, CollectionType.DefaultUserCollection);
        // Collections outside the organization are ignored so the error cannot reveal anything about another organization.
        otherOrgDefaultCollection.OrganizationId = Guid.NewGuid();

        await sutProvider.Sut.SaveAsync(
            cipher, savingUserId, null, collectionIds, skipPermissionCheck: true, limitCollectionScope: false);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).CreateAsync(cipher, collectionIds);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_UserScopedCreate_DoesNotCheckDefaultCollections(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, Collection collection)
    {
        // The user-scoped create sproc already limits collections to those the user can access.
        var collectionIds = ArrangeAdminCreate(sutProvider, cipher, collection, CollectionType.DefaultUserCollection);

        await sutProvider.Sut.SaveAsync(cipher, savingUserId, null, collectionIds, skipPermissionCheck: true);

        Assert.Equal(savingUserId, cipher.UserId);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).CreateAsync(cipher, collectionIds);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByManyIdsAsync(default!);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    private static List<Guid> ArrangeAdminCreate(
        SutProvider<CipherService> sutProvider, Cipher cipher, Collection collection, CollectionType collectionType)
    {
        cipher.Id = default;
        cipher.UserId = null;
        cipher.OrganizationId = Guid.NewGuid();
        collection.OrganizationId = cipher.OrganizationId.Value;
        collection.Type = collectionType;
        var collectionIds = new List<Guid> { collection.Id };
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(collectionIds)
            .Returns(new List<Collection> { collection });
        return collectionIds;
    }

    /// <summary>
    /// Makes the leasing bypass audit run the collection write it wraps, as the open-source default does.
    /// </summary>
    private static void PassesCollectionChangesThrough(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ILeasingBypassAudit>()
            .AuditCollectionChangeAsync(default, default, default!, default!)
            .ReturnsForAnyArgs(ci => ci.ArgAt<Func<Task>>(3)());

    private static void RefusesMutation(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateAsync(Arg.Any<Guid>(), Arg.Any<Cipher>())
            .ThrowsAsync(new NotFoundException());

    private static void RefusesBulkMutation(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateManyAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Cipher>>())
            .ThrowsAsync(new NotFoundException());

    private static void RefusesAdminMutation(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateAsAdminAsync(Arg.Any<Guid>(), Arg.Any<Cipher>())
            .ThrowsAsync(new NotFoundException());

    private static void RefusesAdminBulkMutation(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateManyAsAdminAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<IEnumerable<Cipher>>())
            .ThrowsAsync(new NotFoundException());

    private static void OwnsPersonalCipher(SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid userId)
    {
        cipher.UserId = userId;
        cipher.OrganizationId = null;
        cipher.Edit = true;
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(userId).Returns(new User { Id = userId });
    }

    private static ICipherLeaseGate DidNotGate(SutProvider<CipherService> sutProvider) =>
        sutProvider.GetDependency<ICipherLeaseGate>().DidNotReceiveWithAnyArgs();

    [Theory, BitAutoData]
    public async Task SaveAsync_GatedCipher_ThrowsAndDoesNotPersist(
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        // A personal cipher clears the edit-permission check, so the gate is the only thing left to refuse.
        cipher.OrganizationId = null;
        var savingUserId = cipher.UserId!.Value;
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.SaveAsync(cipher, savingUserId, null));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().ReplaceAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_NewCipher_DoesNotConsultTheGate(
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        // A cipher that does not exist yet is in no collection, so no rule can govern it.
        cipher.Id = default;
        cipher.OrganizationId = null;

        await sutProvider.Sut.SaveAsync(cipher, cipher.UserId!.Value, null);

        await DidNotGate(sutProvider).EnsureCanMutateAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_SkipPermissionCheck_TakesTheAdminDecision(
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        // skipPermissionCheck marks an admin save, which reaches the cipher through org-wide permissions.
        cipher.OrganizationId = Guid.NewGuid();
        RefusesAdminMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SaveAsync(cipher, cipher.UserId!.Value, null, skipPermissionCheck: true));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().ReplaceAsync(default!);
        await DidNotGate(sutProvider).EnsureCanMutateAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveDetailsAsync_GatedCipher_ThrowsAndDoesNotPersist(
        SutProvider<CipherService> sutProvider, CipherDetails cipher)
    {
        cipher.OrganizationId = null;
        var savingUserId = cipher.UserId!.Value;
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SaveDetailsAsync(cipher, savingUserId, null));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().ReplaceAsync(default(CipherDetails)!);
    }

    [Theory, BitAutoData]
    public async Task SaveDetailsAsync_PartialShapedWrite_RefusedBeforeTheLeaseGateAndNotPersisted(
        SutProvider<CipherService> sutProvider, CipherDetails cipher)
    {
        // The guard's 400 explains the refusal; the gate's 404 would not.
        cipher.OrganizationId = null;
        RefusesMutation(sutProvider);
        sutProvider.GetDependency<IPartialCipherWriteGuard>()
            .EnsureNotPartialShapedAsync(cipher)
            .ThrowsAsync(new BadRequestException("partial-shaped"));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SaveDetailsAsync(cipher, cipher.UserId!.Value, null));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().ReplaceAsync(default(CipherDetails)!);
    }

    [Theory, BitAutoData]
    public async Task SaveAsync_SkipPermissionCheck_StillConsultsThePartialGuard(
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        // Admin saves skip the lease gate, not the partial-shape check.
        cipher.OrganizationId = null;

        await sutProvider.Sut.SaveAsync(cipher, cipher.UserId!.Value, null, skipPermissionCheck: true);

        await sutProvider.GetDependency<IPartialCipherWriteGuard>().Received(1).EnsureNotPartialShapedAsync(cipher);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_GatedCipher_ThrowsAndDoesNotDelete(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid deletingUserId)
    {
        OwnsPersonalCipher(sutProvider, cipher, deletingUserId);
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAsync(cipher, deletingUserId));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default!);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceiveWithAnyArgs().DeleteAttachmentsForCipherAsync(default);
    }

    [Theory, OrganizationCipherCustomize, BitAutoData]
    public async Task DeleteAsync_OrgAdmin_TakesTheAdminDecision(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid deletingUserId)
    {
        // An admin acts through org-wide permissions, so leasing resolves from the organization's collections.
        RefusesAdminMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAsync(cipher, deletingUserId, orgAdmin: true));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default!);
        await DidNotGate(sutProvider).EnsureCanMutateAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task SoftDeleteAsync_GatedCipher_ThrowsAndDoesNotSoftDelete(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid deletingUserId)
    {
        OwnsPersonalCipher(sutProvider, cipher, deletingUserId);
        cipher.DeletedDate = null;
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.SoftDeleteAsync(cipher, deletingUserId));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task RestoreAsync_GatedCipher_ThrowsAndDoesNotRestore(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, Guid restoringUserId)
    {
        OwnsPersonalCipher(sutProvider, cipher, restoringUserId);
        cipher.DeletedDate = DateTime.UtcNow.AddDays(-1);
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.RestoreAsync(cipher, restoringUserId));

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().UpsertAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_GatedCipher_ThrowsAndDoesNotReassign(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, List<Guid> collectionIds)
    {
        // Only an org-owned cipher has collections to reassign, and only an org collection can be gated.
        cipher.OrganizationId = Guid.NewGuid();
        sutProvider.GetDependency<ICipherRepository>().GetCanEditByIdAsync(savingUserId, cipher.Id).Returns(true);
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SaveCollectionsAsync(cipher, collectionIds, savingUserId, orgAdmin: false));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().UpdateCollectionsAsync(default, default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_OrgAdmin_GatedCipher_ThrowsAndDoesNotReassign(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, List<Guid> collectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        RefusesAdminMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SaveCollectionsAsync(cipher, collectionIds, savingUserId, orgAdmin: true));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().UpdateCollectionsForAdminAsync(default, default, default!);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public async Task SaveCollectionsAsync_ReassignsInsideTheLeasingBypassAudit(
        bool orgAdmin, SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, List<Guid> collectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        var organizationId = cipher.OrganizationId.Value;
        sutProvider.GetDependency<ICipherRepository>().GetCanEditByIdAsync(savingUserId, cipher.Id).Returns(true);

        await sutProvider.Sut.SaveCollectionsAsync(cipher, collectionIds, savingUserId, orgAdmin);

        // The substitute audit never runs the write it is handed, so no write proves the write sits inside it.
        await sutProvider.GetDependency<ILeasingBypassAudit>().Received(1).AuditCollectionChangeAsync(organizationId,
            savingUserId, Arg.Is<IEnumerable<Guid>>(ids => ids.Single() == cipher.Id), Arg.Any<Func<Task>>());
        var collectionCipherRepository = sutProvider.GetDependency<ICollectionCipherRepository>();
        await collectionCipherRepository.DidNotReceiveWithAnyArgs().UpdateCollectionsAsync(default, default, default!);
        await collectionCipherRepository.DidNotReceiveWithAnyArgs()
            .UpdateCollectionsForAdminAsync(default, default, default!);
    }

    [Theory, BitAutoData]
    public async Task SaveCollectionsAsync_GatedCipher_NeverReachesTheLeasingBypassAudit(
        SutProvider<CipherService> sutProvider, Cipher cipher, Guid savingUserId, List<Guid> collectionIds)
    {
        cipher.OrganizationId = Guid.NewGuid();
        sutProvider.GetDependency<ICipherRepository>().GetCanEditByIdAsync(savingUserId, cipher.Id).Returns(true);
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SaveCollectionsAsync(cipher, collectionIds, savingUserId, orgAdmin: false));

        await sutProvider.GetDependency<ILeasingBypassAudit>()
            .DidNotReceiveWithAnyArgs().AuditCollectionChangeAsync(default, default, default!, default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteAttachmentAsync_GatedCipher_ThrowsAndDoesNotDelete(
        SutProvider<CipherService> sutProvider, CipherDetails cipher, string attachmentId, Guid deletingUserId)
    {
        OwnsPersonalCipher(sutProvider, cipher, deletingUserId);
        // Must be on the cipher, or the missing-attachment NotFoundException masks the gate check.
        cipher.Attachments = JsonSerializer.Serialize(
            new Dictionary<string, CipherAttachment.MetaData> { { attachmentId, new CipherAttachment.MetaData() } });
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAttachmentAsync(cipher, attachmentId, deletingUserId, orgAdmin: false));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().DeleteAttachmentAsync(default, default!);
        await sutProvider.GetDependency<IAttachmentStorageService>()
            .DidNotReceiveWithAnyArgs().DeleteAttachmentAsync(default!, default!);
    }

    [Theory, BitAutoData]
    public async Task ValidateCipherEditForAttachmentAsync_GatedCipher_Throws(
        SutProvider<CipherService> sutProvider, Cipher cipher)
    {
        // Attaching a file to a leased credential is a mutation like any other.
        cipher.OrganizationId = null;
        var savingUserId = cipher.UserId!.Value;
        // Enough storage plumbing that validation succeeds without the gate.
        var user = new User { Id = savingUserId, Premium = true, MaxStorageGb = 100, Storage = 0 };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(savingUserId).Returns(user);
        sutProvider.GetDependency<IUserService>().CanAccessPremium(user).Returns(true);
        RefusesMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.ValidateCipherEditForAttachmentAsync(
            cipher, savingUserId, orgAdmin: false, requestLength: 1024));
    }

    [Theory, BitAutoData]
    public async Task MoveManyAsync_MovesWithoutTheLeaseGate(
        SutProvider<CipherService> sutProvider, Guid movingUserId, List<Guid> cipherIds)
    {
        // Folders are per user and leave Data unchanged, so a move needs no lease.
        await sutProvider.Sut.MoveManyAsync(cipherIds, null, movingUserId);

        await sutProvider.GetDependency<ICipherRepository>().Received(1).MoveAsync(cipherIds, null, movingUserId);
        await sutProvider.GetDependency<ICipherLeaseGate>()
            .DidNotReceiveWithAnyArgs().EnsureCanMutateManyAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteManyAsync_OneGatedCipher_ThrowsAndDeletesNothing(
        SutProvider<CipherService> sutProvider, List<CipherDetails> ciphers, Guid deletingUserId)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        foreach (var cipher in ciphers)
        {
            OwnsPersonalCipher(sutProvider, cipher, deletingUserId);
        }
        sutProvider.GetDependency<ICipherRepository>().GetManyByUserIdAsync(deletingUserId).Returns(ciphers);
        RefusesBulkMutation(sutProvider);

        // All-or-nothing: the gate refuses the batch, so not even the ungated ciphers in it are deleted.
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteManyAsync(cipherIds, deletingUserId));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().DeleteAsync(default(IEnumerable<Guid>)!, default);
    }

    [Theory, BitAutoData]
    public async Task DeleteManyAsync_OrgAdmin_OneGatedCipher_ThrowsAndDeletesNothing(
        SutProvider<CipherService> sutProvider, List<Cipher> ciphers, Guid organizationId, Guid deletingUserId)
    {
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organizationId).Returns(ciphers);
        RefusesAdminBulkMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteManyAsync(
            ciphers.Select(c => c.Id), deletingUserId, organizationId, orgAdmin: true));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().DeleteByIdsOrganizationIdAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task SoftDeleteManyAsync_OneGatedCipher_ThrowsAndSoftDeletesNothing(
        SutProvider<CipherService> sutProvider, List<CipherDetails> ciphers, Guid deletingUserId)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        foreach (var cipher in ciphers)
        {
            OwnsPersonalCipher(sutProvider, cipher, deletingUserId);
        }
        sutProvider.GetDependency<ICipherRepository>().GetManyByUserIdAsync(deletingUserId).Returns(ciphers);
        RefusesBulkMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.SoftDeleteManyAsync(cipherIds, deletingUserId, null, false));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().SoftDeleteAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreManyAsync_OneGatedCipher_ThrowsAndRestoresNothing(
        SutProvider<CipherService> sutProvider, List<CipherDetails> ciphers, Guid restoringUserId)
    {
        var cipherIds = ciphers.Select(c => c.Id).ToArray();
        foreach (var cipher in ciphers)
        {
            OwnsPersonalCipher(sutProvider, cipher, restoringUserId);
            cipher.DeletedDate = DateTime.UtcNow.AddDays(-1);
        }
        sutProvider.GetDependency<ICipherRepository>().GetManyByUserIdAsync(restoringUserId).Returns(ciphers);
        RefusesBulkMutation(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.RestoreManyAsync(cipherIds, restoringUserId));

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceiveWithAnyArgs().RestoreAsync(default!, default);
    }
}
