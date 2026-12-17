using Bit.Core.SecretsManager.Enums;
using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bit.Infrastructure.EntityFramework.SecretsManager.Configurations;

public class ApiKeyEntityTypeConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public const string DecryptOnlyCheckConstraintName = "CK_ApiKey_DecryptOnly";

    public const string DecryptOnlyCheckConstraintSql =
        "\"Kind\" <> 1 OR (\"ServiceAccountId\" IS NOT NULL AND \"ClientSecretHash\" IS NOT NULL AND \"EncryptedPayload\" IS NOT NULL)";

    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder
            .Property(s => s.Id)
            .ValueGeneratedNever();

        builder
            .HasKey(s => s.Id)
            .IsClustered();

        builder
            .HasIndex(s => s.ServiceAccountId)
            .IsClustered(false);

        builder
            .Property(s => s.Kind)
            .HasDefaultValue(ApiKeyKind.AccessToken);

        // Mirrors the SQL Server table definition and the provider migrations. Uses ANSI double-quoted identifiers
        // like the other EF check constraints in this repo. The MySQL migration uses backticks for the real DDL.
        builder
            .ToTable(nameof(ApiKey))
            .HasCheckConstraint(
                DecryptOnlyCheckConstraintName,
                DecryptOnlyCheckConstraintSql);
    }
}
