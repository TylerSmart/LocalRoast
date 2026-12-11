using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class McpOAuthTokenConfiguration : IEntityTypeConfiguration<McpOAuthToken>
{
    public void Configure(EntityTypeBuilder<McpOAuthToken> builder)
    {
        builder.ToTable("McpOAuthTokens");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.AccessTokenHash).IsRequired().HasMaxLength(64);

        builder.Property(t => t.RefreshTokenHash).IsRequired().HasMaxLength(64);

        builder.Property(t => t.Scope).IsRequired().HasMaxLength(500);

        builder.Property(t => t.Resource).HasMaxLength(500);

        builder.Property(t => t.CreatedBy).IsRequired().HasMaxLength(256);

        builder.Property(t => t.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(t => t.AccessTokenHash).IsUnique();

        builder.HasIndex(t => t.RefreshTokenHash).IsUnique();

        builder.HasIndex(t => new { t.OAuthClientId, t.RevokedAt });

        builder.HasIndex(t => t.UserId);

        builder
            .HasOne(t => t.OAuthClient)
            .WithMany()
            .HasForeignKey(t => t.OAuthClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(t => t.User)
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(t => t.AuthorizationCode)
            .WithMany()
            .HasForeignKey(t => t.AuthorizationCodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
