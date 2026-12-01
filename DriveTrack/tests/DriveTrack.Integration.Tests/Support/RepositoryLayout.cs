namespace DriveTrack.Integration.Tests.Support;

internal static class RepositoryLayout
{
    public static DirectoryInfo SolutionRoot { get; } = FindSolutionRoot();

    public static DirectoryInfo Source { get; } =
        new(Path.Combine(SolutionRoot.FullName, "src"));

    public static string ProjectFile(string projectName) =>
        Path.Combine(Source.FullName, projectName, $"{projectName}.csproj");

    public static string ProjectDirectory(string projectName) =>
        Path.Combine(Source.FullName, projectName);

    private static DirectoryInfo FindSolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DriveTrack.sln")))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"Could not locate DriveTrack.sln above '{AppContext.BaseDirectory}'.");
    }
}
