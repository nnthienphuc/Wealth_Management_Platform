namespace PersonalPortfolioTracker.Models.Responses
{
    public record LoginResponse(string Token, string Email, string FullName, string Role);
    public record MfaChallengeResponse(string Challenge, string? SetupKey, string Email);
    public record GoogleSignInResponse(LoginResponse? Session, MfaChallengeResponse? Mfa);
}
