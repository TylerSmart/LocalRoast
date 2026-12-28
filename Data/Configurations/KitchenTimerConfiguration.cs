using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class KitchenTimerConfiguration : IEntityTypeConfiguration<KitchenTimer>
{
    public void Configure(EntityTypeBuilder<KitchenTimer> builder)
    {
        builder.ToTable("KitchenTimers");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.RecipeTitle).IsRequired().HasMaxLength(250);
        builder.Property(t => t.Label).IsRequired().HasMaxLength(150);

        builder.Property(t => t.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(t => t.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(t => new
        {
            t.IsPaused,
            t.PushDispatchedAtUtc,
            t.EndsAtUtc,
        });
    }
}
