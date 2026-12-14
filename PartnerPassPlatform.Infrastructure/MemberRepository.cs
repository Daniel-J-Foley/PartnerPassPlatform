using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Infrastructure;

public interface IUniqueViolationDetector
{
    bool IsUniqueViolation(DbUpdateException exception);
}

public sealed class SqlServerUniqueViolationDetector : IUniqueViolationDetector
{
    public bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}

public sealed class MemberRepository(PartnerDbContext db, IUniqueViolationDetector detector) : IMemberRepository
{
    public Task<Member?> FindMemberAsync(Guid id, CancellationToken cancellationToken) =>
        db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<List<Member>> FindAllMembersAsync(CancellationToken cancellationToken) =>
        db.Members.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<StoredResponse> CreateOrReplayAsync(Member member, IdempotencyRecord record, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.IdempotencyRecords.Add(record);
            db.Members.Add(member);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ToResponse(record);
        }
        catch (DbUpdateException ex) when (detector.IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            await transaction.DisposeAsync();
            db.ChangeTracker.Clear();
            var existing = await db.IdempotencyRecords.AsNoTracking()
                .SingleOrDefaultAsync(x => x.KeyHash == record.KeyHash, cancellationToken);
            if (existing is null || existing.Key != record.Key)
                throw;
            return ToResponse(existing);
        }
    }

    private static StoredResponse ToResponse(IdempotencyRecord record) =>
        new(record.RequestHash, record.StatusCode, record.ResponseBody, record.Location);
}
