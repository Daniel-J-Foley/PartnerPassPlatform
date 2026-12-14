using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Api.Controllers;

public sealed class CreateMemberRequest
{
    [Required, StringLength(200)]
    public required string ExternalRef { get; init; }

    [Required, EmailAddress, StringLength(320)]
    public required string Email { get; init; }
}

[ApiController]
[Route("v1/members")]
[Authorize(Policy = "MemberAccess")]
public sealed class MembersController(MemberService service) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Create a member")]
    [EndpointDescription("Creates a member for the authenticated partner. Requires an Idempotency-Key header.")]
    [ProducesResponseType<MemberResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create([FromBody] CreateMemberRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey, CancellationToken cancellationToken)
    {
        var keys = Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 128)
        {
            ModelState.AddModelError("Idempotency-Key", "Provide exactly one non-empty Idempotency-Key of at most 128 characters.");
            return ValidationProblem(ModelState);
        }

        var result = await service.CreateAsync(new CreateMember(request.ExternalRef, request.Email), keys[0]!, cancellationToken);
        if (result.Conflict)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Idempotency key already used with a different request.");
        Response.Headers.Location = result.Response.Location;
        return new ContentResult { Content = result.Response.Body, ContentType = "application/json", StatusCode = result.Response.StatusCode };
    }

    [HttpGet("{id:guid}")]
    [EndpointSummary("Get a member")]
    [ProducesResponseType<MemberResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MemberResponse>> GetMember(Guid id, CancellationToken cancellationToken)
    {
        var member = await service.FindMemberAsync(id, cancellationToken);
        return member is null ? NotFound() : Ok(member);
    }

    [HttpGet]
    [EndpointSummary("Get all members for a partner")]
    [ProducesResponseType<MemberResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MemberResponse>> GetAllMembers(CancellationToken cancellationToken)
    {
        var members = await service.FindAllMembersAsync(cancellationToken);
        return members is null ? NotFound() : Ok(members);
    }
}
