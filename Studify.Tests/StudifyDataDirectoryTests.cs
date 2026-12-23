using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Studify.Services;

namespace Studify.Tests;

public class StudifyDataDirectoryTests
{
    private sealed class FakeEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Studify";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void Resolve_UsesAppDataWhenVariableIsEmpty()
    {
        var root = Path.Combine(Path.GetTempPath(), "studify-root");
        var previous = Environment.GetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable);

        try
        {
            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, null);
            Assert.Equal(Path.Combine(root, "App_Data"), StudifyDataDirectory.Resolve(new FakeEnvironment(root)));

            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, "  ");
            Assert.Equal(Path.Combine(root, "App_Data"), StudifyDataDirectory.Resolve(new FakeEnvironment(root)));
        }
        finally
        {
            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, previous);
        }
    }

    [Fact]
    public void Resolve_SupportsAbsoluteAndRelativePaths()
    {
        var root = Path.Combine(Path.GetTempPath(), "studify-root");
        var absolute = Path.Combine(Path.GetTempPath(), "studify-data-absolute");
        var previous = Environment.GetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable);

        try
        {
            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, absolute);
            Assert.Equal(Path.GetFullPath(absolute), StudifyDataDirectory.Resolve(new FakeEnvironment(root)));

            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, "custom-data");
            Assert.Equal(Path.GetFullPath(Path.Combine(root, "custom-data")), StudifyDataDirectory.Resolve(new FakeEnvironment(root)));
        }
        finally
        {
            Environment.SetEnvironmentVariable(StudifyDataDirectory.EnvironmentVariable, previous);
        }
    }
}
