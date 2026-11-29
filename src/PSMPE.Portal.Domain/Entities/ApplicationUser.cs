using Microsoft.AspNetCore.Identity;

namespace PSMPE.Portal.Domain.Entities;

public class ApplicationUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// When the account holder gave data privacy consent (RA 10173) at sign-up. Null for accounts
    /// that never went through public registration - seeded accounts and admin-created ones
    /// (<see cref="ApplicationUser"/> rows made by AdminController), plus anyone who registered
    /// before consent was recorded. Null therefore means "no consent on record", not "refused".
    /// </summary>
    public DateTimeOffset? DataPrivacyConsentAt { get; set; }

    /// <summary>
    /// Which revision of the consent wording was accepted, so a later change to the text doesn't
    /// silently reinterpret past consent as agreement to the new terms. Paired with
    /// <see cref="DataPrivacyConsentAt"/> - both set together or both null.
    /// </summary>
    public string? DataPrivacyConsentVersion { get; set; }

    /// <summary>
    /// When a verification email was last successfully handed to the mail provider for this
    /// account - set by registration, the public resend, and the admin single/bulk resend, and only
    /// on success. Lets the admin Users list show that a link has already gone out, so an admin
    /// doesn't send the same person a second one by accident. Null if none has been sent (or the
    /// account predates this column). It records a send, not a delivery.
    /// </summary>
    public DateTimeOffset? VerificationEmailLastSentAt { get; set; }

    /// <summary>Created by the legacy directory import (see docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md),
    /// not by registration. Such an account starts with no password and an unconfirmed email.</summary>
    public bool IsLegacyImport { get; set; }

    /// <summary>The --batch name of the import run that created this account; scopes --rollback.</summary>
    public string? LegacyImportBatch { get; set; }

    /// <summary>When the legacy member (or staff on their behalf) activated the account. Null = unclaimed:
    /// nothing may email the account except the legacy claim flow.</summary>
    public DateTimeOffset? LegacyClaimedAt { get; set; }

    /// <summary>Set when staff activate an account with a temporary password (legacy assisted
    /// activation). The sign-in response carries it and the web app forces a password change before
    /// anything else; AccountController.ChangeMyPassword clears it.</summary>
    public bool MustChangePassword { get; set; }
}
