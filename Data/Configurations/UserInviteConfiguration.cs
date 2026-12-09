using App.Core.Authentication;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class UserInviteConfiguration : IEntityTypeConfiguration<UserInvite>
{
    public void Configure(EntityTypeBuilder<UserInvite> builder)
    {
        builder.ToTable("UserInvites");

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.Label).IsRequired().HasMaxLength(100);

        builder.Property(i => i.Email).HasMaxLength(256);

        builder.Property(i => i.NormalizedEmail).HasMaxLength(256);

        builder.Property(i => i.Role).IsRequired().HasMaxLength(50).HasDefaultValue(AppRoles.User);

        builder.Property(i => i.TokenPrefix).IsRequired().HasMaxLength(32);

        builder.Property(i => i.TokenHash).IsRequired().HasMaxLength(128);

        builder.HasIndex(i => i.TokenHash).IsUnique();

        builder.HasIndex(i => i.CreatedByUserId);

        builder.Property(i => i.CreatedBy).IsRequired().HasMaxLength(256);

        builder.Property(i => i.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(i => i.CreatedByUser)
            .WithMany(u => u.CreatedInvites)
            .HasForeignKey(i => i.CreatedByUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(i => i.RedeemedByUser)
            .WithMany()
            .HasForeignKey(i => i.RedeemedByUserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
