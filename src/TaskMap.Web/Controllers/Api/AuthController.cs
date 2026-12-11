using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Models.Api;
using TaskMap.Web.Security;

namespace TaskMap.Web.Controllers.Api;

/// <summary>
/// JWT authentication endpoints for REST API clients.
/// </summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/auth")]
[Produces("application/json")]
[ApiExplorerSettings(GroupName = "v1")]
public sealed class AuthController(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    IJwtTokenService jwtTokenService) : ControllerBase
{
    /// <summary>
    /// Authenticates a user by email and password and issues a signed JWT Bearer token.
    /// </summary>
    /// <param name="request">User email and password credentials.</param>
    /// <returns>A signed JWT token payload with user profile metadata and roles.</returns>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status423Locked)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request)
    {
        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            return Problem(
                title: "Authentication failed",
                detail: "Invalid email or password.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var signInResult = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true);

        if (signInResult.IsLockedOut)
        {
            return Problem(
                title: "Account locked",
                detail: "Too many failed login attempts. The account is temporarily locked.",
                statusCode: StatusCodes.Status423Locked);
        }

        if (!signInResult.Succeeded)
        {
            return Problem(
                title: "Authentication failed",
                detail: "Invalid email or password.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var roles = await userManager.GetRolesAsync(user);
        var (token, expiresAtUtc) = jwtTokenService.CreateToken(user, roles);

        var response = new LoginResponse(
            token,
            JwtBearerDefaults.AuthenticationScheme,
            expiresAtUtc,
            user.Id,
            user.Email ?? email,
            user.FullName,
            roles.ToArray());

        return Ok(response);
    }
}
