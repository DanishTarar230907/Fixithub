using FixItHub.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

[ApiController, Route("api/auth")]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    [AllowAnonymous, HttpPost("register")] public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.DisplayName) || request.Password.Length < 8) return BadRequest("Email, display name, and a password of at least 8 characters are required.");
        return (await auth.RegisterAsync(request, ct)) is { } result ? Ok(result) : Conflict("Email is already registered.");
    }
    [AllowAnonymous, HttpPost("login")] public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct) => (await auth.LoginAsync(request, ct)) is { } result ? Ok(result) : Unauthorized("Invalid credentials.");
    [AllowAnonymous, HttpPost("refresh")] public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken ct) => (await auth.RefreshAsync(request.RefreshToken, ct)) is { } result ? Ok(result) : Unauthorized("Refresh token is invalid or expired.");
    [Authorize, HttpPost("logout")] public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct) { await auth.LogoutAsync(request.RefreshToken, ct); return NoContent(); }
}
