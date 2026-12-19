using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.Common.Models;
using PSMPE.Portal.Application.Members.Dtos;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.Members;

public partial class MembershipDocumentService(
    IMemberService memberService, IMemberUploadService uploadService, IApplicationDbContext db,
    ILogger<MembershipDocumentService> logger) : IMembershipDocumentService
{
    public async Task<Result<GeneratedDocument>> GetIdCardAsync(Guid memberId, CancellationToken cancellationToken = default)
    {
        var member = await memberService.GetByIdAsync(memberId, cancellationToken);
        if (member is null)
        {
            return Result<GeneratedDocument>.NotFound($"Member '{memberId}' was not found.");
        }

        var blocker = MembershipDocumentRules.IdCardBlocker(member);
        if (blocker is not null)
        {
            return Result<GeneratedDocument>.Failure(blocker);
        }

        byte[] card;
        try
        {
            card = await RenderIdCardAsync(member, cancellationToken);
        }
        catch (ArgumentException)
        {
            return Result<GeneratedDocument>.Failure(
                "This member's Membership ID contains characters that cannot be printed on the ID card barcode.");
        }

        await StoreCopyAsync(member.UserId, UploadKind.IdCard, "id-card.jpg", card, cancellationToken);
        return Result<GeneratedDocument>.Success(new GeneratedDocument(card, "image/jpeg", $"PSMPE-ID-{SafeFileName(member.MembershipNo)}.jpg"));
    }

    public async Task<Result<GeneratedDocument>> GetCertificateAsync(Guid memberId, CancellationToken cancellationToken = default)
    {
        var member = await memberService.GetByIdAsync(memberId, cancellationToken);
        if (member is null)
        {
            return Result<GeneratedDocument>.NotFound($"Member '{memberId}' was not found.");
        }

        var blocker = MembershipDocumentRules.CertificateBlocker(member);
        if (blocker is not null)
        {
            return Result<GeneratedDocument>.Failure(blocker);
        }

        var certificate = await RenderCertificateAsync(member, cancellationToken);
        await StoreCopyAsync(member.UserId, UploadKind.MembershipCertificate, "membership-certificate.pdf", certificate, cancellationToken);
        return Result<GeneratedDocument>.Success(
            new GeneratedDocument(certificate, "application/pdf", $"PSMPE-Certificate-{SafeFileName(member.CertificateNo)}.pdf"));
    }

    public async Task IssueStoredCopiesAsync(MemberDto member, CancellationToken cancellationToken = default)
    {
        // Each document is independent: a bad Membership ID must not stop the certificate, and vice versa.
        if (MembershipDocumentRules.IdCardBlocker(member) is null)
        {
            try
            {
                var card = await RenderIdCardAsync(member, cancellationToken);
                await StoreCopyAsync(member.UserId, UploadKind.IdCard, "id-card.jpg", card, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Member {MemberId} was approved, but their ID card could not be generated.", member.Id);
            }
        }

        if (MembershipDocumentRules.CertificateBlocker(member) is null)
        {
            try
            {
                var certificate = await RenderCertificateAsync(member, cancellationToken);
                await StoreCopyAsync(member.UserId, UploadKind.MembershipCertificate, "membership-certificate.pdf", certificate, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Member {MemberId} was approved, but their certificate could not be generated.", member.Id);
            }
        }
    }

    private async Task<byte[]> RenderIdCardAsync(MemberDto member, CancellationToken cancellationToken)
    {
        byte[]? photo = null;
        var stored = await uploadService.GetAsync(member.UserId, UploadKind.Photo, cancellationToken);
        if (stored is not null)
        {
            await using var stream = stored.Value.Content;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            photo = buffer.ToArray();
        }

        return MembershipIdCardGenerator.Generate(new IdCardData(
            member.LastName, member.FirstName, member.MiddleName, MembershipDocumentRules.AddressLines(member),
            member.MembershipNo!.Trim(),
            MembershipDocumentRules.IdDate(MembershipDocumentRules.ManilaDate(member.ApprovedAt)),
            MembershipDocumentRules.IdDate(member.RenewalDueDate),
            MembershipDocumentRules.ClassLabel(member), photo));
    }

    private async Task<byte[]> RenderCertificateAsync(MemberDto member, CancellationToken cancellationToken)
    {
        var settings = await CertificateSettings.GetAsync(db, cancellationToken);
        return MembershipCertificateGenerator.Generate(new CertificateData(
            MembershipDocumentRules.CertificateName(member), MembershipDocumentRules.ClassLabel(member),
            member.CertificateNo!.Trim(), MembershipDocumentRules.OrdinalIssueDate(member.ApprovedAt ?? DateTimeOffset.UtcNow), settings));
    }

    /// <summary>The stored copy is a convenience; failing to store it must never stop the download.</summary>
    private async Task StoreCopyAsync(Guid userId, UploadKind kind, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new MemoryStream(content);
            var result = await uploadService.UploadAsync(userId, kind, stream, fileName, content.Length, cancellationToken);
            if (!result.Succeeded)
            {
                logger.LogWarning("Could not store the {Kind} copy for user {UserId}: {Error}", kind, userId, result.Error);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not store the {Kind} copy for user {UserId}.", kind, userId);
        }
    }

    private static string SafeFileName(string? value) => UnsafeFileNameChars().Replace(value ?? "member", "_");

    [GeneratedRegex("[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeFileNameChars();
}
