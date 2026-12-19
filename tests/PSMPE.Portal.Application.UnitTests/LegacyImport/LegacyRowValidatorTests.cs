using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyRowValidatorTests
{
    private static LegacyMemberRow Row(string no = "PE0001", string email = "juan@example.com", bool keep = true,
        string last = "Santos", string first = "Juan", string emailAsListed = "x", string birthAsListed = "",
        DateOnly? birth = null, string status = "Expired", DateOnly? renewal = null) => new()
    {
        MembershipNo = no, Email = email, EmailAsListed = emailAsListed == "x" ? email : emailAsListed, Keep = keep,
        LastName = last, FirstName = first, BirthdateAsListed = birthAsListed, Birthdate = birth,
        Status = status, RenewalDueDate = renewal,
    };

    [Fact]
    public void CleanRow_HasNoProblems()
    {
        var problems = LegacyRowValidator.Validate([Row()]);
        Assert.Empty(problems[0]);
    }

    [Theory]
    [InlineData("", "MISSING_ID")]
    [InlineData("PE12", "MISSING_ID")]
    public void BadMembershipNo_IsBlocked(string no, string expected) =>
        Assert.Contains(expected, LegacyRowValidator.Validate([Row(no: no)])[0]);

    [Theory]
    [InlineData("o'brien@gmail.com")]
    [InlineData("muñoz@gmail.com")]
    public void EmailIdentityCannotUseAsUserName_IsBlocked(string email) =>
        Assert.Contains("BAD_EMAIL", LegacyRowValidator.Validate([Row(email: email)])[0]);

    [Fact]
    public void MissingSplitName_IsBlocked() =>
        Assert.Contains("NAME_CHECK", LegacyRowValidator.Validate([Row(first: "")])[0]);

    [Fact]
    public void EmailListedButUnusable_IsBlocked()
    {
        Assert.Contains("BAD_EMAIL", LegacyRowValidator.Validate([Row(email: "", emailAsListed: "juan at yahoo")])[0]);
        Assert.Contains("BAD_EMAIL", LegacyRowValidator.Validate([Row(email: "juan@nodot")])[0]);
    }

    [Fact]
    public void NoEmailAtAll_IsAllowed() =>
        Assert.Empty(LegacyRowValidator.Validate([Row(email: "", emailAsListed: "")])[0]);

    [Fact]
    public void BirthdateProblems_AreBlocked()
    {
        Assert.Contains("BAD_BIRTHDATE", LegacyRowValidator.Validate([Row(birthAsListed: "someday")])[0]);
        Assert.Contains("BAD_BIRTHDATE", LegacyRowValidator.Validate([Row(birthAsListed: "x", birth: new DateOnly(2015, 1, 1))])[0]);
        Assert.Empty(LegacyRowValidator.Validate([Row(birthAsListed: "x", birth: new DateOnly(1970, 1, 1))])[0]);
    }

    [Fact]
    public void StatusRules()
    {
        Assert.Contains("BAD_STATUS", LegacyRowValidator.Validate([Row(status: "Paid")])[0]);
        Assert.Contains("ACTIVE_NO_DATE", LegacyRowValidator.Validate([Row(status: "Active")])[0]);
        Assert.Empty(LegacyRowValidator.Validate([Row(status: "active", renewal: new DateOnly(2026, 12, 31))])[0]);
    }

    [Fact]
    public void DuplicatesAmongKeptRows_AreBlocked_NotKeptRowsIgnored()
    {
        var problems = LegacyRowValidator.Validate([
            Row(no: "PE0001", email: "a@example.com"),
            Row(no: "pe0001", email: "b@example.com"),
            Row(no: "PE0002", email: "c@example.com"),
            Row(no: "PE0003", email: "C@example.com"),
            Row(no: "PE0002", email: "c@example.com", keep: false),
        ]);
        Assert.Contains("DUP_ID", problems[0]);
        Assert.Contains("DUP_ID", problems[1]);
        Assert.Contains("DUP_EMAIL", problems[2]);
        Assert.Contains("DUP_EMAIL", problems[3]);
        Assert.Empty(problems[4]);
    }

    [Fact]
    public void DuplicateGroupWithNoKeptRow_IsReportedOnEveryVersion()
    {
        var problems = LegacyRowValidator.Validate([Row(no: "PE0007", keep: false), Row(no: "PE0007", keep: false)]);
        Assert.All(problems, p => Assert.Contains("DUP_ID_NO_KEEP", p));
    }
}
