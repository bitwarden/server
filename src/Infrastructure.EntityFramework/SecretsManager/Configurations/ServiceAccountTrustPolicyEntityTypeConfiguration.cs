using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bit.Infrastructure.EntityFramework.SecretsManager.Configurations;

public class ServiceAccountTrustPolicyEntityTypeConfiguration : IEntityTypeConfiguration<ServiceAccountTrustPolicy>
{
    public void Configure(EntityTypeBuilder<ServiceAccountTrustPolicy> builder)
    {
        builder
            .Property(s => s.Id)
            .ValueGeneratedNever();

        builder
            .HasKey(s => s.Id)
            .IsClustered();

        builder
            .HasOne(s => s.ServiceAccount)
            .WithMany(sa => sa.TrustPolicies)
            .HasForeignKey(s => s.ServiceAccountId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasIndex(s => s.ServiceAccountId)
            .HasDatabaseName("IX_ServiceAccountTrustPolicy_ServiceAccountId")
            .IsClustered(false);

        builder.ToTable(nameof(ServiceAccountTrustPolicy));
    }
}
