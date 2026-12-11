using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public void Configure(EntityTypeBuilder<PushSubscription> builder)
    {
        builder.ToTable("PushSubscriptions");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.Endpoint).IsRequired().HasMaxLength(2048);
        builder.Property(s => s.EndpointHash).IsRequired().HasMaxLength(64);
        builder.Property(s => s.P256dh).IsRequired().HasMaxLength(256);
        builder.Property(s => s.Auth).IsRequired().HasMaxLength(128);
        builder.Property(s => s.DeviceName).IsRequired().HasMaxLength(150);
        builder.Property(s => s.UserAgent).HasMaxLength(512);
        builder.Property(s => s.LastDeliveryStatus).HasMaxLength(500);

        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(s => s.EndpointHash).IsUnique();
        builder.HasIndex(s => new { s.UserId, s.IsEnabled });

        builder
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
