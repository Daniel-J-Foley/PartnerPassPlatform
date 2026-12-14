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


public sealed record CreatePass(string MemberId, string passType, string Status, DateTimeOffset issuedAt, DateTimeOffset expiresAt);
public sealed record PassResponse(Guid Id, Guid PartnerId, string ExternalRef, string Email, DateTimeOffset CreatedAt);
public sealed record CreatePassResult(bool Conflict, StoredResponse Response);

public interface IPassRepository
{
    Task<Pass?> FindPassAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Pass>> FindAllPassesAsync(CancellationToken cancellationToken); //Doesn't return null, returns empty list if no passes found
    Task<StoredResponse> CreateOrReplayAsync(Pass pass, IdempotencyRecord record, CancellationToken cancellationToken);
}

public sealed class PassService(IMemberRepository repository, ICurrentPartner currentPartner)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<MemberResponse?> FindMemberAsync(Guid id, CancellationToken cancellationToken)
    {
        var member = await repository.FindMemberAsync(id, cancellationToken);
        return member is null ? null : ToResponse(member);
    }

    public async Task<IEnumerable<MemberResponse>?> FindAllPassesAsync(CancellationToken cancellationToken)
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
            ExternalRef = request.ExternalRef,
            Email = request.Email,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var record = new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            PartnerId = partnerId,
            Key = key,
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
            RequestHash = requestHash,
            StatusCode = 201,
            ResponseBody = JsonSerializer.Serialize(ToResponse(member), JsonOptions),
            Location = $"/v1/members/{member.Id}"
        };
        var response = await repository.CreateOrReplayAsync(member, record, cancellationToken);
        return new CreateMemberResult(response.RequestHash != requestHash, response);
    }

    private static MemberResponse ToResponse(Member member) =>
        new(member.Id, member.PartnerId, member.ExternalRef, member.Email, member.CreatedAt);
}
