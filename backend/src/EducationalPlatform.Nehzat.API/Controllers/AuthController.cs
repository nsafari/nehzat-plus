using System.Security.Claims;
using EducationalPlatform.Nehzat.API.Security;
using EducationalPlatform.Nehzat.Application.DTOs;
using EducationalPlatform.Nehzat.Application.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace EducationalPlatform.Nehzat.API.Controllers
{
    [ApiController]
    [Route("auth")]
    public class AuthController : ControllerBase
    {
        private readonly IDevTokenService _devTokenService;
        private readonly IConfiguration _configuration;
        private readonly IAuthService _authService;

        public AuthController(IDevTokenService devTokenService, IConfiguration configuration, IAuthService authService)
        {
            _devTokenService = devTokenService;
            _configuration = configuration;
            _authService = authService;
        }

        private string Authority =>
            (_configuration["Otuh2Bff:Authority"] ?? _configuration["Oidc:Authority"] ?? "https://api.nehzat128.ir/oauth").TrimEnd('/');

        [HttpGet("sso-status")]
        [AllowAnonymous]
        public IActionResult SsoStatus() => Ok(new { enabled = true });

        /// <summary>Starts SSO login via the OAuth login UI and returns to the SPA callback.</summary>
        [HttpGet("sso-login")]
        [AllowAnonymous]
        public IActionResult SsoLogin([FromQuery] string? returnTo)
        {
            var callback = _configuration["Otuh2Bff:RedirectUri"] ?? "https://api.nehzat128.ir/nehzat-plus/auth/otuh2/callback";
            if (!string.IsNullOrEmpty(returnTo))
                callback += (callback.Contains('?') ? "&" : "?") + "returnTo=" + Uri.EscapeDataString(returnTo);
            return Redirect($"{Authority}/auth/login?returnUrl={Uri.EscapeDataString(callback)}");
        }

        /// <summary>Receives the OAuth login result and hands the token to the SPA callback route.</summary>
        [HttpGet("otuh2/callback")]
        [AllowAnonymous]
        public IActionResult SsoCallback([FromQuery(Name = "access_token")] string? accessToken, [FromQuery] string? returnTo)
        {
            var frontendCallback = _configuration["Otuh2Bff:FrontendCallbackUrl"] ?? "https://app.nehzat128.ir/nehzat-plus/#/auth/callback";
            var frontendLogin = _configuration["Otuh2Bff:FrontendLoginUrl"] ?? "https://app.nehzat128.ir/nehzat-plus/#/auth/login";
            if (string.IsNullOrEmpty(accessToken))
                return Redirect(frontendLogin);
            var target = frontendCallback + (frontendCallback.Contains('?') ? "&" : "?") + "access_token=" + Uri.EscapeDataString(accessToken);
            if (!string.IsNullOrEmpty(returnTo))
                target += "&returnTo=" + Uri.EscapeDataString(returnTo);
            return Redirect(target);
        }

        [HttpGet("otuh2/logout")]
        [AllowAnonymous]
        public IActionResult SsoLogout()
        {
            var frontendLogin = _configuration["Otuh2Bff:FrontendLoginUrl"] ?? "https://app.nehzat128.ir/nehzat-plus/#/auth/login";
            return Redirect($"{Authority}/connect/logout?post_logout_redirect_uri={Uri.EscapeDataString(frontendLogin)}");
        }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto request)
    {
        var result = await _authService.LoginAsync(request);
        if (result is null)
            return Unauthorized(new { message = "نام کاربری یا رمز عبور اشتباه است" });
        return Ok(result);
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequestDto request)
    {
        var result = await _authService.RegisterAsync(request);
        if (result is null)
            return BadRequest(new { message = "نام کاربری تکراری است" });
        return Ok(result);
    }

    [HttpGet("qr/generate")]
    [AllowAnonymous]
    public async Task<IActionResult> GenerateQr([FromQuery] string deviceInfo = "web")
    {
        var result = await _authService.GenerateQrCodeAsync(deviceInfo);
        if (result is null) return BadRequest(new { message = "خطا در ایجاد QR" });
        return Ok(result);
    }

    [HttpGet("qr/poll")]
    [AllowAnonymous]
    public async Task<IActionResult> PollQr([FromQuery] string sessionId)
    {
        var result = await _authService.PollQrStatusAsync(sessionId);
        if (result is null) return NotFound(new { message = "جلسه یافت نشد" });
        return Ok(result);
    }

    [HttpPost("qr/scan")]
    [AllowAnonymous]
    public async Task<IActionResult> ScanQr([FromBody] QrScanRequest request)
    {
        var result = await _authService.ScanAndConfirmQrAsync(request.SessionId, request.Username);
        if (result is null) return BadRequest(new { message = "QR نامعتبر یا منقضی شده" });
        return Ok(result);
    }

    // Sign-up is handled by OTUH2 — this endpoint is disabled in favor of centralized auth.
    [HttpPost("signup")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult SignUp()
    {
        return BadRequest(new { message = "ثبت‌نام از طریق سامانه احراز هویت مرکزی (OTUH2) انجام می‌شود" });
    }

        /// <summary>
        /// Development-only centralized sign-in. Validates a fixed set of dev accounts
        /// (documented in docs/AGENTS.md) and issues a short-lived at+jwt token signed
        /// with the dev HMAC key configured under "DevAuth". Active only when
        /// DevAuth:UseMockAuth=true in a Development environment — production still
        /// relies on OTUH2 JWT validation against its JWKS.
        /// </summary>
        [HttpPost("signin")]
        [AllowAnonymous]
        public IActionResult SignIn([FromBody] SignInRequest request)
        {
            var useMockAuth = _configuration.GetValue<bool>("DevAuth:UseMockAuth", false);
            if (!useMockAuth)
            {
                return NotFound();
            }

            if (request == null || string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Unauthorized(new { message = "نام کاربری یا رمز عبور نامعتبر است" });
            }

            var account = DevAccounts.Lookup(request.Username, request.Password);
            if (account is null)
            {
                return Unauthorized(new { message = "نام کاربری یا رمز عبور اشتباه است" });
            }

            var token = _devTokenService.CreateToken(
                username: account.Username,
                role: account.Role,
                userId: account.UserId.ToString(),
                studentId: account.StudentId?.ToString(),
                branchId: account.BranchId.ToString());

            return Ok(new
            {
                token,
                username = account.Username,
                userType = account.Role,
                studentId = account.StudentId,
                branchId = account.BranchId,
                imageUrl = account.ImageUrl,
                message = "Sign-in successful"
            });
        }
    }

    /// <summary>
    /// Dev-only in-process credential allowlist (no DB password storage exists: the User
    /// entity stores OidcSubject, not a hash). Mirrors the test accounts in docs/AGENTS.md.
    /// </summary>
    internal static class DevAccounts
    {
        private static readonly List<DevAccount> _accounts = new()
        {
            new DevAccount("test",              "password",      "manager",   1,  null, 1, null),
            new DevAccount("ali.ahmadi",        "password123",   "trainee", 101, 101,  1, "/assets/avatars/ali.png"),
            new DevAccount("fateme.mohammadi",  "password123",   "trainee", 102, 102,  1, "/assets/avatars/fateme.png"),
            new DevAccount("mohammad.rezaei",     "password123",   "trainee", 103, 103,  1, "/assets/avatars/mohammad.png"),
            new DevAccount("coach",               "password123",   "coach",   200, null, 1, null),
            new DevAccount("parent",              "password123",   "parent",   300, null, 1, null),
            new DevAccount("branch.manager",      "password123",   "branch_manager", 400, null, 1, null),
            new DevAccount("headquarters",        "password123",   "headquarters", 500, null, 1, null),
            new DevAccount("evaluator",           "password123",   "evaluator", 600, null, 1, null),
            new DevAccount("teacher",             "password123",   "teacher", 700, null, 1, null),
        };

        public static DevAccount? Lookup(string username, string password)
        {
            return _accounts.FirstOrDefault(a =>
                a.Username.Equals(username, StringComparison.Ordinal) &&
                a.Secret.Equals(password, StringComparison.Ordinal));
        }
    }

    internal record DevAccount(string Username, string Secret, string Role, int UserId, int? StudentId, int BranchId, string? ImageUrl);

    public record SignInRequest(string Username, string Password);
    public record QrScanRequest(string SessionId, string Username);
}
