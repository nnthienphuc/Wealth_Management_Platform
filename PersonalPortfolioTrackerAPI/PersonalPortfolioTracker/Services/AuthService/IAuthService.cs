using PersonalPortfolioTracker.Models.Requests;
using PersonalPortfolioTracker.Models.Responses;

namespace PersonalPortfolioTracker.Services.AuthService
{
    public interface IAuthService
    {
        Task<GoogleSignInResponse> GoogleLoginAsync(GoogleLoginRequest request);
        Task<LoginResponse> VerifyMfaAsync(MfaVerificationRequest request, Guid? enrollmentInvestorId = null);
        Task<bool> IsMfaEnabledAsync(Guid investorId);
        Task<MfaChallengeResponse> StartMfaSetupAsync(Guid investorId, GoogleLoginRequest request);
        Task<LoginResponse> DisableMfaAsync(Guid investorId, string code);
    }
}
