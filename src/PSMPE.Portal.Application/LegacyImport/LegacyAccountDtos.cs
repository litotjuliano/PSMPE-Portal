namespace PSMPE.Portal.Application.LegacyImport;

// Public self-claim (LegacyClaimController).
public record LegacyClaimRequest(string Email);

public record LegacyClaimRequestResponse(string Message, string? DevClaimLink = null);

public record LegacyClaimPreviewRequest(Guid UserId, string Token);

public record LegacyClaimPreviewResponse(string DisplayName, string? MembershipNo, string Email);

/// <summary>DataPrivacyConsent defaults to false so an omitted field fails closed.</summary>
public record CompleteLegacyClaimRequest(Guid UserId, string Token, string NewPassword, bool DataPrivacyConsent = false);

// Admin (LegacyMembersController).
public record LegacyAccountDto(
    bool IsLegacy,
    bool IsClaimed,
    DateTimeOffset? ClaimedAt,
    string Email,
    bool HasPlaceholderEmail,
    string? LegacyFullName,
    string? LegacyMemberClass,
    string? LegacyNotes,
    string? ImportBatch,
    string MemberStatus);

public record SendLegacyClaimLinkRequest(string? Email);

public record SendLegacyClaimLinkResponse(string SentTo, string? DevClaimLink = null);

public record AssistedActivationRequest(string Email, string IdentityCheck);

public record AssistedActivationResponse(string Email, string TemporaryPassword);
