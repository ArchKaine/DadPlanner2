using System;
using System.IO;
using DadPlanner2.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DadPlanner2.Tests;

[TestClass]
public sealed class GitHubUpdateServiceTests
{
    [TestMethod]
    public void IsNewerVersion_ComparesReleaseTagToCurrentVersion()
    {
        Assert.IsTrue(GitHubUpdateService.IsNewerVersion("v1.2.0", new Version(1, 1, 0)));
        Assert.IsFalse(GitHubUpdateService.IsNewerVersion("v1.1.0", new Version(1, 1, 0)));
        Assert.IsFalse(GitHubUpdateService.IsNewerVersion("v1.0.9", new Version(1, 1, 0)));
    }

    [TestMethod]
    public void IsNewerVersion_RejectsTagsWithoutSemanticVersion()
    {
        Assert.ThrowsException<InvalidDataException>(
            () => GitHubUpdateService.IsNewerVersion("latest", new Version(1, 0, 0)));
    }
}
