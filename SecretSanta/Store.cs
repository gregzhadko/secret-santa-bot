using System.Text.Json;

namespace SecretSanta;

/// <summary>Keeps <see cref="State"/> in one JSON file. Writes go to a temp file first, so a crash never leaves half a file.</summary>
public sealed class Store(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public State Load() =>
        File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path), Options) ?? new State() : new State();

    public void Save(State state)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
