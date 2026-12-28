using System.ComponentModel.DataAnnotations;

namespace PersonalPortfolioTracker.Models.Requests
{
    public record GoogleLoginRequest([Required, StringLength(8192)] string IDToken);

    public record MfaVerificationRequest(
        [Required, RegularExpression("^[0-9A-F]{64}$")] string Challenge,
        [Required, RegularExpression("^[0-9]{6}$")] string Code);

    public record DisableMfaRequest([Required, RegularExpression("^[0-9]{6}$")] string Code);
}
