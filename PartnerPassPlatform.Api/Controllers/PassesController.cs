using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Api.Controllers;

//TODO: Figure out how to handle Expiration date and status.
public sealed class CreatePassRequest
{
    [Required]
    public required Guid MemberId { get; init; }

    [Required, StringLength(20)]
    public required string PassType { get; init; }

    [Required, StringLength(20)]
    public required string Status { get; init; }

    [Required]
    public DateTimeOffset IssuedAt { get; init; }

    [Required]
    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed class UpdatePassRequest
{
    [Required]
    public required Guid PassId { get; init; }

    [Required, StringLength(20)]
    public required string PassType { get; init; }

    [Required, StringLength(20)]
    public required string Status { get; init; }

    [Required]
    public DateTimeOffset IssuedAt { get; init; }

    [Required]
    public DateTimeOffset ExpiresAt { get; init; }
}

[ApiController]
[Route("v1/passes")]
[Authorize(Policy = "PassAccess")]
public sealed class PassesController(PassService service) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Create a pass")]
    [EndpointDescription("Creates a pass for the authenticated partner. Requires an Idempotency-Key header.")]
    [ProducesResponseType<MemberResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create([FromBody] CreatePassRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey, CancellationToken cancellationToken)
    {
        var keys = Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 128)
        {
            ModelState.AddModelError("Idempotency-Key", "Provide exactly one non-empty Idempotency-Key of at most 128 characters.");
            return ValidationProblem(ModelState);
        }

        var result = await service.CreatePassAsync(new CreatePass(request.MemberId, request.PassType, request.Status, request.IssuedAt, request.ExpiresAt), keys[0]!, cancellationToken);

        if (result.Conflict)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Idempotency key already used with a different request.");
        Response.Headers.Location = result.Response.Location;
        return new ContentResult { Content = result.Response.Body, ContentType = "application/json", StatusCode = result.Response.StatusCode };
    }

    [HttpGet("{passId:guid}")]
    [EndpointSummary("Get a pass")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PassResponse>> GetPass(Guid passId, CancellationToken cancellationToken)
    {
        var pass = await service.FindPassAsync(passId, cancellationToken);
        return pass is null ? NotFound() : Ok(pass);
    }

    [HttpGet("all/{memberId:guid}")]
    [EndpointSummary("Get all passes for a member")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<PassResponse>>> GetAllPassesForMember(Guid memberId, CancellationToken cancellationToken)
    {
        var passes = await service.FindAllPassesForMemberAsync(memberId, cancellationToken);
        return passes is null ? NotFound() : Ok(passes);
    }

    [HttpGet("all")]
    [EndpointSummary("Get all passes for a member")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<PassResponse>>> GetAllPasses(CancellationToken cancellationToken)
    {
        var passes = await service.FindAllPassesAsync(cancellationToken);
        return passes is null ? NotFound() : Ok(passes);
    }

    [HttpGet("active/{memberId:guid}")]
    [EndpointSummary("Get active passes for a member")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<PassResponse>>> GetActivePassesForMember(Guid memberId, CancellationToken cancellationToken)
    {
        var passes = await service.FindActivePassesForMemberAsync(memberId, cancellationToken);
        return passes is null ? NotFound() : Ok(passes);
    }

    [HttpPatch]
    [EndpointSummary("Update a pass")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PassResponse>> UpdatePass([FromBody] UpdatePassRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey, CancellationToken cancellationToken)
    {
        var keys = Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 128)
        {
            ModelState.AddModelError("Idempotency-Key", "Provide exactly one non-empty Idempotency-Key of at most 128 characters.");
            return ValidationProblem(ModelState);
        }

        var result = await service.UpdatePassAsync(new UpdatePass(request.PassId, request.PassType, request.Status, request.IssuedAt, request.ExpiresAt), keys[0]!, cancellationToken);

        if (result.Conflict)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Idempotency key already used with a different request.");
        Response.Headers.Location = result.Response.Location;
        return new ContentResult { Content = result.Response.Body, ContentType = "application/json", StatusCode = result.Response.StatusCode };
    }
}
