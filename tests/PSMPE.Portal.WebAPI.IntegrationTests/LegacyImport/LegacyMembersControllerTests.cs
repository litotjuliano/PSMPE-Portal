using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyMembersControllerTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyMembersControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> TokenForAsync(string role)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await _client.CreatePrivilegedUserAsync(users, role)).Token;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url).WithBearer(token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return _client.SendAsync(request);
    }

    private async Task<ApplicationUser> ReloadAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId.ToString()))!;
    }

    [Fact]
    public async Task Get_ReturnsLegacyDetails()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var dto = await (await SendAsync(HttpMethod.Get, $"/api/admin/legacy-members/{member.Id}", token))
            .Content.ReadFromJsonAsync<LegacyAccountDto>();

        Assert.True(dto!.IsLegacy);
        Assert.False(dto.IsClaimed);
        Assert.Equal(user.Email, dto.Email);
        Assert.Equal("TESTER, LEGACY", dto.LegacyFullName);
        Assert.Equal("Expired", dto.MemberStatus);
    }

    [Fact]
    public async Task Endpoints_RequireMemberManagement()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Member);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ClaimLink_ToExistingEmail_ReturnsALink()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<SendLegacyClaimLinkResponse>();
        Assert.Equal(user.Email, body!.SentTo);
        Assert.Contains("/claim-account?userId=", body.DevClaimLink);
    }

    [Fact]
    public async Task ClaimLink_WithNewEmail_ChangesTheEmailFirst()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);
        var newEmail = $"{Guid.NewGuid()}@example.com";

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(newEmail));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await ReloadAsync(user.Id);
        Assert.Equal(newEmail, reloaded.Email);
        Assert.Equal(newEmail, reloaded.UserName);
        Assert.False(reloaded.EmailConfirmed);
    }

    [Fact]
    public async Task ClaimLink_PlaceholderWithoutNewEmail_IsRejected()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("EMAIL_REQUIRED", await response.Content.ReadAsStringAsync());
    }
    [Fact]
    public async Task ClaimLink_EmailUsedAsAnotherAccountsUserName_IsRejected()
    {
        var originalEmail = $"legacy-pe{Guid.NewGuid():N}@invalid.local";
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: originalEmail);
        var target = $"{Guid.NewGuid()}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var other = new ApplicationUser { UserName = target, Email = $"{Guid.NewGuid()}@example.com", DisplayName = "Other" };
            Assert.True((await users.CreateAsync(other)).Succeeded);
        }
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(target));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("EMAIL_IN_USE", await response.Content.ReadAsStringAsync());
        Assert.Equal(originalEmail, (await ReloadAsync(user.Id)).Email);
    }


    [Fact]
    public async Task ClaimLink_EmailUsedByAnotherAccount_IsRejected()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (other, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(other.Email));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("EMAIL_IN_USE", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ClaimLink_ForAlreadyClaimedAccount_IsRejected()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var u = await users.FindByIdAsync(user.Id.ToString());
            u!.LegacyClaimedAt = DateTimeOffset.UtcNow;
            await users.UpdateAsync(u);
        }
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("LEGACY_ALREADY_CLAIMED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AssistedActivation_ActivatesWithATemporaryPasswordThatMustBeChanged()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);
        var email = $"{Guid.NewGuid()}@example.com";

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation", token,
            new AssistedActivationRequest(email, "Phone"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AssistedActivationResponse>();
        Assert.Equal(email, body!.Email);
        var reloaded = await ReloadAsync(user.Id);
        Assert.True(reloaded.EmailConfirmed);
        Assert.True(reloaded.MustChangePassword);
        Assert.NotNull(reloaded.LegacyClaimedAt);
        Assert.Equal(DataPrivacyConsent.CurrentVersion, reloaded.DataPrivacyConsentVersion);

        var login = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, body.TemporaryPassword)))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(login!.MustChangePassword);
    }

    [Theory]
    [InlineData("", "Phone", "EMAIL_REQUIRED")]
    [InlineData("someone@example.com", "", "IDENTITY_CHECK_REQUIRED")]
    [InlineData("someone@example.com", "Guess", "IDENTITY_CHECK_REQUIRED")]
    public async Task AssistedActivation_RejectsMissingInputs(string email, string identityCheck, string code)
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation", token,
            new AssistedActivationRequest(email, identityCheck));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UsersList_FiltersAndFlagsLegacyAccounts()
    {
        var (unclaimed, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var json = await (await SendAsync(HttpMethod.Get, $"/api/admin/users?legacy=Unclaimed&search={unclaimed.Email}&pageSize=100", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.True(row.GetProperty("isLegacyImport").GetBoolean());
        Assert.False(row.GetProperty("isLegacyClaimed").GetBoolean());

        var none = await (await SendAsync(HttpMethod.Get, $"/api/admin/users?legacy=None&search={unclaimed.Email}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, none.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task MembersList_FiltersAndFlagsLegacyMembers()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var json = await (await SendAsync(HttpMethod.Get, $"/api/members?legacy=Unclaimed&search={member.MembershipNo}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.True(row.GetProperty("isLegacyImport").GetBoolean());
        Assert.False(row.GetProperty("isLegacyClaimed").GetBoolean());

        var claimed = await (await SendAsync(HttpMethod.Get, $"/api/members?legacy=Claimed&search={member.MembershipNo}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, claimed.GetProperty("totalCount").GetInt32());
    }
}
