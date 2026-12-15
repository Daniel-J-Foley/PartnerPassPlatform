using Microsoft.EntityFrameworkCore;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Infrastructure;

public sealed class PartnerDbContext(DbContextOptions<PartnerDbContext> options, ICurrentPartner currentPartner) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Pass> Passes => Set<Pass>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Member>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalRef).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(320).IsRequired();
            entity.HasIndex(x => new { x.PartnerId, x.Id });
            entity.HasQueryFilter(x => currentPartner.PartnerId != null && x.PartnerId == currentPartner.PartnerId);
        });
        modelBuilder.Entity<Pass>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.MemberId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PassType).HasMaxLength(320).IsRequired();
            entity.Property(x => x.ExpiresAt).IsRequired();
            entity.Property(x => x.IssuedAt).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => new { x.PartnerId, x.Id });
            entity.HasQueryFilter(x => currentPartner.PartnerId != null && x.PartnerId == currentPartner.PartnerId);
        });
        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Key).HasMaxLength(128).IsRequired();
            entity.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).IsRequired();
            entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
            entity.Property(x => x.ResponseBody).IsRequired();
            entity.Property(x => x.Location).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => new { x.PartnerId, x.KeyHash }).IsUnique();
            entity.HasQueryFilter(x => currentPartner.PartnerId != null && x.PartnerId == currentPartner.PartnerId);
        });
    }
}
