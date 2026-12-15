using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Infrastructure;

public sealed class PassRepository(PartnerDbContext db, IUniqueViolationDetector detector) : IPassRepository
{
    public Task<Pass?> FindPassAsync(Guid id, CancellationToken cancellationToken) =>
        db.Passes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<List<Pass>> FindAllPassesAsync(CancellationToken cancellationToken) =>
        db.Passes.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<StoredResponse> CreateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.IdempotencyRecords.Add(record);
            db.Passes.Add(pass);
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

    Task<List<Pass>> IPassRepository.FindAllPassesAsync(CancellationToken cancellationToken) =>
        db.Passes.AsNoTracking().ToListAsync(cancellationToken);

    public Task<List<Pass>> FindActivePassesForMemberAsync(Guid memberId, CancellationToken cancellationToken) =>
        db.Passes.AsNoTracking().Where(p => p.MemberId == memberId && p.Status == "Active").ToListAsync(cancellationToken);

    public async Task<StoredResponse> UpdateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.IdempotencyRecords.Add(record);
            db.Passes.Update(pass);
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
}
