using Bit.Infrastructure.EntityFramework.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bit.Infrastructure.EntityFramework.Configurations;

public class UserEntityTypeConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder
            .Property(u => u.Id)
            .ValueGeneratedNever();

        builder
            .HasIndex(u => u.Email)
            .IsUnique()
            .IsClustered(false);

        builder
            .HasIndex(u => new { u.Premium, u.PremiumExpirationDate, u.RenewalReminderDate })
            .IsClustered(false);

        builder.HasIndex(u => u.GatewayCustomerId);
        builder.HasIndex(u => u.GatewaySubscriptionId);

        // The reverse Premium trial columns are written on insert only, to match User_Update.
        // ReplaceAsync and other tracked updates ignore them, so a stale user read cannot clear or change them.
        builder.Property(u => u.ReversePremiumTrialGroup)
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        builder.Property(u => u.ReversePremiumTrialEndDate)
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        builder.ToTable(nameof(User));
    }
}
