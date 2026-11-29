using Fundoo.User.Api.Contracts.Internal;
using Fundoo.User.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Fundoo.User.Api.Controllers;

[ApiController]
[Route("internal/users")]
public sealed class InternalUsersController : ControllerBase
{
    private readonly IUserDirectoryService _userDirectoryService;
    private readonly IConfiguration _configuration;

    public InternalUsersController(
        IUserDirectoryService userDirectoryService,
        IConfiguration configuration)
    {
        _userDirectoryService = userDirectoryService;
        _configuration = configuration;
    }

    [HttpPost("lookup")]
    public async Task<IActionResult> FindByEmail(
        [FromBody] UserLookupRequest request,
        [FromHeader(Name = "X-Fundoo-Service-Key")] string? serviceKey,
        CancellationToken cancellationToken)
    {
        var configuredKey = _configuration["InternalApi:ServiceKey"];

        if (string.IsNullOrWhiteSpace(configuredKey) ||
            string.IsNullOrWhiteSpace(serviceKey) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(configuredKey),
                Encoding.UTF8.GetBytes(serviceKey)))
        {
            return Unauthorized();
        }

        var userId = await _userDirectoryService.FindUserIdByEmailAsync(
            request.Email,
            cancellationToken);

        if (userId is null)
        {
            return NotFound();
        }

        return Ok(new InternalUserLookupResponse(userId.Value));
    }

    public sealed record InternalUserLookupResponse(Guid UserId);
}

//InternalUsersController provides the User service endpoint that the Notes service needs to resolve a collaborator’s email to a Fundoo user ID.

//The flow is:
//1. The note owner sends a collaborator’s email to the Notes API.
//2. The Notes service calls the User service’s internal lookup endpoint.
//3. InternalUsersController looks up that email through the User service’s application layer.
//4. The User service returns the matching user ID, or 404 if no account matches.
//5. The Notes service stores that ID in note_collaborators.