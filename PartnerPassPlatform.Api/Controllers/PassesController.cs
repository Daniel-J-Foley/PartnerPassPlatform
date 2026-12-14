using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Api.Controllers;

public sealed class CreatePassRequest
{
    [Required, StringLength(12)]
    public required string PassType { get; init; }

    [Required, EmailAddress, StringLength(320)]
    public required string Email { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }
}

[ApiController]
[Route("v1/passes")]
[Authorize(Policy = "PassesAccess")]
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

        var result = await service.CreateAsync(new CreatePass(), keys[0]!, cancellationToken);

        if (result.Conflict)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Idempotency key already used with a different request.");
        Response.Headers.Location = result.Response.Location;
        return new ContentResult { Content = result.Response.Body, ContentType = "application/json", StatusCode = result.Response.StatusCode };
    }

    [HttpGet("{id:guid}")]
    [EndpointSummary("Get a pass")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PassResponse>> GetLatestPass(Guid id, CancellationToken cancellationToken)
    {
        var pass = await service.FindPassAsync(id, cancellationToken);
        return pass is null ? NotFound() : Ok(pass);
    }

    [HttpGet]
    [EndpointSummary("Get all passes for a member")]
    [ProducesResponseType<PassResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PassResponse>> GetAllPassesForMember(CancellationToken cancellationToken)
    {
        var passes = await service.FindAllPassesForMemberAsync(cancellationToken);
        return passes is null ? NotFound() : Ok(passes);
    }
}
