using System.Text.RegularExpressions;
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class TemporaryPasswordGeneratorTests
{
    [Fact]
    public void Generate_IsThreeReadableGroupsThatSatisfyThePasswordPolicy()
    {
        for (var i = 0; i < 200; i++)
        {
            var p = TemporaryPasswordGenerator.Generate();
            Assert.Matches(new Regex("^[A-HJ-NP-Za-hj-np-z2-9]{4}-[A-HJ-NP-Za-hj-np-z2-9]{4}-[A-HJ-NP-Za-hj-np-z2-9]{4}$"), p);
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.DoesNotContain(p, c => "0O1lIo".Contains(c));
        }
    }

    [Fact]
    public void Generate_IsNotRepeated() =>
        Assert.Equal(50, Enumerable.Range(0, 50).Select(_ => TemporaryPasswordGenerator.Generate()).Distinct().Count());
}
