using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.WebAPI.IntegrationTests.Infrastructure;

public class DataProtectionKeysTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    [Fact]
    public async Task ProtectingData_PersistsTheKeyRingInTheDatabase()
    {
        using var scope = factory.Services.CreateScope();
        var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");

        var protectedValue = protector.Protect("hello");

        Assert.Equal("hello", protector.Unprotect(protectedValue));
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.DataProtectionKeys.AnyAsync());
    }
}
