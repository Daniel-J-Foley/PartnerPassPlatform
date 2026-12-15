using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PartnerPassPlatform.Core;

public interface ICurrentPartner
{
    Guid? PartnerId { get; }
}

public interface ITenantEntity
{
    Guid PartnerId { get; set; }
    Guid ConcurrencyToken { get; set; }
}

public sealed class Member : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public required string ExternalRef { get; set; }
    public required string Email { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid ConcurrencyToken { get; set; }
}

public sealed class IdempotencyRecord
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public required string Key { get; set; }
    public required string KeyHash { get; set; }
    public required string RequestHash { get; set; }
    public int StatusCode { get; set; }
    public required string ResponseBody { get; set; }
    public required string Location { get; set; }
}

public sealed record CreateMember(string ExternalRef, string Email);
public sealed record MemberResponse(Guid Id, Guid PartnerId, string ExternalRef, string Email, DateTimeOffset CreatedAt);
public sealed record StoredResponse(string RequestHash, int StatusCode, string Body, string Location);
public sealed record CreateMemberResult(bool Conflict, StoredResponse Response);

public interface IMemberRepository
{
    Task<Member?> FindMemberAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Member>> FindAllMembersAsync(CancellationToken cancellationToken); //Doesn't return null, returns empty list if no members found
    Task<StoredResponse> CreateOrReplayAsync(Member member, IdempotencyRecord record, CancellationToken cancellationToken);
}

public sealed class MemberService(IMemberRepository repository, ICurrentPartner currentPartner)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<MemberResponse?> FindMemberAsync(Guid id, CancellationToken cancellationToken)
    {
        var member = await repository.FindMemberAsync(id, cancellationToken);
        return member is null ? null : ToResponse(member);
    }

    public async Task<IEnumerable<MemberResponse>?> FindAllMembersAsync(CancellationToken cancellationToken)
    {
        var members = await repository.FindAllMembersAsync(cancellationToken);
        return members is null ? null : members.Select(ToResponse);
    }

    public async Task<CreateMemberResult> CreateAsync(CreateMember request, string key, CancellationToken cancellationToken)
    {
        var partnerId = currentPartner.PartnerId ?? throw new InvalidOperationException("A partner identity is required.");
        var requestHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions)));
        var member = new Member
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
