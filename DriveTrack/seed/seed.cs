// Wipes the dev database and applies dev-seed.sql. The dev stack must be running.
// Run from anywhere:  dotnet run DriveTrack/seed/seed.cs   (or: dotnet DriveTrack/seed/seed.cs)
using System.Diagnostics;
using System.Runtime.CompilerServices;

var sqlPath = Path.Combine(Path.GetDirectoryName(ThisFile())!, "dev-seed.sql");

var psql = new ProcessStartInfo("docker")
{
    ArgumentList =
    {
        "exec", "-i", "drivetrack-dev-db-1",
        "psql", "-q", "-U", "drivetrack", "-d", "drivetrack", "-v", "ON_ERROR_STOP=1",
    },
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
};

using var process = Process.Start(psql)!;
await process.StandardInput.WriteAsync(await File.ReadAllTextAsync(sqlPath));
process.StandardInput.Close();
await process.StandardOutput.ReadToEndAsync();
await process.WaitForExitAsync();

if (process.ExitCode != 0)
{
    Console.Error.WriteLine("Seeding failed (is the dev stack running?).");
    return process.ExitCode;
}

Console.WriteLine("Seeded. Every account's password is Qw123456.");
return 0;

static string ThisFile([CallerFilePath] string path = "") => path;
