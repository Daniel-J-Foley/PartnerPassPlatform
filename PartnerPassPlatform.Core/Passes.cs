using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PartnerPassPlatform.Core;

public sealed class Pass : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public required Guid MemberId { get; set; }
    public required string PassType { get; set; }
    public required string Status { get; set; }
    public required DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid ConcurrencyToken { get; set; }
}


public sealed record CreatePass(Guid MemberId, string PassType, string Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
public sealed record UpdatePass(Guid PassId, string PassType, string Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
public sealed record PassResponse(Guid Id, Guid PartnerId, Guid MemberId, string PassType, string Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
public sealed record CreatePassResult(bool Conflict, StoredResponse Response);
public sealed record UpdatePassResult(bool Conflict, StoredResponse Response);

public interface IPassRepository
{
    Task<Pass?> FindPassAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Pass>> FindAllPassesAsync(CancellationToken cancellationToken); //Doesn't return null, returns empty list if no passes found
    Task<List<Pass>> FindActivePassesForMemberAsync(Guid memberId, CancellationToken cancellationToken);
    Task<StoredResponse> CreateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken);
    Task<StoredResponse> UpdateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken);
}

public sealed class PassService(IPassRepository repository, ICurrentPartner currentPartner)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PassResponse?> FindPassAsync(Guid id, CancellationToken cancellationToken)
    {
        var pass = await repository.FindPassAsync(id, cancellationToken);
        return pass is null ? null : ToResponse(pass);
    }

    public async Task<IEnumerable<PassResponse>?> FindAllPassesAsync(CancellationToken cancellationToken)
    {
        var passes = await repository.FindAllPassesAsync(cancellationToken);
        return passes is null ? null : passes.Select(ToResponse);
    }

    public async Task<IEnumerable<PassResponse>?> FindAllPassesForMemberAsync(Guid MemberId, CancellationToken cancellationToken)
    {
        var passes = await repository.FindAllPassesAsync(cancellationToken);
        return passes is null ? null : passes.Where(p => p.MemberId == MemberId).Select(ToResponse);
    }

    public async Task<CreatePassResult> CreatePassAsync(CreatePass request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var partnerId = currentPartner.PartnerId ?? throw new InvalidOperationException("A partner identity is required.");
        var requestHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions)));

        var pass = new Pass
        {
            Id = Guid.NewGuid(),
            PartnerId = partnerId,
            MemberId = request.MemberId,
            PassType = request.PassType ,
            Status = request.Status,
            IssuedAt = request.IssuedAt,
            ExpiresAt = request.ExpiresAt
        };

        var record = new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            PartnerId = partnerId,
            Key = idempotencyKey,
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))),
            RequestHash = requestHash,
            StatusCode = 201,
            ResponseBody = JsonSerializer.Serialize(ToResponse(pass), JsonOptions),
            Location = $"/v1/passes/{pass.Id}"
        };
        var response = await repository.CreateOrReplayAsync(pass, record, cancellationToken);
        return new CreatePassResult(response.RequestHash != requestHash, response);
    }

    public async Task<IEnumerable<PassResponse>?> FindActivePassesForMemberAsync(Guid memberId, CancellationToken cancellationToken)
    {
        var passes = await repository.FindActivePassesForMemberAsync(memberId, cancellationToken);
        return passes is null ? null : passes.Select(ToResponse);
    }

    public async Task<UpdatePassResult> UpdatePassAsync( UpdatePass request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var partnerId = currentPartner.PartnerId ?? throw new InvalidOperationException("A partner identity is required.");
        var requestHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions)));
        var pass = await repository.FindPassAsync(request.PassId, cancellationToken);

        if (pass is null)
        {
            return new UpdatePassResult(false, new StoredResponse(requestHash, 404, "Pass not found", ""));
        }

        var newPass = new Pass
        {
            Id = pass.Id,
            PartnerId = partnerId,
            MemberId = pass.MemberId,
            PassType = request.PassType,
            Status = request.Status,
            IssuedAt = request.IssuedAt,
            ExpiresAt = request.ExpiresAt,
            ConcurrencyToken = pass.ConcurrencyToken
        };

        var record = new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            PartnerId = partnerId,
            Key = idempotencyKey,
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))),
            RequestHash = requestHash,
            StatusCode = 200,
            ResponseBody = JsonSerializer.Serialize(ToResponse(newPass), JsonOptions),
            Location = $"/v1/passes/{newPass.Id}"
        };
        var response = await repository.UpdateOrReplayAsync(newPass, record, cancellationToken);
        return new UpdatePassResult(response.RequestHash != requestHash, response);
    }

    private static PassResponse ToResponse(Pass pass) =>
        new(pass.Id, pass.PartnerId, pass.MemberId, pass.PassType, pass.Status, pass.IssuedAt, pass.ExpiresAt);
}
