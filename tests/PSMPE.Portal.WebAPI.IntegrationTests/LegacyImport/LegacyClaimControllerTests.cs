using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyClaimControllerTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyClaimControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private (HttpClient Client, RecordingEmailSender Sender) ClientWithRecordingEmail()
    {
        var sender = new RecordingEmailSender();
        var client = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(sender);
        })).CreateClient();
        return (client, sender);
    }

    private async Task<(Guid UserId, string Token)> RequestLinkAsync(string email)
    {
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(email));
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
        Assert.NotNull(body!.DevClaimLink);
        return AuthTestHelpers.ParseVerificationLink(body.DevClaimLink!);
    }

    [Fact]
    public async Task Request_ForUnclaimedLegacy_EmailsALink()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (client, sender) = ClientWithRecordingEmail();

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(user.Email!));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(user.Email, sender.Recipients);
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
        Assert.Contains("/claim-account?userId=", body!.DevClaimLink);
    }

    [Fact]
    public async Task Request_ForUnknownDeactivatedOrPlaceholder_GivesSameMessageAndSendsNothing()
    {
        var (deceased, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, status: MembershipStatus.Deactivated);
        var (placeholder, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var (client, sender) = ClientWithRecordingEmail();
        var known = await (await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim",
            new LegacyClaimRequest((await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services)).User.Email!)))
            .Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();

        foreach (var email in new[] { $"{Guid.NewGuid()}@example.com", deceased.Email!, placeholder.Email! })
        {
            var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(email));
            var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(known!.Message, body!.Message);
            Assert.Null(body.DevClaimLink);
            Assert.DoesNotContain(email, sender.Recipients);
        }
    }

    [Fact]
    public async Task Preview_WithValidToken_ShowsNameAndMembershipNo()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/preview", new LegacyClaimPreviewRequest(userId, token));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimPreviewResponse>();
        Assert.Equal(member.MembershipNo, body!.MembershipNo);
        Assert.Equal(user.Email, body.Email);
    }

    [Fact]
    public async Task Preview_WithBadToken_IsRejected()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/preview", new LegacyClaimPreviewRequest(user.Id, "not-a-token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_ActivatesTheAccount_AndSignsIn()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.False(string.IsNullOrEmpty(auth!.Token));
        Assert.False(auth.MustChangePassword);

        using var scope = _factory.Services.CreateScope();
        var reloaded = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString());
        Assert.True(reloaded!.EmailConfirmed);
        Assert.NotNull(reloaded.LegacyClaimedAt);
        Assert.Equal(DataPrivacyConsent.CurrentVersion, reloaded.DataPrivacyConsentVersion);

        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(user.Email!, "Password123!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Complete_TokenCannotBeReused()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: true));

        var again = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Other123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Complete_WithoutConsent_IsRejected_AndAccountStaysUnclaimed()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: false));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString()))!.LegacyClaimedAt);
    }

    [Fact]
    public async Task Complete_WithWeakPassword_ReturnsPolicyErrors()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "short", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("PasswordTooShort", await response.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var reloaded = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString());
        Assert.Null(reloaded!.LegacyClaimedAt);
        Assert.False(reloaded.EmailConfirmed);
        Assert.False(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().HasPasswordAsync(reloaded));
    }

    [Fact]
    public async Task Complete_WithAPasswordResetToken_IsRejected()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        string resetToken;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            resetToken = await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(user.Id.ToString()))!);
        }

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(user.Id, resetToken, "Password123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_ClearsFailedLoginCountAndLockout()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
            stored.AccessFailedCount = 3;
            stored.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
            Assert.True((await users.UpdateAsync(stored)).Succeeded);
        }

        var (userId, token) = await RequestLinkAsync(user.Email!);
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var verify = _factory.Services.CreateScope();
        var reloaded = await verify.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString());
        Assert.Equal(0, reloaded!.AccessFailedCount);
        Assert.Null(reloaded.LockoutEnd);
    }
}
