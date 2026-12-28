using Google.Apis.Auth;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OtpNet;
using PersonalPortfolioTracker.Common.Exceptions;
using PersonalPortfolioTracker.Common.Helper;
using PersonalPortfolioTracker.Data;
using PersonalPortfolioTracker.Data.Entities;
using PersonalPortfolioTracker.Models.Requests;
using PersonalPortfolioTracker.Models.Responses;
using PersonalPortfolioTracker.Services.EmailService;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace PersonalPortfolioTracker.Services.AuthService
{
    public class AuthService(
        PortfolioTrackerContext db, IConfiguration config,
        EmailSenderService emailService, ILogger<AuthService> logger) : IAuthService
    {
        private const string WelcomeEmailSubject = "Chào mừng bạn đến với WMP | Welcome to WMP";
        private readonly IConfiguration _config = config;
        private readonly EmailSenderService _emailService = emailService;
        private readonly ILogger<AuthService> _logger = logger;

        private async Task<GoogleJsonWebSignature.Payload> ValidateGoogleAsync(GoogleLoginRequest request)
        {
            var clientId = _config["Authentication:Google:ClientId"]
                ?? throw new InvalidOperationException("Google ClientId is missing.");

            try
            {
                return await GoogleJsonWebSignature.ValidateAsync(request.IDToken,
                    new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { clientId } });
            }
            catch (InvalidJwtException)
            {
                throw new ForbiddenException("Google sign-in could not be verified.");
            }
        }

        public async Task<GoogleSignInResponse> GoogleLoginAsync(GoogleLoginRequest request)
        {
            var payload = await ValidateGoogleAsync(request);
            var email = payload.Email?.Trim().ToLowerInvariant();
            if (!payload.EmailVerified || string.IsNullOrWhiteSpace(email) ||
                email.Length > 50 || string.IsNullOrWhiteSpace(payload.Subject))
            {
                throw new ForbiddenException("A supported, verified Google email address is required.");
            }

            var investors = db.Set<Investors>().IgnoreQueryFilters();
            var investor = await investors.SingleOrDefaultAsync(i => i.GoogleSubject == payload.Subject);
            if (investor == null)
            {
                investor = await investors.SingleOrDefaultAsync(i => i.Email == email);
                if (investor != null && (investor.GoogleSubject != null ||
                    (!email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) &&
                     string.IsNullOrWhiteSpace(payload.HostedDomain))))
                {
                    throw new ForbiddenException("Contact support to link your existing WMP account safely.");
                }
            }

            if (investor?.IsDeleted == true)
            {
                throw new ForbiddenException("Your account has been disabled. Please contact support.");
            }

            if (investor == null)
            {
                var name = string.IsNullOrWhiteSpace(payload.Name) ? email : payload.Name.Trim();
                investor = new Investors
                {
                    ID = Guid.NewGuid(),
                    Email = email,
                    FullName = name.Length > 100 ? name[..100] : name,
                    CreatedAt = VietnamTime.Now(),
                    UpdatedAt = VietnamTime.Now()
                };
                db.Add(investor);
            }

            investor.GoogleSubject = payload.Subject;

            if (investor.MfaLastStep != null)
            {
                var challenge = await StartChallengeAsync(investor, enrollment: false);
                return new GoogleSignInResponse(null, challenge);
            }

            return new GoogleSignInResponse(await CompleteSignInAsync(investor), null);
        }

        public Task<bool> IsMfaEnabledAsync(Guid investorId) =>
            db.Set<Investors>().AnyAsync(i => i.ID == investorId && i.MfaLastStep != null);

        public async Task<MfaChallengeResponse> StartMfaSetupAsync(Guid investorId, GoogleLoginRequest request)
        {
            var investor = await GetInvestorAsync(investorId);
            if (investor.MfaLastStep != null)
                throw new InvalidOperationException("MFA is already enabled.");

            var payload = await ValidateGoogleAsync(request);
            if (payload.Subject != investor.GoogleSubject || payload.IssuedAtTimeSeconds is not long issuedAt ||
                issuedAt < DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds())
            {
                throw new ForbiddenException("Confirm with the same Google account to set up MFA.");
            }

            return await StartChallengeAsync(investor, enrollment: true);
        }

        private async Task<MfaChallengeResponse> StartChallengeAsync(Investors investor, bool enrollment)
        {
            var now = DateTimeOffset.UtcNow;
            EnsureMfaUnlocked(investor, now);

            string? setupKey = null;
            if (enrollment)
            {
                var secret = RandomNumberGenerator.GetBytes(20);
                investor.MfaSecret = ProtectSecret(secret, investor.ID);
                setupKey = Base32Encoding.ToString(secret);
                CryptographicOperations.ZeroMemory(secret);
            }

            var challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            investor.MfaChallengeHash = HashChallenge(challenge);
            investor.MfaChallengeExpiresAt = now.AddMinutes(5);
            await SaveAuthChangesAsync();
            return new MfaChallengeResponse(challenge, setupKey, investor.Email);
        }

        public async Task<LoginResponse> VerifyMfaAsync(MfaVerificationRequest request, Guid? enrollmentInvestorId = null)
        {
            var challengeHash = HashChallenge(request.Challenge);
            var investor = await db.Set<Investors>().SingleOrDefaultAsync(i => i.MfaChallengeHash == challengeHash);
            var now = DateTimeOffset.UtcNow;
            var enrollment = enrollmentInvestorId.HasValue;
            if (investor?.MfaSecret == null || investor.MfaChallengeExpiresAt == null ||
                investor.MfaChallengeExpiresAt <= now ||
                (enrollment ? investor.ID != enrollmentInvestorId || investor.MfaLastStep != null : investor.MfaLastStep == null))
            {
                throw new InvalidOperationException("This verification request expired or is no longer valid. Start again.");
            }

            investor.MfaLastStep = await CheckMfaCodeAsync(investor, request.Code);
            if (enrollment) investor.MfaRevision = Guid.NewGuid();
            ClearChallenge(investor);
            return await CompleteSignInAsync(investor);
        }

        public async Task<LoginResponse> DisableMfaAsync(Guid investorId, string code)
        {
            var investor = await GetInvestorAsync(investorId);
            if (investor.MfaLastStep == null || investor.MfaSecret == null)
                throw new InvalidOperationException("MFA is already disabled.");

            await CheckMfaCodeAsync(investor, code);
            investor.MfaSecret = null;
            investor.MfaLastStep = null;
            investor.MfaRevision = Guid.NewGuid();
            ClearChallenge(investor);
            return await CompleteSignInAsync(investor);
        }

        private async Task<Investors> GetInvestorAsync(Guid investorId) =>
            await db.Set<Investors>().SingleOrDefaultAsync(i => i.ID == investorId)
                ?? throw new UnauthorizedAccessException("Account is unavailable.");

        private async Task<long> CheckMfaCodeAsync(Investors investor, string code)
        {
            var now = DateTimeOffset.UtcNow;
            EnsureMfaUnlocked(investor, now);
            var secret = UnprotectSecret(investor.MfaSecret!, investor.ID);
            try
            {
                if (new Totp(secret).VerifyTotp(code, out var step, new VerificationWindow(previous: 1)) &&
                    !(investor.MfaLastStep >= step))
                {
                    return step;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }

            investor.MfaAttempts++;
            if (investor.MfaAttempts >= 5)
            {
                investor.MfaLockedUntil = now.AddMinutes(5);
                investor.MfaChallengeHash = null;
                investor.MfaChallengeExpiresAt = null;
            }
            await SaveAuthChangesAsync();
            throw new ForbiddenException(investor.MfaLockedUntil != null
                ? "Too many verification attempts. Wait a few minutes before trying again."
                : "The verification code is invalid or has already been used. Try the next code.");
        }

        private static void EnsureMfaUnlocked(Investors investor, DateTimeOffset now)
        {
            if (investor.MfaLockedUntil > now)
                throw new ForbiddenException("Too many verification attempts. Wait a few minutes before trying again.");

            if (investor.MfaLockedUntil != null)
            {
                investor.MfaLockedUntil = null;
                investor.MfaAttempts = 0;
            }
        }

        private static void ClearChallenge(Investors investor)
        {
            investor.MfaAttempts = 0;
            investor.MfaChallengeHash = null;
            investor.MfaChallengeExpiresAt = null;
        }

        private async Task<LoginResponse> CompleteSignInAsync(Investors investor)
        {
            var sendWelcome = !investor.IsActivated;
            investor.IsActivated = true;
            investor.LastLoginAt = VietnamTime.Now();
            await SaveAuthChangesAsync();

            if (sendWelcome) await SendWelcomeEmailAsync(investor);

            var role = IsOwnerAdmin(investor.IsAdmin, investor.Email, investor.GoogleSubject) ? "Admin" : "Investor";
            return new LoginResponse(GenerateJwtToken(investor, role), investor.Email, investor.FullName, role);
        }

        internal static bool IsOwnerAdmin(bool isAdmin, string email, string? googleSubject) =>
            isAdmin &&
            string.Equals(email, "nnthienphuc@gmail.com", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(googleSubject, "116832968446015521697", StringComparison.Ordinal);

        private async Task SaveAuthChangesAsync()
        {
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new InvalidOperationException("This sign-in request changed. Start again with Google.");
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                throw new InvalidOperationException("This sign-in request changed. Start again with Google.");
            }
        }

        private static string HashChallenge(string challenge) =>
            Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(challenge)));

        private AesGcm CreateSecretProtector()
        {
            var encodedKey = _config["Authentication:MfaEncryptionKey"];
            var key = new byte[32];
            if (string.IsNullOrWhiteSpace(encodedKey) ||
                !Convert.TryFromBase64String(encodedKey, key, out var written) || written != key.Length)
            {
                throw new CryptographicException("Authentication:MfaEncryptionKey must be a Base64-encoded 32-byte key.");
            }
            try
            {
                return new AesGcm(key, 16);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        private byte[] ProtectSecret(byte[] secret, Guid investorId)
        {
            using var protector = CreateSecretProtector();
            var payload = new byte[12 + 16 + secret.Length];
            var nonce = payload.AsSpan(0, 12);
            RandomNumberGenerator.Fill(nonce);
            protector.Encrypt(nonce, secret, payload.AsSpan(28), payload.AsSpan(12, 16), investorId.ToByteArray());
            return payload;
        }

        private byte[] UnprotectSecret(byte[] payload, Guid investorId)
        {
            using var protector = CreateSecretProtector();
            var secret = new byte[payload.Length - 28];
            protector.Decrypt(payload.AsSpan(0, 12), payload.AsSpan(28), payload.AsSpan(12, 16), secret, investorId.ToByteArray());
            return secret;
        }

        private string GenerateJwtToken(Investors user, string role)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:Key"] ?? throw new InvalidOperationException("JWT key is missing.");
            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("wmp_mfa", user.MfaLastStep != null ? "totp" : "off"),
                new Claim("wmp_auth_revision", (user.MfaRevision ?? Guid.Empty).ToString()),
                new Claim("investorId", user.ID.ToString()),
                new Claim("email", user.Email),
                new Claim(ClaimTypes.Role, role)
            };

            var token = new JwtSecurityToken(
                issuer: _config["Jwt:Issuer"],
                audience: _config["Jwt:Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(int.Parse(_config["Jwt:ExpireMinutes"] ?? "60")),
                signingCredentials: credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private string GetFrontendBaseUrl()
        {
            if (!Uri.TryCreate(_config["Urls:FrontendBaseUrl"]?.Trim(), UriKind.Absolute, out var frontendUrl) ||
                frontendUrl.Scheme is not ("https" or "http") ||
                frontendUrl.UserInfo.Length > 0 || frontendUrl.Query.Length > 0 || frontendUrl.Fragment.Length > 0)
            {
                throw new InvalidOperationException("Urls:FrontendBaseUrl must be an absolute HTTP(S) URL without credentials, a query, or a fragment.");
            }

            return frontendUrl.AbsoluteUri.TrimEnd('/');
        }

        private async Task SendWelcomeEmailAsync(Investors investor)
        {
            try
            {
                var body = CreateWelcomeEmailTemplate(investor.FullName, GetFrontendBaseUrl());
                await _emailService.SendEmailAsync(investor.Email, WelcomeEmailSubject, body);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Welcome email failed ({ErrorType}). The account remains activated.", ex.GetType().Name);
            }
        }

        private static string CreateWelcomeEmailTemplate(string fullName, string appUrl)
        {
            return CreateEmailTemplate(
                fullName,
                "Chào mừng bạn đến với WMP",
                "Tài khoản của bạn đã được kích hoạt. Hãy tạo tài khoản theo dõi đầu tiên, chẳng hạn như tiền mặt hoặc ngân hàng, rồi thêm tài sản hiện có.",
                "Welcome to WMP",
                "Your account is active. To get started, create your first account, such as a cash or bank account, and add the assets you already hold.",
                "Mở WMP / Open WMP",
                appUrl);
        }

        private static string CreateEmailTemplate(
            string fullName, string vietnameseTitle, string vietnameseBody,
            string englishTitle, string englishBody, string buttonText, string link)
        {
            var name = WebUtility.HtmlEncode(fullName);
            var safeLink = WebUtility.HtmlEncode(link);

            return $"""
                <div style="background-color:#fdf2f8;padding:24px 12px;font-family:Arial,sans-serif;color:#1e293b;">
                    <div style="max-width:600px;margin:0 auto;background-color:#ffffff;border:1px solid #fbcfe8;border-radius:16px;">
                        <div style="background-color:#fce7f3;border-radius:15px 15px 0 0;padding:18px 24px;color:#9d174d;font-weight:bold;">
                            Wealth Management Platform
                        </div>
                        <div style="padding:24px;font-size:16px;line-height:1.55;">
                            <div lang="vi">
                                <h1 style="margin:0 0 10px;color:#be185d;font-size:22px;">{vietnameseTitle}</h1>
                                <p style="margin:0 0 8px;">Chào <strong>{name}</strong>,</p>
                                <p style="margin:0;">{vietnameseBody}</p>
                            </div>
                            <div lang="en" style="border-top:1px solid #fbcfe8;margin-top:20px;padding-top:20px;">
                                <h2 style="margin:0 0 10px;color:#be185d;font-size:20px;">{englishTitle}</h2>
                                <p style="margin:0 0 8px;">Hi <strong>{name}</strong>,</p>
                                <p style="margin:0;">{englishBody}</p>
                            </div>
                            <p style="margin:24px 0;text-align:center;">
                                <a href="{safeLink}" style="display:inline-block;padding:12px 20px;background-color:#be185d;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:bold;">{buttonText}</a>
                            </p>
                            <p style="margin:0;color:#475569;font-size:13px;">
                                <span lang="vi">Nếu nút không hoạt động, hãy mở liên kết dưới đây.</span><br>
                                <span lang="en">If the button doesn’t work, open the link below.</span><br>
                                <a href="{safeLink}" style="color:#be185d;word-break:break-all;">{safeLink}</a>
                            </p>
                            <p style="margin:24px 0 0;color:#64748b;font-size:13px;">Đội ngũ WMP / The WMP Team</p>
                        </div>
                    </div>
                </div>
                """;
        }
    }
}
