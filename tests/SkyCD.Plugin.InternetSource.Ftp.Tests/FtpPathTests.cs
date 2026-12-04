using SkyCD.Plugin.InternetSource.Ftp.Sources;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class FtpPathTests
{
    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/", "/")]
    [InlineData("a/b", "/a/b")]
    [InlineData("/a//b/", "/a/b")]
    [InlineData("/a/./b", "/a/b")]
    [InlineData("/a/../b", "/b")]
    [InlineData("/a/../../b", "/b")]
    [InlineData(@"\a\b", "/a/b")]
    public void Normalize_ProducesAnAbsoluteSlashPath(string? path, string expected) =>
        Assert.Equal(expected, FtpPath.Normalize(path));

    [Theory]
    [InlineData("/a", "b", "/a/b")]
    [InlineData("/", "b", "/b")]
    [InlineData("/a", "/b", "/b")]
    [InlineData("/a", "..", "/a")]
    public void Combine_JoinsPaths(string directory, string name, string expected) =>
        Assert.Equal(expected, FtpPath.Combine(directory, name));
}
