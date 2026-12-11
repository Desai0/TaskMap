using System.ComponentModel.DataAnnotations;

namespace TaskMap.Web.Models.Api;

/// <summary>
/// Credentials submitted to authenticate and receive a JWT access token.
/// </summary>
public sealed class LoginRequest
{
    /// <summary>
    /// Registered email address of the user.
    /// </summary>
    [Required]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;

    /// <summary>
    /// Plain-text account password.
    /// </summary>
    [Required]
    public string Password { get; init; } = string.Empty;
}

/// <summary>
/// Authentication result containing a signed JWT Bearer token and basic user identity metadata.
/// </summary>
/// <param name="AccessToken">Signed JWT access token to include in the Authorization Bearer header.</param>
/// <param name="TokenType">Authentication scheme name (Bearer).</param>
/// <param name="ExpiresAtUtc">UTC timestamp when the token expires.</param>
/// <param name="UserId">Unique identifier of the authenticated user.</param>
/// <param name="Email">Email address of the authenticated user.</param>
/// <param name="FullName">Display name of the authenticated user.</param>
/// <param name="Roles">Assigned ASP.NET Core Identity roles.</param>
public sealed record LoginResponse(
    string AccessToken,
    string TokenType,
    DateTime ExpiresAtUtc,
    string UserId,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles);
