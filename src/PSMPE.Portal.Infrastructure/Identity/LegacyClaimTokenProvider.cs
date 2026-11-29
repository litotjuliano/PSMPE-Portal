using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Infrastructure.Identity;

public class LegacyClaimTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public LegacyClaimTokenProviderOptions()
    {
        Name = LegacyAccount.ClaimTokenProvider;
        TokenLifespan = LegacyAccount.ClaimLinkLifetime;
    }
}

/// <summary>Signs legacy claim links. Separate from the default provider so claim links can live
/// 14 days without lengthening password-reset/verification links, and so a reset token can never
/// be replayed as a claim token. Tokens embed the security stamp, so they stop working once the
/// account gets a password.</summary>
public class LegacyClaimTokenProvider(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<LegacyClaimTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
    : DataProtectorTokenProvider<ApplicationUser>(dataProtectionProvider, options, logger);
