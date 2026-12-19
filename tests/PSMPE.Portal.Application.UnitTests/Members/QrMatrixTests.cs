using PSMPE.Portal.Application.Members;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class QrMatrixTests
{
    [Fact]
    public void Encode_a_short_id_gives_a_21_module_version_1_code_without_quiet_zone()
    {
        var grid = QrMatrix.Encode("MC000123");

        Assert.Equal(21, grid.Length);
        Assert.All(grid, row => Assert.Equal(21, row.Length));
        // Top-left finder pattern: the first row starts with 7 dark modules, the last of the pattern's rows too.
        Assert.All(grid[0].Take(7), dark => Assert.True(dark));
        Assert.All(grid[6].Take(7), dark => Assert.True(dark));
        Assert.False(grid[1][1]); // the finder's light ring
    }

    [Fact]
    public void Encode_is_deterministic_and_depends_on_the_text()
    {
        Assert.Equal(QrMatrix.Encode("MC000123"), QrMatrix.Encode("MC000123"));
        Assert.NotEqual(QrMatrix.Encode("MC000123"), QrMatrix.Encode("MC000124"));
    }
}
