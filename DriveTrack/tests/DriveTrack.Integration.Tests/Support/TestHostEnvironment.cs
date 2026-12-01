using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DriveTrack.Integration.Tests.Support;

internal sealed class TestHostEnvironment : IHostEnvironment
{
    // Production by default, so a test must opt into diagnostics deliberately.
    public string EnvironmentName { get; set; } = Environments.Production;

    public string ApplicationName { get; set; } = "DriveTrack.Tests";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
