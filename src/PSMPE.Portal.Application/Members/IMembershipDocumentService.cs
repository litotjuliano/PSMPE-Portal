using PSMPE.Portal.Application.Common.Models;
using PSMPE.Portal.Application.Members.Dtos;

namespace PSMPE.Portal.Application.Members;

/// <summary>A generated document ready to send to the browser.</summary>
public record GeneratedDocument(byte[] Content, string ContentType, string FileName);

/// <summary>
/// Membership ID card (JPEG) and certificate (PDF) for a member. Downloads always re-draw from the member's
/// current data, so what an admin prints is never stale, and overwrite the stored copy; approval also stores
/// a copy. See docs/superpowers/specs/2026-12-20-membership-id-card-design.md.
/// </summary>
public interface IMembershipDocumentService
{
    /// <summary>NotFound for an unknown member; Failure (with a message for the admin) when the member is not
    /// eligible or the Membership ID cannot be printed as a barcode.</summary>
    Task<Result<GeneratedDocument>> GetIdCardAsync(Guid memberId, CancellationToken cancellationToken = default);

    /// <summary>As the ID card, and the member must also have a certificate number.</summary>
    Task<Result<GeneratedDocument>> GetCertificateAsync(Guid memberId, CancellationToken cancellationToken = default);

    /// <summary>Best-effort, called after approval: stores whichever documents the member is eligible for.
    /// Never throws - the approval it follows has already committed.</summary>
    Task IssueStoredCopiesAsync(MemberDto member, CancellationToken cancellationToken = default);
}
