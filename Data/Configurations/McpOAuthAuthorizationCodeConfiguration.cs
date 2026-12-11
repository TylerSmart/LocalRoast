using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class McpOAuthAuthorizationCodeConfiguration
    : IEntityTypeConfiguration<McpOAuthAuthorizationCode>
{
    public void Configure(EntityTypeBuilder<McpOAuthAuthorizationCode> builder)
    {
        builder.ToTable("McpOAuthAuthorizationCodes");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.CodeHash).IsRequired().HasMaxLength(64);

        builder.Property(c => c.RedirectUri).IsRequired().HasMaxLength(1000);

        builder.Property(c => c.Scope).IsRequired().HasMaxLength(500);

        builder.Property(c => c.CodeChallenge).HasMaxLength(128);

        builder.Property(c => c.CodeChallengeMethod).HasMaxLength(16);

        builder.Property(c => c.Resource).HasMaxLength(500);

        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);

        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(c => c.CodeHash).IsUnique();

        builder
            .HasOne(c => c.OAuthClient)
            .WithMany()
            .HasForeignKey(c => c.OAuthClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
