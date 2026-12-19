using PSMPE.Portal.WebAPI.Commands;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyImportCommandTests
{
    [Fact]
    public void IsInvocation_OnlyForTheCommandName()
    {
        Assert.True(LegacyImportCommand.IsInvocation(["legacy-import", "--file", "x.xlsx"]));
        Assert.False(LegacyImportCommand.IsInvocation([]));
        Assert.False(LegacyImportCommand.IsInvocation(["--urls", "http://*:8080"]));
    }

    [Fact]
    public void Parse_ImportArguments()
    {
        var a = LegacyImportCommand.Parse(["legacy-import", "--file", "/legacy/clean.xlsx", "--photos", "/legacy/photos",
            "--batch", "pass1", "--dry-run", "--mask-emails", "qa@example.com", "--report", "/legacy/r.xlsx"]);

        Assert.Null(a.Error);
        Assert.Equal("/legacy/clean.xlsx", a.File);
        Assert.Equal("/legacy/photos", a.PhotoDirectory);
        Assert.Equal("pass1", a.Batch);
        Assert.True(a.DryRun);
        Assert.Equal("qa@example.com", a.MaskEmailsInbox);
        Assert.Equal("/legacy/r.xlsx", a.ReportPath);
    }

    [Fact]
    public void Parse_Rollback()
    {
        var a = LegacyImportCommand.Parse(["legacy-import", "--rollback", "pass1"]);
        Assert.Null(a.Error);
        Assert.Equal("pass1", a.RollbackBatch);
    }

    public static TheoryData<string[]> BadArgs => new()
    {
        new[] { "legacy-import" },
        new[] { "legacy-import", "--file", "x.xlsx" },
        new[] { "legacy-import", "--file", "x.xlsx", "--batch", "b", "--bogus" },
        new[] { "legacy-import", "--file", "x.xlsx", "--batch", "b", "--mask-emails", "not-an-email" },
        new[] { "legacy-import", "--file", "x.xlsx", "--batch", new string('x', 65) },
        new[] { "legacy-import", "--file", "x.xlsx", "--batch", " " },
        new[] { "legacy-import", "--rollback", "b", "--file", "x.xlsx" },
        new[] { "legacy-import", "--rollback", "b", "--dry-run" },
        new[] { "legacy-import", "--rollback", "b", "--batch", "b" },
    };

    [Theory]
    [MemberData(nameof(BadArgs))]
    public void Parse_Errors(string[] args) => Assert.NotNull(LegacyImportCommand.Parse(args).Error);
}
