using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;
using Xunit;

namespace PSMPE.Portal.WebAPI.IntegrationTests.Auth;

public class AuthControllerTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public AuthControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static (Guid UserId, string Token) ParseVerificationLink(string link)
    {
        var uri = new Uri(link);
        var query = QueryHelpers.ParseQuery(uri.Query);
        return (Guid.Parse(query["userId"]!), query["token"]!);
    }

    private async Task<(string Email, Guid UserId, string Token)> RegisterAsync(string? username = null)
    {
        var email = $"{Guid.NewGuid()}@example.com";
        var register = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(email, "Password123!", "Test User", username, DataPrivacyConsent: true));
        var body = await register.Content.ReadFromJsonAsync<RegisterResponse>();
        var (userId, token) = ParseVerificationLink(body!.DevVerificationLink!);
        return (email, userId, token);
    }

    [Fact]
    public async Task Register_ReturnsNoTokenAndADevVerificationLink()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(email, "Password123!", "Test User", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RegisterResponse>();
        Assert.NotNull(body);
        Assert.Equal(email, body!.Email);
        Assert.NotNull(body.DevVerificationLink);
    }

    [Fact]
    public async Task Login_BeforeVerifying_ReturnsForbiddenWithEmailNotConfirmedCode()
    {
        var (email, _, _) = await RegisterAsync();

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("EMAIL_NOT_CONFIRMED", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task VerifyEmail_WithValidToken_ConfirmsAndReturnsWorkingAuthResponse()
    {
        var (email, userId, token) = await RegisterAsync();

        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var verifyBody = await verify.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(verifyBody);
        Assert.False(string.IsNullOrWhiteSpace(verifyBody!.Token));
        Assert.Contains("Member", verifyBody.Roles);

        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task VerifyEmail_WithTamperedToken_ReturnsBadRequest()
    {
        var (_, userId, _) = await RegisterAsync();

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, "not-a-real-token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ResendVerificationEmail_ForExistingUnverifiedAccount_ReturnsWorkingLink()
    {
        var (email, _, _) = await RegisterAsync();

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/resend-verification-email", new ResendVerificationEmailRequest(email));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ResendVerificationEmailResponse>();
        Assert.NotNull(body!.DevVerificationLink);

        var (userId, token) = ParseVerificationLink(body.DevVerificationLink!);
        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
    }

    private HttpClient CreateClientWithFailingEmail() =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddScoped<IEmailSender, ThrowingEmailSender>();
        })).CreateClient();

    [Fact]
    public async Task Register_WhenTheVerificationEmailCannotBeSent_StillCreatesTheAccountAndSaysSo()
    {
        var client = CreateClientWithFailingEmail();
        var email = $"{Guid.NewGuid()}@example.com";

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(email, "Password123!", "Test User", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RegisterResponse>();
        Assert.False(body!.EmailSent);
        Assert.Equal(email, body.Email);
        Assert.Contains("Resend", body.Message);

        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.False(user!.EmailConfirmed);
        Assert.Null(user.VerificationEmailLastSentAt);
    }

    [Fact]
    public async Task Register_RecordsWhenTheVerificationEmailWasSent()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(email, "Password123!", "Test User", DataPrivacyConsent: true));

        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.NotNull(user!.VerificationEmailLastSentAt);
    }

    [Fact]
    public async Task ResendVerificationEmail_RecordsWhenItWasSent()
    {
        var (email, _, _) = await RegisterAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(email))!;
            user.VerificationEmailLastSentAt = null;
            await users.UpdateAsync(user);
        }

        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/resend-verification-email", new ResendVerificationEmailRequest(email));

        using var checkScope = _factory.Services.CreateScope();
        var reloaded = await checkScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.NotNull(reloaded!.VerificationEmailLastSentAt);
    }

    [Fact]
    public async Task Register_WhenTheEmailIsSent_ReportsEmailSent()
    {
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest($"{Guid.NewGuid()}@example.com", "Password123!", "Test User", DataPrivacyConsent: true));

        var body = await response.Content.ReadFromJsonAsync<RegisterResponse>();
        Assert.True(body!.EmailSent);
    }

    [Fact]
    public async Task ResendVerificationEmail_WhenTheEmailCannotBeSent_ReturnsServiceUnavailableNotA500()
    {
        var (email, _, _) = await RegisterAsync();
        var client = CreateClientWithFailingEmail();

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/resend-verification-email",
            new ResendVerificationEmailRequest(email));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Contains("try again", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ForgotPassword_WhenTheEmailCannotBeSent_ReturnsServiceUnavailableNotA500()
    {
        var (email, userId, token) = await RegisterAsync();
        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var client = CreateClientWithFailingEmail();

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Contains("try again", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ResendVerificationEmail_ForNonexistentEmail_StillReturnsGenericOk()
    {
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/resend-verification-email",
            new ResendVerificationEmailRequest($"{Guid.NewGuid()}@example.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ResendVerificationEmailResponse>();
        Assert.Null(body!.DevVerificationLink);
    }

    [Fact]
    public async Task Register_ThenVerify_ReturnsJwtWithMemberRole()
    {
        var (_, userId, token) = await RegisterAsync();

        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        var verifyBody = await verify.Content.ReadFromJsonAsync<AuthResponse>();

        Assert.Contains("Member", verifyBody!.Roles);
        Assert.False(string.IsNullOrWhiteSpace(verifyBody.Token));
    }

    [Fact]
    public async Task VerifyEmail_ReturnsJwtWithSeededMemberPermissionClaims()
    {
        var (_, userId, token) = await RegisterAsync();

        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        var verifyBody = await verify.Content.ReadFromJsonAsync<AuthResponse>();

        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.ReadJwtToken(verifyBody!.Token);
        var permissionClaims = jwt.Claims.Where(c => c.Type == Permissions.ClaimType).Select(c => c.Value).ToList();

        Assert.Contains(Permissions.Content.Create, permissionClaims);
        Assert.Contains(Permissions.Content.Update, permissionClaims);
        Assert.DoesNotContain(Permissions.Content.Delete, permissionClaims);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        var (email, userId, token) = await RegisterAsync();
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "WrongPassword!"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_WithDistinctUsername_PersistsIt()
    {
        var username = $"user{Guid.NewGuid():N}"[..15];
        var (email, userId, token) = await RegisterAsync(username);
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var available = await _client.GetFromNewClientIpAsync($"/api/auth/username-available?username={username}");
        var isAvailable = await available.Content.ReadFromJsonAsync<bool>();
        Assert.False(isAvailable);
    }

    [Fact]
    public async Task Register_WithCollidingUsername_ReturnsConflict()
    {
        var username = $"user{Guid.NewGuid():N}"[..15];
        await RegisterAsync(username);

        var secondEmail = $"{Guid.NewGuid()}@example.com";
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(secondEmail, "Password123!", "Test User", username, DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Register_WithoutUsername_PreservesExistingBehavior()
    {
        var (email, userId, token) = await RegisterAsync();
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Register_WithoutDataPrivacyConsent_IsRejected()
    {
        var email = $"{Guid.NewGuid()}@example.com";

        // DataPrivacyConsent defaults to false, so this mirrors both an explicit refusal and a
        // caller that omits the field entirely.
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(email, "Password123!", "Test User"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // The account must not exist afterwards - a rejected consent can't leave a partial user.
        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Register_WithConsent_PersistsTimestampAndVersion()
    {
        var before = DateTimeOffset.UtcNow;
        var (email, _, _) = await RegisterAsync();

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.NotNull(user!.DataPrivacyConsentAt);
        Assert.False(string.IsNullOrWhiteSpace(user.DataPrivacyConsentVersion));
        // Stamped from the server clock at registration, not supplied by the caller.
        Assert.InRange(user.DataPrivacyConsentAt!.Value, before, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task DataPrivacyConsentStatus_RequiresAuthentication()
    {
        var response = await _client.GetAsync("/api/auth/me/data-privacy-consent");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DataPrivacyConsentStatus_ForFreshlyRegisteredUser_NeedsNoConsent()
    {
        var (_, userId, token) = await RegisterAsync();
        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        var auth = await verify.Content.ReadFromJsonAsync<AuthResponse>();

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        var status = await client.GetFromJsonAsync<DataPrivacyConsentStatusResponse>("/api/auth/me/data-privacy-consent");

        Assert.False(status!.NeedsConsent);
        Assert.Equal(status.CurrentVersion, status.ConsentedVersion);
        Assert.NotNull(status.ConsentedAt);
    }

    /// <summary>
    /// The re-consent path that matters: an account holding *stale* consent (what every existing
    /// user looks like the moment the wording version is bumped) must be told it needs consent,
    /// and posting must clear that without any client-supplied version.
    /// </summary>
    [Fact]
    public async Task GiveDataPrivacyConsent_ClearsStaleConsent()
    {
        var (email, userId, token) = await RegisterAsync();
        var verify = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));
        var auth = await verify.Content.ReadFromJsonAsync<AuthResponse>();

        // Simulate a wording change by ageing this user's recorded version.
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            user!.DataPrivacyConsentVersion = "1999-01-01";
            await userManager.UpdateAsync(user);
        }

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        var before = await client.GetFromJsonAsync<DataPrivacyConsentStatusResponse>("/api/auth/me/data-privacy-consent");
        Assert.True(before!.NeedsConsent);
        Assert.Equal("1999-01-01", before.ConsentedVersion);

        var post = await client.PostAsync("/api/auth/me/data-privacy-consent", null);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var after = await post.Content.ReadFromJsonAsync<DataPrivacyConsentStatusResponse>();

        Assert.False(after!.NeedsConsent);
        Assert.Equal(after.CurrentVersion, after.ConsentedVersion);

        // And it stuck, rather than only being right in the response body.
        var reread = await client.GetFromJsonAsync<DataPrivacyConsentStatusResponse>("/api/auth/me/data-privacy-consent");
        Assert.False(reread!.NeedsConsent);
    }

    [Fact]
    public async Task ForgotPassword_ForNonexistentEmail_StillReturnsGenericOk()
    {
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest($"{Guid.NewGuid()}@example.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ForgotPasswordResponse>();
        Assert.Null(body!.DevResetLink);
    }

    [Fact]
    public async Task ForgotPassword_ForUnverifiedAccount_StillReturnsGenericOkWithNoLink()
    {
        var (email, _, _) = await RegisterAsync();

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ForgotPasswordResponse>();
        Assert.Null(body!.DevResetLink);
    }

    [Fact]
    public async Task ForgotPassword_ThenResetPassword_AllowsLoginWithNewPassword()
    {
        var (email, userId, token) = await RegisterAsync();
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var forgot = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));
        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        var forgotBody = await forgot.Content.ReadFromJsonAsync<ForgotPasswordResponse>();
        Assert.NotNull(forgotBody!.DevResetLink);

        var (resetUserId, resetToken) = ParseVerificationLink(forgotBody.DevResetLink!);
        var reset = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/reset-password",
            new ResetPasswordRequest(resetUserId, resetToken, "NewPassword456!"));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        var loginWithNewPassword = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "NewPassword456!"));
        Assert.Equal(HttpStatusCode.OK, loginWithNewPassword.StatusCode);

        var loginWithOldPassword = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, loginWithOldPassword.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_WithTamperedToken_ReturnsBadRequest()
    {
        var (_, userId, token) = await RegisterAsync();
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/reset-password",
            new ResetPasswordRequest(userId, "not-a-real-token", "NewPassword456!"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_WithWeakPassword_ReturnsValidationProblem()
    {
        var (email, userId, token) = await RegisterAsync();
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        var forgot = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));
        var forgotBody = await forgot.Content.ReadFromJsonAsync<ForgotPasswordResponse>();
        var (resetUserId, resetToken) = ParseVerificationLink(forgotBody!.DevResetLink!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/reset-password",
            new ResetPasswordRequest(resetUserId, resetToken, "weak"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.True(problem.TryGetProperty("errors", out _));
    }

    private async Task<(string Email, Guid UserId, string Token)> CreateUnclaimedLegacyUserAsync()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "Legacy", IsLegacyImport = true };
        Assert.True((await users.CreateAsync(user)).Succeeded);
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        return (email, user.Id, token);
    }

    [Fact]
    public async Task ResendVerificationEmail_ForUnclaimedLegacyAccount_ReturnsGenericOkAndSendsNothing()
    {
        var (email, _, _) = await CreateUnclaimedLegacyUserAsync();
        var sender = new RecordingEmailSender();
        var client = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(sender);
        })).CreateClient();

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/resend-verification-email",
            new ResendVerificationEmailRequest(email));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ResendVerificationEmailResponse>();
        Assert.Null(body!.DevVerificationLink);
        Assert.Empty(sender.Recipients);
    }

    [Fact]
    public async Task VerifyEmail_ForUnclaimedLegacyAccount_IsRejectedAndDoesNotConfirm()
    {
        var (email, userId, token) = await CreateUnclaimedLegacyUserAsync();

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/verify-email", new VerifyEmailRequest(userId, token));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.False(user!.EmailConfirmed);
    }

    [Fact]
    public async Task Login_ForUnclaimedLegacyAccount_PointsToTheClaimPage()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(user.Email!, "anything123A"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("LEGACY_UNCLAIMED", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Register_WithUnclaimedLegacyEmail_PointsToTheClaimPage()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(user.Email!, "Password123!", "Someone", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("LEGACY_UNCLAIMED_ACCOUNT", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_CarriesMustChangePassword_AndChangingThePasswordClearsIt()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            // No role on purpose: a Member-role account without a Member row would be stopped by
            // MembershipAccessMiddleware, which is not what this test is about.
            var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "Temp", EmailConfirmed = true, MustChangePassword = true };
            await users.CreateAsync(user, "Temp1234A");
        }

        var first = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Temp1234A")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(first!.MustChangePassword);

        var change = new HttpRequestMessage(HttpMethod.Post, "/api/account/me/password")
        {
            Content = JsonContent.Create(new { currentPassword = "Temp1234A", newPassword = "NewPass123A" }),
        }.WithBearer(first.Token);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(change)).StatusCode);

        var second = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "NewPass123A")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.False(second!.MustChangePassword);
    }
}
