using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace FixItHub.Api;

/// <summary>Authentication use cases on top of ASP.NET Core Identity (UserManager) plus JWT access tokens and hashed, rotating refresh tokens.</summary>
public sealed class AuthService(UserManager<ApplicationUser> users, IRefreshTokenRepository refreshTokens, IUnitOfWork unitOfWork, IConfiguration configuration) : IAuthService
{
    public async Task<TokenResponse?> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await users.FindByEmailAsync(email) is not null) return null;
        // Public registration can only ever create a Resident: the request carries no role.
        var user = new ApplicationUser { Email = email, UserName = email, DisplayName = request.DisplayName.Trim(), Role = UserRole.Resident };
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded) throw new AppException(string.Join(" ", created.Errors.Select(e => e.Description)), 400);
        await users.AddToRoleAsync(user, nameof(UserRole.Resident));
        return await IssueAsync(user, ct);
    }

    public async Task<TokenResponse?> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return null;
        if (await users.IsLockedOutAsync(user)) throw new AppException("Too many failed sign-in attempts. Try again in a few minutes.", 429);
        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            if (user.LockoutEnabled) await users.AccessFailedAsync(user);
            return null;
        }
        if (user.LockoutEnabled) await users.ResetAccessFailedCountAsync(user);
        return await IssueAsync(user, ct);
    }

    public async Task<TokenResponse?> RefreshAsync(string token, CancellationToken ct)
    {
        var current = await refreshTokens.FindByHashAsync(Hash(token), ct);
        if (current is null || current.RevokedAtUtc is not null || current.ExpiresAtUtc <= DateTime.UtcNow) return null;
        current.RevokedAtUtc = DateTime.UtcNow; // rotation: the used token can never be used again
        return await IssueAsync(current.User, ct);
    }

    public async Task LogoutAsync(string token, CancellationToken ct)
    {
        var current = await refreshTokens.FindByHashAsync(Hash(token), ct);
        if (current is not null) { current.RevokedAtUtc = DateTime.UtcNow; await unitOfWork.SaveChangesAsync(ct); }
    }

    private async Task<TokenResponse> IssueAsync(ApplicationUser user, CancellationToken ct)
    {
        var key = configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured.");
        var expires = DateTime.UtcNow.AddMinutes(15);
        var claims = new[] { new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Role, user.Role.ToString()), new Claim(ClaimTypes.Name, user.DisplayName) };
        var jwt = new JwtSecurityToken(claims: claims, expires: expires, signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        await refreshTokens.AddAsync(new RefreshToken { UserId = user.Id, TokenHash = Hash(refresh), ExpiresAtUtc = DateTime.UtcNow.AddDays(14) }, ct);
        await unitOfWork.SaveChangesAsync(ct); // also persists the revocation of the token that was just rotated
        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(jwt), refresh, expires, user.Id.ToString(), user.Role.ToString(), user.DisplayName);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
