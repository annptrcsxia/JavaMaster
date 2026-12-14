using JavaMaster.Api.Services;
using Xunit;

namespace JavaMaster.Api.Tests.Services;

public class JavaRunnerServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void IsRunnableCode_RefusesBlankSource(string? code)
    {
        Assert.False(JavaRunnerService.IsRunnableCode(code));
    }

    [Fact]
    public void IsRunnableCode_RefusesSourceOverTheLimit()
    {
        var code = new string('a', JavaRunnerService.MaxCodeChars + 1);

        Assert.False(JavaRunnerService.IsRunnableCode(code));
    }

    [Fact]
    public void IsRunnableCode_AcceptsTheStarterProgram()
    {
        const string code = "class Main {\n    public static void main(String[] args) { }\n}";

        Assert.True(JavaRunnerService.IsRunnableCode(code));
    }

    [Fact]
    public void IsRunnableCode_AcceptsSourceExactlyAtTheLimit()
    {
        var code = new string('a', JavaRunnerService.MaxCodeChars);

        Assert.True(JavaRunnerService.IsRunnableCode(code));
    }
}
