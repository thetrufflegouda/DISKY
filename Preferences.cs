using System.Text.Json;

namespace Disky;

internal sealed record Mix(string Id, string Title, List<string> Sensors)
{
    public const string DefaultId = "desk";
    public const string DefaultTitle = "DFLT GROUP";
}

internal sealed class Preferences
{
    public bool Muted { get; set; }
    public string Home { get; set; } = Mix.DefaultId;
    public List<Mix> Mixes { get; set; } = [];
}

internal sealed class PreferenceStore(string? directory)
{
    private const string FileName = "settings.json";
    public Preferences Load()
    {
        if (directory is null)
            return new();

        try
        {
            var path = Path.Combine(directory, FileName);
            if (!File.Exists(path))
                return new();
            var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if (value?.Mixes is not null && value.Mixes.All(mix =>
                    mix is not null && !string.IsNullOrEmpty(mix.Id) && !string.IsNullOrEmpty(mix.Title) &&
                    mix.Sensors is not null && mix.Sensors.All(id => !string.IsNullOrEmpty(id))))
            {
                int oldDefault = value.Mixes.FindIndex(mix => mix.Id == Mix.DefaultId && mix.Title is "Desk mix" or "GROUPS");
                if (oldDefault >= 0)
                {
                    value.Mixes[oldDefault] = value.Mixes[oldDefault] with { Title = Mix.DefaultTitle };
                    Save(value);
                }
                return value;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
        }
        return new();
    }

    public bool Save(Preferences settings)
    {
        if (directory is null)
            return true;
        try
        {
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, FileName);
            // Flush the staged file before replacing the saved preferences.
            using var buffer = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(settings));
            var stage = target + ".pending";
            using (var file = new FileStream(stage, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                buffer.CopyTo(file);
                file.Flush(flushToDisk: true);
            }
            File.Move(stage, target, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            return false;
        }
    }
}
