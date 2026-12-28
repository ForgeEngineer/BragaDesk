using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>
/// One row, or none: with it, this database belongs to the public demo, where accounts are deleted. Written only into a database
/// without any account, and never taken away.
/// </summary>
public sealed class DemoMark
{
    public const int TheOnlyId = 1;

    private DemoMark()
    {
    }

    public int Id { get; private set; }

    public DateTime MarkedUtc { get; private set; }
}

public sealed class DemoMarkConfiguration : IEntityTypeConfiguration<DemoMark>
{
    public void Configure(EntityTypeBuilder<DemoMark> builder)
    {
        builder.ToTable("DemoMarks", table => table.HasCheckConstraint("CK_DemoMarks_OnlyOne", $"\"Id\" = {DemoMark.TheOnlyId}"));
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
    }
}
