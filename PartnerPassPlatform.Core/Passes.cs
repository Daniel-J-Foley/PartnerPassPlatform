using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PartnerPassPlatform.Core;

public sealed class Pass
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public required string MemberId { get; set; }
    public required string PassType { get; set; }
    public required string Status { get; set; }
    public required DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

}


public sealed record CreatePass(string MemberId, string PassType, string Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
public sealed record PassResponse(Guid Id, Guid PartnerId, string MemberId, string PassType, string Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
public sealed record CreatePassResult(bool Conflict, StoredResponse Response);

public interface IPassRepository
{
    Task<Pass?> FindPassAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Pass>> FindAllPassesAsync(CancellationToken cancellationToken); //Doesn't return null, returns empty list if no passes found
    Task<StoredResponse> CreateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken);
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

    public async Task<CreatePassResult> CreateAsync(CreatePass request, string key, CancellationToken cancellationToken)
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
            Key = key,
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
            RequestHash = requestHash,
            StatusCode = 201,
            ResponseBody = JsonSerializer.Serialize(ToResponse(pass), JsonOptions),
            Location = $"/v1/passes/{pass.Id}"
        };
        var response = await repository.CreateOrReplayAsync(pass, record, cancellationToken);
        return new CreatePassResult(response.RequestHash != requestHash, response);
    }

    private static PassResponse ToResponse(Pass pass) =>
        new(pass.Id, pass.PartnerId, pass.MemberId, pass.PassType, pass.Status, pass.IssuedAt, pass.ExpiresAt);
}
