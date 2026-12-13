using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Infrastructure;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PartnerDbContext>
{
    public PartnerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PartnerDbContext>().UseSqlServer().Options, new DesignTimePartner());

    private sealed class DesignTimePartner : ICurrentPartner
    {
        public Guid? PartnerId => null;
    }
}
