namespace Gate.Api;

/// <summary>Reads one value from a .env file, so local development shares Docker Compose's secrets file.</summary>
public static class DotEnv
{
    public static string? Read(string path, string name)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var line = File.ReadLines(path).FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.Ordinal));
        var value = line?[(name.Length + 1)..].Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
