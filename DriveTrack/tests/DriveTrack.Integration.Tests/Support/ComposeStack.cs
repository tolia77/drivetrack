namespace DriveTrack.Integration.Tests.Support;

internal sealed class ComposeStack
{
    private const string GarageConfigFile = "garage.toml";
    private const string EnvExampleFile = ".env.example";

    // YAML indents: services: is 0, a service name 2, its settings 4.
    private const int ServiceIndent = 2;

    private const int SettingIndent = 4;

    private static readonly string[] EnvExampleLines = ReadLines(EnvExampleFile);

    private readonly string composeFile;

    private readonly string[] composeLines;

    private ComposeStack(string composeFile)
    {
        this.composeFile = composeFile;
        composeLines = ReadLines(composeFile);
        ObjectsInitScript = ReadObjectsInitScript();
    }

    public static ComposeStack Dev { get; } = new("compose.dev.yaml");

    public string FileName => composeFile;

    public string ObjectsInitScript { get; }

    public static byte[] GarageConfigBytes { get; } = ReadGarageConfig();

    public string GarageConfigMountTarget(string service) =>
        MountTargetOf(service, "./" + GarageConfigFile);

    public string VolumeTargetOf(string service, string volume) => MountTargetOf(service, volume);

    public string ImageOf(string service)
    {
        foreach (var line in ServiceBlock(service))
        {
            if (IndentOf(line) != SettingIndent)
            {
                continue;
            }

            var setting = line.TrimStart();

            if (setting.StartsWith("image:", StringComparison.Ordinal))
            {
                var image = setting["image:".Length..].Trim();

                if (image.Length == 0)
                {
                    break;
                }

                return image;
            }
        }

        throw new InvalidOperationException(
            $"Service '{service}' in '{composeFile}' declares no image.");
    }

    public string[] CommandOf(string service) => FlowSequence(service, "command");

    public string[] EntrypointOf(string service) => FlowSequence(service, "entrypoint");

    public IReadOnlyList<string> EnvironmentKeysOf(string service) =>
        EnvironmentOf(service).Select(entry => entry.Key).ToArray();

    // The raw value matters: ${X} with X unset forwards "", while ${X:-default} does not.
    public string EnvironmentValueOf(string service, string key)
    {
        foreach (var entry in EnvironmentOf(service))
        {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        throw new InvalidOperationException(
            $"Service '{service}' in '{composeFile}' declares no '{key}' in its 'environment:' "
                + "block, so a container brought up from this file is never given it.");
    }

    public IReadOnlyDictionary<string, string> DependenciesOf(string service)
    {
        var dependencies = new Dictionary<string, string>(StringComparer.Ordinal);
        string? current = null;

        foreach (var line in SettingBlock(service, "depends_on"))
        {
            var text = line.TrimStart();

            if (IndentOf(line) == SettingIndent + 2)
            {
                current = text.TrimEnd(':');
                dependencies[current] = string.Empty;
            }
            else if (current is not null && text.StartsWith("condition:", StringComparison.Ordinal))
            {
                dependencies[current] = text["condition:".Length..].Trim();
            }
        }

        return dependencies.Count != 0
            ? dependencies
            : throw new InvalidOperationException(
                $"Service '{service}' in '{composeFile}' declares no 'depends_on:'.");
    }

    public IReadOnlyList<string> PortsOf(string service)
    {
        var ports = SettingBlock(service, "ports")
            .Select(line => line.TrimStart())
            .Where(entry => entry.StartsWith("- ", StringComparison.Ordinal))
            .Select(entry => entry[2..].Trim().Trim('"', '\''))
            .ToArray();

        return ports.Length != 0
            ? ports
            : throw new InvalidOperationException(
                $"Service '{service}' in '{composeFile}' publishes no 'ports:'.");
    }

    private IEnumerable<string> SettingBlock(string service, string setting)
    {
        var inside = false;

        foreach (var line in ServiceBlock(service))
        {
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (IndentOf(line) == SettingIndent)
            {
                if (inside)
                {
                    yield break;
                }

                inside = line.TrimStart().StartsWith(setting + ":", StringComparison.Ordinal);
                continue;
            }

            if (inside)
            {
                yield return line;
            }
        }
    }

    private IReadOnlyList<KeyValuePair<string, string>> EnvironmentOf(string service)
    {
        var entries = new List<KeyValuePair<string, string>>();
        var inside = false;

        foreach (var line in ServiceBlock(service))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            if (IndentOf(line) == SettingIndent)
            {
                if (inside)
                {
                    break;
                }

                inside = line.TrimStart().StartsWith("environment:", StringComparison.Ordinal);
                continue;
            }

            if (!inside)
            {
                continue;
            }

            var entry = line.TrimStart();

            if (entry.StartsWith('#'))
            {
                continue;
            }

            var colon = entry.IndexOf(':');

            if (colon <= 0)
            {
                throw new InvalidOperationException(
                    $"'{composeFile}' holds a line under '{service}'s 'environment:' that names no "
                        + $"key: '{line}'.");
            }

            entries.Add(new KeyValuePair<string, string>(entry[..colon], entry[(colon + 1)..].Trim()));
        }

        if (entries.Count == 0)
        {
            throw new InvalidOperationException(
                $"Service '{service}' in '{composeFile}' declares no environment variables.");
        }

        return entries;
    }

    public static string EnvExample(string key)
    {
        var prefix = key + "=";

        foreach (var line in EnvExampleLines)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var value = line[prefix.Length..].Trim();

            if (value.Length == 0)
            {
                throw new InvalidOperationException($"'{EnvExampleFile}' leaves '{key}' blank.");
            }

            return value;
        }

        throw new InvalidOperationException($"'{EnvExampleFile}' declares no '{key}'.");
    }

    private string MountTargetOf(string service, string hostFile)
    {
        var inside = false;

        foreach (var line in ServiceBlock(service))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            if (IndentOf(line) == SettingIndent)
            {
                if (inside)
                {
                    break;
                }

                inside = line.TrimStart().StartsWith("volumes:", StringComparison.Ordinal);
                continue;
            }

            if (!inside)
            {
                continue;
            }

            var entry = line.TrimStart();

            if (entry.StartsWith('#'))
            {
                continue;
            }

            if (!entry.StartsWith("- ", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"'{composeFile}' holds a line under '{service}'s 'volumes:' that is not a list "
                        + $"item: '{line}'.");
            }

            // Short form "- <source>:<target>[:<mode>]"; a named volume has no source path and does not match.
            var mount = entry[2..].Trim().Split(':');

            if (mount.Length >= 2 && string.Equals(mount[0], hostFile, StringComparison.Ordinal))
            {
                return mount[1];
            }
        }

        throw new InvalidOperationException(
            $"Service '{service}' in '{composeFile}' mounts no '{hostFile}'.");
    }

    private string[] FlowSequence(string service, string setting)
    {
        foreach (var line in ServiceBlock(service))
        {
            if (IndentOf(line) != SettingIndent)
            {
                continue;
            }

            var text = line.TrimStart();

            if (!text.StartsWith(setting + ":", StringComparison.Ordinal))
            {
                continue;
            }

            var value = text[(setting.Length + 1)..].Trim();

            if (!value.StartsWith('[') || !value.EndsWith(']'))
            {
                throw new InvalidOperationException(
                    $"'{setting}:' on service '{service}' in '{composeFile}' is no longer a "
                        + $"single-line [\"a\", \"b\"] sequence: '{value}'.");
            }

            var items = value[1..^1]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(item => item.Trim('"', '\''))
                .ToArray();

            if (items.Length == 0)
            {
                throw new InvalidOperationException(
                    $"'{setting}:' on service '{service}' in '{composeFile}' is an empty sequence.");
            }

            return items;
        }

        throw new InvalidOperationException(
            $"Service '{service}' in '{composeFile}' declares no '{setting}:'.");
    }

    private IEnumerable<string> ServiceBlock(string service)
    {
        var header = new string(' ', ServiceIndent) + service + ":";
        var start = Array.FindIndex(composeLines, line => line.TrimEnd() == header);

        if (start < 0)
        {
            throw new InvalidOperationException(
                $"'{composeFile}' declares no service '{service}'.");
        }

        for (var index = start + 1; index < composeLines.Length; index++)
        {
            var line = composeLines[index];

            // Blank lines belong to the surrounding block; a non-blank line at service indent ends it.
            if (line.Trim().Length != 0 && IndentOf(line) <= ServiceIndent)
            {
                yield break;
            }

            yield return line;
        }
    }

    private string ReadObjectsInitScript()
    {
        const string Service = "objects-init";

        var block = ServiceBlock(Service).ToArray();

        var command = Array.FindIndex(
            block,
            line => IndentOf(line) == SettingIndent
                && line.TrimStart().StartsWith("command:", StringComparison.Ordinal));

        if (command < 0)
        {
            throw new InvalidOperationException(
                $"Service '{Service}' in '{composeFile}' declares no 'command:'.");
        }

        var marker = -1;

        for (var index = command + 1; index < block.Length; index++)
        {
            if (block[index].Trim().Length == 0)
            {
                continue;
            }

            marker = index;
            break;
        }

        if (marker < 0 || block[marker].Trim() != "- |")
        {
            throw new InvalidOperationException(
                $"Service '{Service}' in '{composeFile}' no longer holds its provisioning script "
                    + "in a single '- |' block scalar under 'command:'.");
        }

        var markerIndent = IndentOf(block[marker]);
        var body = new List<string>();

        for (var index = marker + 1; index < block.Length; index++)
        {
            var line = block[index];

            if (line.Trim().Length == 0)
            {
                body.Add(string.Empty);
                continue;
            }

            if (IndentOf(line) <= markerIndent)
            {
                break;
            }

            body.Add(line);
        }

        while (body.Count > 0 && body[^1].Length == 0)
        {
            body.RemoveAt(body.Count - 1);
        }

        if (body.Count == 0 || body[0].Length == 0)
        {
            throw new InvalidOperationException(
                $"The '- |' block under '{Service}'s 'command:' in '{composeFile}' is empty.");
        }

        // A block scalar's indent is its first non-empty line's indent.
        var scalarIndent = IndentOf(body[0]);
        var script = new System.Text.StringBuilder();

        foreach (var line in body)
        {
            if (line.Length != 0)
            {
                if (IndentOf(line) < scalarIndent)
                {
                    throw new InvalidOperationException(
                        $"A line of the provisioning script in '{composeFile}' is indented less "
                            + $"than the {scalarIndent} spaces the block scalar opened with: '{line}'.");
                }

                script.Append(line[scalarIndent..]);
            }

            script.Append('\n');
        }

        // $$ is compose's escape for a literal $.
        return script.ToString().Replace("$$", "$", StringComparison.Ordinal);
    }

    private static byte[] ReadGarageConfig()
    {
        var path = PathTo(GarageConfigFile);

        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"'{GarageConfigFile}' is not at '{path}'.");
        }

        return File.ReadAllBytes(path);
    }

    private static string[] ReadLines(string fileName)
    {
        var path = PathTo(fileName);

        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"'{fileName}' is not at '{path}'.");
        }

        return File.ReadAllLines(path);
    }

    private static string PathTo(string fileName) =>
        Path.Combine(RepositoryLayout.SolutionRoot.FullName, fileName);

    // Blank lines count as infinitely deep.
    private static int IndentOf(string line)
    {
        var indent = 0;

        while (indent < line.Length && line[indent] == ' ')
        {
            indent++;
        }

        return indent == line.Length ? int.MaxValue : indent;
    }
}
