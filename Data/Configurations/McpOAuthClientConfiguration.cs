using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class McpOAuthClientConfiguration : IEntityTypeConfiguration<McpOAuthClient>
{
    public void Configure(EntityTypeBuilder<McpOAuthClient> builder)
    {
        builder.ToTable("McpOAuthClients");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.ClientId).IsRequired().HasMaxLength(64);

        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);

        builder.Property(c => c.ClientSecretPrefix).HasMaxLength(24);

        builder.Property(c => c.ClientSecretHash).HasMaxLength(64);

        builder.Property(c => c.RedirectUrisJson).IsRequired().HasMaxLength(2000);

        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);

        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(c => c.ClientId).IsUnique();

        builder.HasIndex(c => new { c.OwnerUserId, c.CreatedAt });

        builder
            .HasOne(c => c.OwnerUser)
            .WithMany()
            .HasForeignKey(c => c.OwnerUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
