using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class PushVapidConfigurationConfiguration
    : IEntityTypeConfiguration<PushVapidConfiguration>
{
    public void Configure(EntityTypeBuilder<PushVapidConfiguration> builder)
    {
        builder.ToTable("PushVapidConfigurations");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.PublicKey).IsRequired().HasMaxLength(256);
        builder.Property(c => c.PrivateKey).IsRequired().HasMaxLength(256);
        builder.Property(c => c.Subject).IsRequired().HasMaxLength(320);

        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);
    }
}
