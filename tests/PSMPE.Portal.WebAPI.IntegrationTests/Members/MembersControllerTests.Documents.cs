using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Common.Models;
using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.Members.Dtos;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Authorization;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.Controllers;
using Xunit;

namespace PSMPE.Portal.WebAPI.IntegrationTests.Members;

/// <summary>ID card and certificate downloads, and the copies stored at approval. Shares MembersControllerTests'
/// fixture and helpers (the class is partial for exactly this).</summary>
public partial class MembersControllerTests
{
    private sealed class ThrowingDocumentService : IMembershipDocumentService
    {
        public Task<Result<GeneratedDocument>> GetIdCardAsync(Guid memberId, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<Result<GeneratedDocument>> GetCertificateAsync(Guid memberId, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task IssueStoredCopiesAsync(MemberDto member, CancellationToken ct = default) => throw new InvalidOperationException("boom");
    }

    /// <summary>An admin-created member taken through RMP verification and approval - Active, numbered, with a certificate number.</summary>
    private async Task<MemberDto> CreateApprovedMemberAsync()
    {
        var user = await CreateUserAsync();
        var controller = CreateController();
        var created = await controller.Create(BuildCreateRequest(user.Id), CancellationToken.None);
        var dto = Assert.IsType<MemberDto>(Assert.IsType<OkObjectResult>(created.Result).Value);
        await VerifyRmpAsync(controller, dto.Id);
        Assert.IsType<NoContentResult>(await controller.Approve(dto.Id, ApproveWithPayment($"PE{Guid.NewGuid():N}"[..10], "MC" + Guid.NewGuid().ToString("N")[..8]), CancellationToken.None));
        var approved = (await _memberService.GetByIdAsync(dto.Id))!;
        Assert.Equal(MembershipStatus.Active, approved.Status);
        return approved;
    }

    private async Task ChangeMemberAsync(Guid memberId, Action<PSMPE.Portal.Domain.Entities.Member> change)
    {
        var db = _scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await db.Members.SingleAsync(m => m.Id == memberId);
        change(member);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task IdCard_returns_jpeg_for_active_member()
    {
        var member = await CreateApprovedMemberAsync();

        var result = await CreateController().GetMemberIdCard(member.Id, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.StartsWith("PSMPE-ID-", file.FileDownloadName);
        Assert.Equal(0xFF, file.FileContents[0]);
        Assert.Equal(0xD8, file.FileContents[1]);
    }

    [Fact]
    public async Task IdCard_400_for_expired_member()
    {
        var member = await CreateApprovedMemberAsync();
        await ChangeMemberAsync(member.Id, m => { m.Status = MembershipStatus.Expired; m.RenewalDueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-60); });

        var result = await CreateController().GetMemberIdCard(member.Id, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task IdCard_400_for_pending_member()
    {
        var user = await CreateUserAsync();
        var created = await CreateController().Create(BuildCreateRequest(user.Id), CancellationToken.None);
        var dto = Assert.IsType<MemberDto>(Assert.IsType<OkObjectResult>(created.Result).Value);

        var result = await CreateController().GetMemberIdCard(dto.Id, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task IdCard_404_for_unknown_member()
    {
        var result = await CreateController().GetMemberIdCard(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task IdCard_400_for_unencodable_membership_no()
    {
        var member = await CreateApprovedMemberAsync();
        await ChangeMemberAsync(member.Id, m => m.MembershipNo = "PÉ0012");

        var result = await CreateController().GetMemberIdCard(member.Id, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("barcode", bad.Value!.ToString());
    }

    [Fact]
    public async Task Certificate_returns_pdf_when_number_present()
    {
        var member = await CreateApprovedMemberAsync();

        var result = await CreateController().GetMemberCertificate(member.Id, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.StartsWith("PSMPE-Certificate-", file.FileDownloadName);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(file.FileContents, 0, 4));
    }

    [Fact]
    public async Task Certificate_400_with_enter_number_message_for_migrated_member_without_CertificateNo()
    {
        var member = await CreateApprovedMemberAsync();
        await ChangeMemberAsync(member.Id, m => m.CertificateNo = null);

        var result = await CreateController().GetMemberCertificate(member.Id, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("Enter the certificate number", bad.Value!.ToString());
    }

    [Fact]
    public async Task Certificate_400_with_enter_date_message_for_member_without_issue_date()
    {
        var member = await CreateApprovedMemberAsync();
        await ChangeMemberAsync(member.Id, m => m.CertificateIssuedOn = null);

        var result = await CreateController().GetMemberCertificate(member.Id, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("certificate issue date", bad.Value!.ToString());
    }

    [Fact]
    public async Task IdCard_still_works_for_migrated_member_without_CertificateNo()
    {
        var member = await CreateApprovedMemberAsync();
        await ChangeMemberAsync(member.Id, m => m.CertificateNo = null);

        var result = await CreateController().GetMemberIdCard(member.Id, CancellationToken.None);

        Assert.IsType<FileContentResult>(result);
    }

    [Fact]
    public async Task Approve_stores_IdCard_copy_and_certificate_copy()
    {
        var member = await CreateApprovedMemberAsync();

        var idCard = await _memberUploadService.GetAsync(member.UserId, UploadKind.IdCard);
        var certificate = await _memberUploadService.GetAsync(member.UserId, UploadKind.MembershipCertificate);

        Assert.Equal("image/jpeg", idCard!.Value.ContentType);
        Assert.Equal("application/pdf", certificate!.Value.ContentType);
    }

    [Fact]
    public async Task Download_overwrites_stored_copy()
    {
        var member = await CreateApprovedMemberAsync();
        await _memberUploadService.DeleteAllForUserAsync(member.UserId);
        Assert.Null(await _memberUploadService.GetAsync(member.UserId, UploadKind.IdCard));

        await CreateController().GetMemberIdCard(member.Id, CancellationToken.None);
        await CreateController().GetMemberCertificate(member.Id, CancellationToken.None);

        Assert.NotNull(await _memberUploadService.GetAsync(member.UserId, UploadKind.IdCard));
        Assert.NotNull(await _memberUploadService.GetAsync(member.UserId, UploadKind.MembershipCertificate));
    }

    [Fact]
    public async Task Approve_succeeds_even_if_document_generation_throws()
    {
        var user = await CreateUserAsync();
        var controller = CreateController(documents: new ThrowingDocumentService());
        var created = await controller.Create(BuildCreateRequest(user.Id), CancellationToken.None);
        var dto = Assert.IsType<MemberDto>(Assert.IsType<OkObjectResult>(created.Result).Value);
        await VerifyRmpAsync(controller, dto.Id);

        var result = await controller.Approve(dto.Id, ApproveWithPayment($"PE{Guid.NewGuid():N}"[..10]), CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.NotNull((await _memberService.GetByIdAsync(dto.Id))!.ApprovedAt);
    }

    [Fact]
    public async Task Upload_of_pdf_allowed_for_MembershipCertificate_kind()
    {
        var user = await CreateUserAsync();
        await using var pdf = new MemoryStream(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 test"));

        var result = await _memberUploadService.UploadAsync(user.Id, UploadKind.MembershipCertificate, pdf, "membership-certificate.pdf", pdf.Length);

        Assert.True(result.Succeeded, result.Error);
    }

    [Theory]
    [InlineData(nameof(MembersController.GetMemberIdCard))]
    [InlineData(nameof(MembersController.GetMemberCertificate))]
    public void Document_endpoints_require_the_Members_View_permission(string action)
    {
        var attribute = Assert.Single(typeof(MembersController).GetMethod(action)!
            .GetCustomAttributes(typeof(RequirePermissionAttribute), inherit: true).Cast<RequirePermissionAttribute>());

        Assert.Contains(Permissions.Members.View, attribute.Permissions);
    }
}
