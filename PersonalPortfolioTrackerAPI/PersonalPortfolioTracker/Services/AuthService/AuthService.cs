using Google.Apis.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PersonalPortfolioTracker.Common.Exceptions;
using PersonalPortfolioTracker.Common.Helper;
using PersonalPortfolioTracker.Data.Entities;
using PersonalPortfolioTracker.Data.Repositories;
using PersonalPortfolioTracker.Models.Requests;
using PersonalPortfolioTracker.Models.Responses;
using PersonalPortfolioTracker.Services.EmailService;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;

namespace PersonalPortfolioTracker.Services.AuthService
{
    public class AuthService : IAuthService
    {
        private const string ActivationEmailSubject = "Kích hoạt tài khoản | Activate your account";
        private const string ResetEmailSubject = "Đặt lại mật khẩu | Reset your password";
        private const string WelcomeEmailSubject = "Chào mừng bạn đến với WMP | Welcome to WMP";
        private const string ActivationRequiredMessage = "Your account is not activated yet. Check your inbox for a new activation email. If it’s missing, check Spam or Junk.";

        private readonly IUnitOfWork _uow;
        private readonly IConfiguration _config;
        private readonly EmailSenderService _emailService;
        private readonly ILogger<AuthService> _logger;

        public AuthService(IUnitOfWork uow, IConfiguration config, EmailSenderService emailService, ILogger<AuthService> logger)
        {
            _uow = uow;
            _config = config;
            _emailService = emailService;
            _logger = logger;
        }

        public async Task<bool> RegisterAsync(RegisterRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) || string.IsNullOrWhiteSpace(request.FullName) || string.IsNullOrWhiteSpace(request.PasswordConfirmation))
                throw new ArgumentException("Please fill full field to create new account.");

            var normalizedEmail = request.Email.Trim().ToLowerInvariant();

            var isEmailExists = await _uow.Repository<Investors>()
                .FindByCondition(i => i.Email == normalizedEmail).IgnoreQueryFilters().AnyAsync();

            if (isEmailExists)
                throw new InvalidOperationException("Email is being used by another user.");

            if (request.Password.CompareTo(request.PasswordConfirmation) != 0)
                throw new InvalidOperationException("Passwords are not match.");

            var newInvestor = new Investors
            {
                Email = normalizedEmail,
                FullName = request.FullName,
                HashPassword = BCrypt.Net.BCrypt.HashPassword(request.Password),
                CreatedAt = VietnamTime.Now(),
                UpdatedAt = VietnamTime.Now(),
                IsActivated = false,
                IsDeleted = false,
                IsAdmin = false,
            };

            _uow.Repository<Investors>().Create(newInvestor);

            var success = await _uow.SaveAsync() > 0;

            if (!success)
                return false;

            var token = GenerateActivationToken(newInvestor.ID);
            var activationLink = BuildFrontendUrl("/activate", token);

            var emailBody = CreateActivationEmailTemplate(newInvestor.FullName, activationLink);
            await _emailService.SendEmailAsync(newInvestor.Email, ActivationEmailSubject, emailBody);

            return true;
        }

        public async Task<LoginResponse> LoginAysnc(LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                throw new ArgumentException("Please fill full field to login.");

            var normalizedEmail = request.Email.Trim().ToLowerInvariant();

            var existingInvestor = await _uow.Repository<Investors>()
                .FindByCondition(i => i.Email == normalizedEmail, true).IgnoreQueryFilters().FirstOrDefaultAsync();

            if (existingInvestor == null)
                throw new KeyNotFoundException("Entered email is not available, please create new account to use our service.");

            if (string.IsNullOrWhiteSpace(request.Password))
                throw new ForbiddenException("Your account does not have a password set. Please log in with Google or set a new password using the \"Forgot Password\" feature.");

            if (string.IsNullOrEmpty(existingInvestor.HashPassword))
            {
                throw new ForbiddenException("This account was created via Google. Please use Google Login or 'Forgot Password' to set a password.");
            }

            bool isValidPassword = BCrypt.Net.BCrypt.Verify(request.Password, existingInvestor.HashPassword);

            if (!isValidPassword)
                throw new UnauthorizedAccessException("Password is incorrect, please try again.");

            if (existingInvestor.IsDeleted)
                throw new ForbiddenException("Your account has been disabled. Please contact support.");

            if (!existingInvestor.IsActivated)
            {
                var token = GenerateActivationToken(existingInvestor.ID);
                var activationLink = BuildFrontendUrl("/activate", token);
                var emailBody = CreateActivationEmailTemplate(existingInvestor.FullName, activationLink);
                await _emailService.SendEmailAsync(existingInvestor.Email, ActivationEmailSubject, emailBody);

                throw new ForbiddenException(ActivationRequiredMessage);
            }

            existingInvestor.LastLoginAt = VietnamTime.Now();

            await _uow.SaveAsync();

            return new LoginResponse(
                GenerateJwtToken(existingInvestor),
                existingInvestor.Email,
                existingInvestor.FullName,
                existingInvestor.IsAdmin ? "Admin" : "Investor"
            );
        }

        public async Task<LoginResponse> GoogleLoginAsync(GoogleLoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.IDToken))
                throw new ArgumentException("Missing Google id_token.");

            var clientId = _config["Authentication:Google:ClientId"]
                           ?? throw new Exception("Google ClientId is missing");

            GoogleJsonWebSignature.Payload payload;
            try
            {
                payload = await GoogleJsonWebSignature.ValidateAsync(
                    request.IDToken,
                    new GoogleJsonWebSignature.ValidationSettings
                    {
                        Audience = new[] { clientId }
                    });
            }
            catch
            {
                throw new UnauthorizedAccessException("Invalid Google token.");
            }

            var email = payload.Email;
            if (string.IsNullOrWhiteSpace(email))
                throw new UnauthorizedAccessException("Google account has no email.");

            var investor = await _uow.Repository<Investors>().FindByCondition(i => i.Email == email, true).IgnoreQueryFilters().FirstOrDefaultAsync();

            bool isNewUser = false;

            if (investor == null)
            {
                isNewUser = true;

                investor = new Investors
                {
                    Email = email,
                    FullName = string.IsNullOrWhiteSpace(payload.Name) ? email : payload.Name,
                    HashPassword = null,                     // không cần password
                    IsActivated = true,                         // Google thì cho active luôn
                    IsDeleted = false,
                    CreatedAt = VietnamTime.Now(),
                    UpdatedAt = VietnamTime.Now(),
                    IsAdmin = false,
                };

                _uow.Repository<Investors>().Create(investor);
            }

            if (investor.IsDeleted)
                throw new ForbiddenException("Your account has been disabled. Please contact support.");

            // nếu vì lý do gì đó IsActivated == false thì cho activate luôn
            if (!investor.IsActivated)
            {
                investor.IsActivated = true;
                investor.UpdatedAt = VietnamTime.Now();
            }

            investor.LastLoginAt = VietnamTime.Now();

            await _uow.SaveAsync();

            if (isNewUser)
            {
                await SendWelcomeEmailAsync(investor);
            }

            return new LoginResponse
            (
                GenerateJwtToken(investor),
                investor.Email,
                investor.FullName,
                investor.IsAdmin ? "Admin" : "Investor"
            );
        }

        public async Task<bool> ChangePasswordAsync(ClaimsPrincipal user, ChangePasswordRequest dto)
        {
            var existingInvestor = await _uow.Repository<Investors>()
                .FindByCondition(i => i.ID == (CurrentUserHelper.GetInvestorId(user)), true).FirstOrDefaultAsync();

            if (existingInvestor == null)
                throw new UnauthorizedAccessException("Invalid account.");

            var isValidPassword = BCrypt.Net.BCrypt.Verify(dto.OldPassword, existingInvestor.HashPassword);
            if (!isValidPassword)
                throw new InvalidOperationException("Old password is incorrect.");

            if (!(dto.NewPassword.Equals(dto.NewPasswordConfirmation)))
                throw new InvalidOperationException("New password does not match.");

            var hashPassword = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
            existingInvestor.HashPassword = hashPassword;

            existingInvestor.UpdatedAt = VietnamTime.Now();

            return await _uow.SaveAsync() > 0;
        }

        public async Task<bool> ResetPasswordAsync(ResetPasswordRequest request)
        {
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();

            var existingInvestor = await _uow.Repository<Investors>()
                .FindByCondition(i => i.Email == normalizedEmail).FirstOrDefaultAsync();

            if (existingInvestor == null)
                throw new KeyNotFoundException("Account not found.");

            if (existingInvestor.IsDeleted)
                throw new ForbiddenException("Your account has been disabled.");

            if (!existingInvestor.IsActivated)
            {
                var token = GenerateActivationToken(existingInvestor.ID);
                var activationLink = BuildFrontendUrl("/activate", token);

                var emailBody = CreateActivationEmailTemplate(existingInvestor.FullName, activationLink);
                await _emailService.SendEmailAsync(existingInvestor.Email, ActivationEmailSubject, emailBody);

                throw new ForbiddenException(ActivationRequiredMessage);
            }

            var resetToken = GenerateResetPasswordToken(existingInvestor.ID);
            var resetLink = BuildFrontendUrl("/confirm-reset-password", resetToken);
            var resetBody = CreateEmailTemplate(
                existingInvestor.FullName,
                "Đặt lại mật khẩu",
                "Bạn đã yêu cầu đặt lại mật khẩu. Dùng nút bên dưới để chọn mật khẩu mới. Nếu bạn không gửi yêu cầu này, bạn có thể bỏ qua email.",
                "Reset your password",
                "We received a request to reset your password. Use the button below to choose a new one. If you did not make this request, you can ignore this email.",
                "Đặt lại mật khẩu / Reset password",
                resetLink);

            await _emailService.SendEmailAsync(existingInvestor.Email, ResetEmailSubject, resetBody);

            return true;
        }

        public async Task<bool> ResetPasswordFromTokenAsync(string token, ResetPasswordConfirmationRequest dto)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:Key"];
            var handler = new JwtSecurityTokenHandler();

            var tokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true
            };

            try
            {
                var principal = handler.ValidateToken(token, tokenValidationParameters, out var validatedToken);
                var investorIdClaim = principal.FindFirst("investorId");
                if (investorIdClaim == null)
                    throw new UnauthorizedAccessException("Invalid or expired token.");

                var investorId = Guid.Parse(investorIdClaim.Value);
                var investor = await _uow.Repository<Investors>()
                    .FindByCondition(i => i.ID == investorId, true).FirstOrDefaultAsync();
                if (investor == null)
                    throw new KeyNotFoundException("Account not found.");

                if (investor.IsDeleted)
                    throw new ForbiddenException("Your account has been disabled.");

                if (!(dto.NewPassword.Equals(dto.NewPasswordConfirmation)))
                    throw new ArgumentException("New password does not match.");

                var purpose = principal.FindFirst("purpose")?.Value;
                if (purpose != "reset_password") throw new UnauthorizedAccessException("Invalid token purpose.");

                investor.HashPassword = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
                investor.UpdatedAt = VietnamTime.Now();

                return await _uow.SaveAsync() > 0;
            }
            catch
            {
                throw;
            }
        }

        public async Task<bool> ActivateAccountAsync(string token)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:Key"];

            var handler = new JwtSecurityTokenHandler();

            var tokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true
            };

            var principal = handler.ValidateToken(token, tokenValidationParameters, out var validatedToken);
            var investorIdClaim = principal.FindFirst("investorId");
            if (investorIdClaim == null)
                throw new UnauthorizedAccessException("Invalid or expired token.");

            var investorId = Guid.Parse(investorIdClaim.Value);
            var investor = await _uow.Repository<Investors>().FindByCondition(i => i.ID == investorId, true).FirstOrDefaultAsync();
            if (investor == null)
                throw new KeyNotFoundException("Account not found.");

            if (investor.IsActivated)
                throw new InvalidOperationException("Account is already activated.");

            investor.IsActivated = true;
            investor.UpdatedAt = VietnamTime.Now();

            var success = await _uow.SaveAsync() > 0;

            if (success)
            {
                await SendWelcomeEmailAsync(investor);
            }

            return success;
        }

        private string GenerateResetPasswordToken(Guid investorId)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:Key"];
            var expireMinutes = 15;

            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim("investorId", investorId.ToString()),
                new Claim("purpose", "reset_password")
            };

            var token = new JwtSecurityToken(
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(expireMinutes),
                signingCredentials: credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private string GenerateJwtToken(Investors user)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:Key"];
            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("investorId", user.ID.ToString()),
                new Claim("email", user.Email),
                new Claim(
    ClaimTypes.Role,
    user.IsAdmin ? "Admin" : "Investor"
)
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

        private string GenerateActivationToken(Guid investorId)
        {
            var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY")
                      ?? _config["Jwt:Key"]
                      ?? throw new Exception("JWT key is missing");

            var jwtIssuer = _config["Jwt:Issuer"];
            var jwtAudience = _config["Jwt:Audience"];
            var expireMinutes = int.Parse(_config["Jwt:ExpireMinutes"] ?? "60");

            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

            var claims = new[] { new Claim("investorId", investorId.ToString()) };

            var token = new JwtSecurityToken(
                issuer: jwtIssuer,
                audience: jwtAudience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(expireMinutes),
                signingCredentials: credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private string BuildFrontendUrl(string path, string token)
        {
            return $"{GetFrontendBaseUrl()}{path}?token={WebUtility.UrlEncode(token)}";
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

        private static string CreateActivationEmailTemplate(string fullName, string link)
        {
            return CreateEmailTemplate(
                fullName,
                "Kích hoạt tài khoản",
                "Dùng nút bên dưới để xác nhận địa chỉ email và kích hoạt tài khoản WMP của bạn.",
                "Activate your account",
                "Use the button below to confirm your email address and activate your WMP account.",
                "Kích hoạt tài khoản / Activate account",
                link);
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
