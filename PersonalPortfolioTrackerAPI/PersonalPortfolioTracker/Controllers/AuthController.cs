using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PersonalPortfolioTracker.Common.Controller;
using PersonalPortfolioTracker.Common.Helper;
using PersonalPortfolioTracker.Models.Requests;
using PersonalPortfolioTracker.Services.AuthService;

namespace PersonalPortfolioTracker.Controllers
{
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AuthController(IAuthService service) : BaseController
    {
        [AllowAnonymous]
        [HttpPost("google-login")]
        public async Task<IActionResult> GoogleLogin([FromBody] GoogleLoginRequest request)
        {
            return Ok(await service.GoogleLoginAsync(request));
        }

        [AllowAnonymous]
        [HttpPost("verify-mfa")]
        public async Task<IActionResult> VerifyMfa([FromBody] MfaVerificationRequest request)
        {
            return Ok(await service.VerifyMfaAsync(request));
        }

        [HttpGet("mfa")]
        public async Task<IActionResult> GetMfaStatus() =>
            Ok(new { enabled = await service.IsMfaEnabledAsync(CurrentUserHelper.GetInvestorId(User)) });

        [HttpPost("mfa/setup")]
        public async Task<IActionResult> StartMfaSetup([FromBody] GoogleLoginRequest request) =>
            Ok(await service.StartMfaSetupAsync(CurrentUserHelper.GetInvestorId(User), request));

        [HttpPost("mfa/enable")]
        public async Task<IActionResult> EnableMfa([FromBody] MfaVerificationRequest request) =>
            Ok(await service.VerifyMfaAsync(request, CurrentUserHelper.GetInvestorId(User)));

        [HttpPost("mfa/disable")]
        public async Task<IActionResult> DisableMfa([FromBody] DisableMfaRequest request) =>
            Ok(await service.DisableMfaAsync(CurrentUserHelper.GetInvestorId(User), request.Code));
    }
}
