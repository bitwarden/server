using Bit.Core;
using Bit.Core.Dirt.Reports.Models.Data;
using Bit.DataMigrations;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Auth.Models;
using Bit.Infrastructure.EntityFramework.Billing.Models;
using Bit.Infrastructure.EntityFramework.Converters;
using Bit.Infrastructure.EntityFramework.Dirt.Models;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Infrastructure.EntityFramework.NotificationCenter.Models;
using Bit.Infrastructure.EntityFramework.Pam.Models;
using Bit.Infrastructure.EntityFramework.Platform;
using Bit.Infrastructure.EntityFramework.Providers.Models;
using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Bit.Infrastructure.EntityFramework.Vault.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using DP = Microsoft.AspNetCore.DataProtection;


namespace Bit.Infrastructure.EntityFramework.Repositories;

public class DatabaseContext : DbContext
{
    public const string postgresIndetermanisticCollation = "postgresIndetermanisticCollation";

    public DatabaseContext(DbContextOptions<DatabaseContext> options)
        : base(options)
    { }

    public DbSet<AccessPolicy> AccessPolicies { get; set; }
    public DbSet<UserProjectAccessPolicy> UserProjectAccessPolicy { get; set; }
    public DbSet<GroupProjectAccessPolicy> GroupProjectAccessPolicy { get; set; }
    public DbSet<ServiceAccountProjectAccessPolicy> ServiceAccountProjectAccessPolicy { get; set; }
    public DbSet<UserServiceAccountAccessPolicy> UserServiceAccountAccessPolicy { get; set; }
    public DbSet<GroupServiceAccountAccessPolicy> GroupServiceAccountAccessPolicy { get; set; }
    public DbSet<UserSecretAccessPolicy> UserSecretAccessPolicy { get; set; }
    public DbSet<GroupSecretAccessPolicy> GroupSecretAccessPolicy { get; set; }
    public DbSet<ServiceAccountSecretAccessPolicy> ServiceAccountSecretAccessPolicy { get; set; }
    public DbSet<ApiKey> ApiKeys { get; set; }
    public DbSet<Cache> Cache { get; set; }
    public DbSet<Cipher> Ciphers { get; set; }
    public DbSet<Collection> Collections { get; set; }
    public DbSet<CollectionCipher> CollectionCiphers { get; set; }
    public DbSet<CollectionGroup> CollectionGroups { get; set; }
    public DbSet<CollectionUser> CollectionUsers { get; set; }
    public DbSet<AccessRule> AccessRules { get; set; }
    public DbSet<AccessRequest> AccessRequests { get; set; }
    public DbSet<AccessLease> AccessLeases { get; set; }
    public DbSet<AccessDecision> AccessDecisions { get; set; }
    public DbSet<AccessAuditEvent> AccessAuditEvents { get; set; }
    public DbSet<PamTargetSystem> PamTargetSystems { get; set; }
    public DbSet<PamAccessConnector> PamAccessConnectors { get; set; }
    public DbSet<PamAccessConnectorTargetAssignment> PamAccessConnectorTargetAssignments { get; set; }
    public DbSet<PamRotationConfig> PamRotationConfigs { get; set; }
    public DbSet<PamRotationJob> PamRotationJobs { get; set; }
    public DbSet<PamRotationAttempt> PamRotationAttempts { get; set; }
    public DbSet<PamRotationJobTimeoutSweep> PamRotationJobTimeoutSweeps { get; set; }
    public DbSet<PamPendingAccessEnd> PamPendingAccessEnds { get; set; }
    public DbSet<Device> Devices { get; set; }
    public DbSet<EmergencyAccess> EmergencyAccesses { get; set; }
    public DbSet<Event> Events { get; set; }
    public DbSet<Folder> Folders { get; set; }
    public DbSet<Grant> Grants { get; set; }
    public DbSet<TwoFactorRememberToken> TwoFactorRememberTokens { get; set; }
    public DbSet<Group> Groups { get; set; }
    public DbSet<GroupUser> GroupUsers { get; set; }
    public DbSet<Installation> Installations { get; set; }
    public DbSet<Organization> Organizations { get; set; }
    public DbSet<OrganizationApiKey> OrganizationApiKeys { get; set; }
    public DbSet<OrganizationSponsorship> OrganizationSponsorships { get; set; }
    public DbSet<OrganizationConnection> OrganizationConnections { get; set; }
    public DbSet<PlayItem> PlayItem { get; set; }
    public DbSet<OrganizationIntegration> OrganizationIntegrations { get; set; }
    public DbSet<OrganizationIntegrationConfiguration> OrganizationIntegrationConfigurations { get; set; }
    public DbSet<OrganizationUser> OrganizationUsers { get; set; }
    public DbSet<OrganizationInviteLink> OrganizationInviteLinks { get; set; }
    public DbSet<Policy> Policies { get; set; }
    public DbSet<Provider> Providers { get; set; }
    public DbSet<Secret> Secret { get; set; }
    public DbSet<SecretVersion> SecretVersion { get; set; }
    public DbSet<ServiceAccount> ServiceAccount { get; set; }
    public DbSet<Project> Project { get; set; }
    public DbSet<ProviderUser> ProviderUsers { get; set; }
    public DbSet<ProviderOrganization> ProviderOrganizations { get; set; }
    public DbSet<Send> Sends { get; set; }
    public DbSet<SsoConfig> SsoConfigs { get; set; }
    public DbSet<SsoUser> SsoUsers { get; set; }
    public DbSet<TaxRate> TaxRates { get; set; }
    public DbSet<Transaction> Transactions { get; set; }
    public DbSet<User> Users { get; set; }
    public DbSet<UserSignatureKeyPair> UserSignatureKeyPairs { get; set; }
    public DbSet<AuthRequest> AuthRequests { get; set; }
    public DbSet<OrganizationDomain> OrganizationDomains { get; set; }
    public DbSet<WebAuthnCredential> WebAuthnCredentials { get; set; }
    public DbSet<ProviderPlan> ProviderPlans { get; set; }
    public DbSet<ProviderInvoiceItem> ProviderInvoiceItems { get; set; }
    public DbSet<SubscriptionDiscount> SubscriptionDiscounts { get; set; }
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<NotificationStatus> NotificationStatuses { get; set; }
    public DbSet<ClientOrganizationMigrationRecord> ClientOrganizationMigrationRecords { get; set; }
    public DbSet<PasswordHealthReportApplication> PasswordHealthReportApplications { get; set; }
    public DbSet<OrganizationMemberBaseDetail> OrganizationMemberBaseDetails { get; set; }
    public DbSet<SecurityTask> SecurityTasks { get; set; }
    public DbSet<OrganizationInstallation> OrganizationInstallations { get; set; }
    public DbSet<OrganizationPlanMigrationCohort> OrganizationPlanMigrationCohorts { get; set; }
    public DbSet<OrganizationPlanMigrationCohortAssignment> OrganizationPlanMigrationCohortAssignments { get; set; }
    public DbSet<OrganizationReport> OrganizationReports { get; set; }
    public DbSet<OrganizationApplication> OrganizationApplications { get; set; }
    public DbSet<OrganizationDeleteTask> OrganizationDeleteTasks { get; set; }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Scans and loads all configurations implementing the `IEntityTypeConfiguration` from the
        //  `Infrastructure.EntityFramework` Module. Note to get the assembly we can use a random class
        //   from this module.
        builder.ApplyConfigurationsFromAssembly(typeof(DatabaseContext).Assembly);
        builder.ApplyConfigurationsFromAssembly(typeof(DataMigrationState).Assembly);

        // Going forward use `IEntityTypeConfiguration` in the Configurations folder for managing
        // Entity Framework code first database configurations.
        var eCipher = builder.Entity<Cipher>();
        var eCollection = builder.Entity<Collection>();
        var eCollectionCipher = builder.Entity<CollectionCipher>();
        var eCollectionUser = builder.Entity<CollectionUser>();
        var eCollectionGroup = builder.Entity<CollectionGroup>();
        var eAccessRule = builder.Entity<AccessRule>();
        var eAccessRequest = builder.Entity<AccessRequest>();
        var eAccessLease = builder.Entity<AccessLease>();
        var eAccessDecision = builder.Entity<AccessDecision>();
        var eAccessAuditEvent = builder.Entity<AccessAuditEvent>();
        var ePamTargetSystem = builder.Entity<PamTargetSystem>();
        var ePamAccessConnector = builder.Entity<PamAccessConnector>();
        var ePamAccessConnectorTargetAssignment = builder.Entity<PamAccessConnectorTargetAssignment>();
        var ePamRotationConfig = builder.Entity<PamRotationConfig>();
        var ePamRotationJob = builder.Entity<PamRotationJob>();
        var ePamRotationAttempt = builder.Entity<PamRotationAttempt>();
        var ePamRotationJobTimeoutSweep = builder.Entity<PamRotationJobTimeoutSweep>();
        var ePamPendingAccessEnd = builder.Entity<PamPendingAccessEnd>();
        var eEmergencyAccess = builder.Entity<EmergencyAccess>();
        var eFolder = builder.Entity<Folder>();
        var eGroup = builder.Entity<Group>();
        var eGroupUser = builder.Entity<GroupUser>();
        var eInstallation = builder.Entity<Installation>();
        var eProvider = builder.Entity<Provider>();
        var eProviderUser = builder.Entity<ProviderUser>();
        var eProviderOrganization = builder.Entity<ProviderOrganization>();
        var eSsoConfig = builder.Entity<SsoConfig>();
        var eTaxRate = builder.Entity<TaxRate>();
        var eUser = builder.Entity<User>();
        var eOrganizationApiKey = builder.Entity<OrganizationApiKey>();
        var eOrganizationConnection = builder.Entity<OrganizationConnection>();
        var eOrganizationDomain = builder.Entity<OrganizationDomain>();
        var aWebAuthnCredential = builder.Entity<WebAuthnCredential>();
        var eOrganizationMemberBaseDetail = builder.Entity<OrganizationMemberBaseDetail>();

        // Shadow property configurations go here

        eCipher.Property(c => c.Id).ValueGeneratedNever();
        eCollection.Property(c => c.Id).ValueGeneratedNever();
        eEmergencyAccess.Property(c => c.Id).ValueGeneratedNever();
        eFolder.Property(c => c.Id).ValueGeneratedNever();
        eGroup.Property(c => c.Id).ValueGeneratedNever();
        eInstallation.Property(c => c.Id).ValueGeneratedNever();
        eProvider.Property(c => c.Id).ValueGeneratedNever();
        eProviderUser.Property(c => c.Id).ValueGeneratedNever();
        eProviderOrganization.Property(c => c.Id).ValueGeneratedNever();
        eOrganizationApiKey.Property(c => c.Id).ValueGeneratedNever();
        eOrganizationConnection.Property(c => c.Id).ValueGeneratedNever();
        eOrganizationDomain.Property(ar => ar.Id).ValueGeneratedNever();
        aWebAuthnCredential.Property(ar => ar.Id).ValueGeneratedNever();

        eCollectionCipher.HasKey(cc => new { cc.CollectionId, cc.CipherId });
        eCollectionUser.HasKey(cu => new { cu.CollectionId, cu.OrganizationUserId });
        eCollectionGroup.HasKey(cg => new { cg.CollectionId, cg.GroupId });
        eGroupUser.HasKey(gu => new { gu.GroupId, gu.OrganizationUserId });

        eAccessRule.Property(p => p.Id).ValueGeneratedNever();
        eAccessRule.HasIndex(p => new { p.OrganizationId, p.Name }).IsUnique();
        eCollection
            .HasOne<AccessRule>()
            .WithMany()
            .HasForeignKey(c => c.AccessRuleId)
            .OnDelete(DeleteBehavior.Restrict);

        // Collection.AccessRuleId is excluded from tracked inserts and updates, so an ordinary collection edit cannot
        // erase or forge a PAM association no matter which repository method saves the entity. This mirrors MSSQL,
        // where Collection_Create and Collection_Update accept @AccessRuleId and deliberately ignore it.
        //
        // Consequence for anything that needs to write this column: it MUST go through ExecuteUpdate (or raw SQL),
        // which bypasses the change tracker and therefore these behaviours. Assigning the property and calling
        // SaveChanges silently does nothing. The two writers today are
        // ICollectionRepository.SetAccessRuleAssociationsAsync and the clear inside AccessRuleRepository.DeleteAsync.
        eCollection.Property(c => c.AccessRuleId).Metadata
            .SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        eCollection.Property(c => c.AccessRuleId).Metadata
            .SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        // AccessRequest and AccessLease have a circular FK relationship (AccessRequest.ExtensionOfLeaseId ->
        // AccessLease.Id, AccessLease.AccessRequestId -> AccessRequest.Id). Neither side cascades: Organization
        // already cascades directly to both tables, and a second cascading path through the other table would create
        // multiple cascade paths, which SQL Server rejects.
        eAccessRequest.Property(p => p.Id).ValueGeneratedNever();
        eAccessRequest.HasIndex(p => new { p.RequesterId, p.CipherId, p.Action, p.NotAfter });
        eAccessRequest.HasIndex(p => new { p.OrganizationId, p.Action });
        // (CollectionId, Action, NotAfter) mirrors the pending-inbox filter, since lapsed unanswered rows pile up at
        // Action = 0 and NotAfter must be a key column to seek them out. The CreationDate indexes carry the history
        // reads, whose action/clock OR can't seek; the retention bound is the only predicate left to bound them.
        eAccessRequest.HasIndex(p => new { p.CollectionId, p.Action, p.NotAfter });
        eAccessRequest.HasIndex(p => new { p.CollectionId, p.CreationDate });
        eAccessRequest.HasIndex(p => new { p.RequesterId, p.CreationDate });
        eAccessRequest.HasIndex(p => p.ExtensionOfLeaseId);
        eAccessRequest.HasIndex(p => p.RuleId);
        eAccessRequest
            .HasOne<AccessRule>()
            .WithMany()
            .HasForeignKey(r => r.RuleId)
            .OnDelete(DeleteBehavior.Restrict);
        eAccessRequest
            .HasOne<AccessLease>()
            .WithMany()
            .HasForeignKey(r => r.ExtensionOfLeaseId)
            .OnDelete(DeleteBehavior.Restrict);

        eAccessLease.Property(p => p.Id).ValueGeneratedNever();
        eAccessLease.HasIndex(p => new { p.RequesterId, p.Action, p.NotAfter });
        eAccessLease.HasIndex(p => new { p.SweptDate, p.Action, p.NotAfter });
        eAccessLease.HasIndex(p => new { p.CollectionId, p.Action, p.NotAfter });
        eAccessLease.HasIndex(p => new { p.CipherId, p.Action, p.NotAfter }).IsDescending(false, false, true);
        eAccessLease.HasIndex(p => p.AccessRequestId).IsUnique();
        eAccessLease
            .HasOne<AccessRequest>()
            .WithMany()
            .HasForeignKey(l => l.AccessRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        // No FK to AccessLease, mirroring MSSQL, which rejects a second cascade path from Organization.
        ePamPendingAccessEnd.HasKey(p => p.AccessLeaseId);
        ePamPendingAccessEnd.Property(p => p.AccessLeaseId).ValueGeneratedNever();
        ePamPendingAccessEnd
            .HasOne<PamRotationConfig>()
            .WithMany()
            .HasForeignKey(p => p.RotationConfigId)
            .OnDelete(DeleteBehavior.Cascade);

        eAccessDecision.Property(p => p.Id).ValueGeneratedNever();
        eAccessDecision.HasIndex(p => p.AccessRequestId);
        eAccessDecision
            .HasOne<AccessRequest>()
            .WithMany()
            .HasForeignKey(d => d.AccessRequestId)
            .OnDelete(DeleteBehavior.Cascade);

        // Mirrors the MSSQL schema, which carries the rationale: the subject ids are deliberately not foreign keys,
        // and the first index is keyed (OrganizationId, OccurredDate, Id). MSSQL also covers the reads with INCLUDE
        // columns and filters the two subject indexes to non-null subjects, which are not mirrored here.
        eAccessAuditEvent.Property(p => p.Id).ValueGeneratedNever();
        eAccessAuditEvent.HasIndex(p => new { p.OrganizationId, p.OccurredDate, p.Id })
            .IsDescending(false, true, true);
        eAccessAuditEvent.HasIndex(p => p.CorrelationId);
        eAccessAuditEvent.HasIndex(p => new { p.OrganizationId, p.CipherId, p.OccurredDate, p.Id })
            .IsDescending(false, false, true, true);
        eAccessAuditEvent.HasIndex(p => new { p.OrganizationId, p.AccessRuleId, p.OccurredDate, p.Id })
            .IsDescending(false, false, true, true);

        // PAM rotation mirrors the MSSQL keys, indexes and delete behavior. Organization cascades to configs, and a
        // config's jobs, attempts and timeout journal cascade with it. Everything else is NO ACTION, so a target system
        // or access connector with attached work blocks removal.
        ePamTargetSystem.Property(p => p.Id).ValueGeneratedNever();
        ePamTargetSystem.HasIndex(p => p.OrganizationId);
        ePamTargetSystem
            .HasOne(t => t.Organization)
            .WithMany()
            .HasForeignKey(t => t.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);

        ePamAccessConnector.Property(p => p.Id).ValueGeneratedNever();
        ePamAccessConnector.HasIndex(p => p.ApiKeyId).IsUnique();
        ePamAccessConnector.HasIndex(p => p.OrganizationId);
        ePamAccessConnector
            .HasOne(d => d.Organization)
            .WithMany()
            .HasForeignKey(d => d.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
        ePamAccessConnector
            .HasOne<ApiKey>()
            .WithMany()
            .HasForeignKey(d => d.ApiKeyId)
            .OnDelete(DeleteBehavior.NoAction);

        ePamAccessConnectorTargetAssignment.Property(p => p.Id).ValueGeneratedNever();
        ePamAccessConnectorTargetAssignment.HasIndex(p => new { p.AccessConnectorId, p.TargetSystemId }).IsUnique();
        ePamAccessConnectorTargetAssignment.HasIndex(p => p.TargetSystemId);
        ePamAccessConnectorTargetAssignment.HasIndex(p => p.OrganizationId);
        ePamAccessConnectorTargetAssignment
            .HasOne<PamAccessConnector>()
            .WithMany()
            .HasForeignKey(a => a.AccessConnectorId)
            .OnDelete(DeleteBehavior.NoAction);
        ePamAccessConnectorTargetAssignment
            .HasOne<PamTargetSystem>()
            .WithMany()
            .HasForeignKey(a => a.TargetSystemId)
            .OnDelete(DeleteBehavior.NoAction);
        ePamAccessConnectorTargetAssignment
            .HasOne(a => a.Organization)
            .WithMany()
            .HasForeignKey(a => a.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);

        ePamRotationConfig.Property(p => p.Id).ValueGeneratedNever();
        // OneConfigPerCipher.
        ePamRotationConfig.HasIndex(p => p.CipherId).IsUnique();
        ePamRotationConfig.HasIndex(p => p.NextRotationDate);
        ePamRotationConfig.HasIndex(p => p.OrganizationId);
        ePamRotationConfig.HasIndex(p => p.TargetSystemId);
        ePamRotationConfig
            .HasOne(c => c.Organization)
            .WithMany()
            .HasForeignKey(c => c.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
        ePamRotationConfig
            .HasOne<PamTargetSystem>()
            .WithMany()
            .HasForeignKey(c => c.TargetSystemId)
            .OnDelete(DeleteBehavior.NoAction);

        ePamRotationJob.Property(p => p.Id).ValueGeneratedNever();
        ePamRotationJob.HasIndex(p => new { p.RotationConfigId, p.Action });
        ePamRotationJob.HasIndex(p => new { p.Action, p.ExpirationDate });
        ePamRotationJob.HasIndex(p => new { p.ClaimedByAccessConnectorId, p.Action });
        // Backs the newest-job lookup the config details read performs.
        ePamRotationJob.HasIndex(p => new { p.RotationConfigId, p.CreationDate, p.Id });
        ePamRotationJob
            .HasOne<PamRotationConfig>()
            .WithMany()
            .HasForeignKey(j => j.RotationConfigId)
            .OnDelete(DeleteBehavior.Cascade);

        ePamRotationAttempt.Property(p => p.Id).ValueGeneratedNever();
        ePamRotationAttempt.HasIndex(p => new { p.JobId, p.Action });
        // MSSQL also INCLUDEs JobId, which has no EF equivalent.
        ePamRotationAttempt.HasIndex(p => new { p.ClaimedByAccessConnectorId, p.CreationDate }).IsDescending(false, true);
        ePamRotationAttempt
            .HasOne<PamRotationJob>()
            .WithMany()
            .HasForeignKey(a => a.JobId)
            .OnDelete(DeleteBehavior.Cascade);

        ePamRotationJobTimeoutSweep.HasKey(p => p.RotationJobId);
        ePamRotationJobTimeoutSweep.Property(p => p.RotationJobId).ValueGeneratedNever();
        ePamRotationJobTimeoutSweep
            .HasOne<PamRotationJob>()
            .WithMany()
            .HasForeignKey(p => p.RotationJobId)
            .OnDelete(DeleteBehavior.Cascade);

        eOrganizationMemberBaseDetail.HasNoKey();

        var dataProtector = this.GetService<DP.IDataProtectionProvider>().CreateProtector(
            Constants.DatabaseFieldProtectorPurpose);
        var dataProtectionConverter = new DataProtectionConverter(dataProtector);
        eUser.Property(c => c.Key).HasConversion(dataProtectionConverter);
        eUser.Property(c => c.MasterPassword).HasConversion(dataProtectionConverter);

        if (Database.IsNpgsql())
        {
            // the postgres provider doesn't currently support database level non-deterministic collations.
            // see https://www.npgsql.org/efcore/misc/collations-and-case-sensitivity.html#database-collation
            builder.HasCollation(postgresIndetermanisticCollation, locale: "en-u-ks-primary", provider: "icu", deterministic: false);
            eUser.Property(e => e.Email).UseCollation(postgresIndetermanisticCollation);
            builder.Entity<Organization>().Property(e => e.Identifier).UseCollation(postgresIndetermanisticCollation);
            builder.Entity<SsoUser>().Property(e => e.ExternalId).UseCollation(postgresIndetermanisticCollation);
            //

            // The column already has this type. Without it here, dates are sent without a time zone, and Postgres reads
            // them as being in the server's time zone instead of UTC.
            builder.Entity<Event>().Property(e => e.Date).HasColumnType("timestamp with time zone");
        }

        if (Database.IsMySql())
        {
            // MySQL and MariaDB read double-quoted names as string literals, so the constraint from
            // PlayItemEntityTypeConfiguration never references a column and rejects every row.
            builder.Entity<PlayItem>().ToTable(t => t.HasCheckConstraint(
                "CK_PlayItem_UserOrOrganizationOrProvider",
                "((CASE WHEN `UserId` IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN `OrganizationId` IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN `ProviderId` IS NOT NULL THEN 1 ELSE 0 END)) = 1"));
        }

        eCipher.ToTable(nameof(Cipher));
        eCollection.ToTable(nameof(Collection));
        eCollectionCipher.ToTable(nameof(CollectionCipher));
        eAccessRule.ToTable(nameof(AccessRule));
        eAccessRequest.ToTable(nameof(AccessRequest));
        eAccessLease.ToTable(nameof(AccessLease));
        eAccessDecision.ToTable(nameof(AccessDecision));
        eAccessAuditEvent.ToTable(nameof(AccessAuditEvent));
        ePamTargetSystem.ToTable(nameof(PamTargetSystem));
        ePamAccessConnector.ToTable(nameof(PamAccessConnector));
        ePamAccessConnectorTargetAssignment.ToTable(nameof(PamAccessConnectorTargetAssignment));
        ePamRotationConfig.ToTable(nameof(PamRotationConfig));
        ePamRotationJob.ToTable(nameof(PamRotationJob));
        ePamRotationAttempt.ToTable(nameof(PamRotationAttempt));
        ePamRotationJobTimeoutSweep.ToTable(nameof(PamRotationJobTimeoutSweep));
        ePamPendingAccessEnd.ToTable(nameof(PamPendingAccessEnd));
        eEmergencyAccess.ToTable(nameof(EmergencyAccess));
        eFolder.ToTable(nameof(Folder));
        eGroup.ToTable(nameof(Group));
        eGroupUser.ToTable(nameof(GroupUser));
        eInstallation.ToTable(nameof(Installation));
        eProvider.ToTable(nameof(Provider));
        eProviderUser.ToTable(nameof(ProviderUser));
        eProviderOrganization.ToTable(nameof(ProviderOrganization));
        eSsoConfig.ToTable(nameof(SsoConfig));
        eTaxRate.ToTable(nameof(TaxRate));
        eOrganizationApiKey.ToTable(nameof(OrganizationApiKey));
        eOrganizationConnection.ToTable(nameof(OrganizationConnection));
        eOrganizationDomain.ToTable(nameof(OrganizationDomain));
        aWebAuthnCredential.ToTable(nameof(WebAuthnCredential));

        ConfigureDateTimeUtcQueries(builder);
    }

    // Make sure this is called after configuring all the entities as it iterates through all setup entities.
    private void ConfigureDateTimeUtcQueries(ModelBuilder builder)
    {
        ValueConverter<DateTime, DateTime> converter;
        if (Database.IsNpgsql())
        {
            converter = new ValueConverter<DateTime, DateTime>(
                v => v,
                d => new DateTimeOffset(d).UtcDateTime);
        }
        else
        {
            converter = new ValueConverter<DateTime, DateTime>(
                v => v,
                v => new DateTime(v.Ticks, DateTimeKind.Utc));
        }

        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (entityType.IsKeyless)
            {
                continue;
            }
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                {
                    property.SetValueConverter(converter);
                }
            }
        }
    }
}
