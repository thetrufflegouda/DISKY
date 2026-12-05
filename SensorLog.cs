using System.Globalization;
using System.Text;

namespace Disky;

internal sealed class SensorLog : IDisposable
{
    private StreamWriter? writer;
    public bool Active => writer is not null;

    public void Start(string path)
    {
        var output = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            output.WriteLine("Timestamp UTC,Device,Hardware,Sensor,Value,Reading");
            output.Flush();
            writer = output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    public void Record(DateTimeOffset timestamp, IReadOnlyList<SensorRow> rows)
    {
        if (writer is not { } output)
            return;
        string time = timestamp.ToString("O", CultureInfo.InvariantCulture);
        foreach (var row in rows)
        {
            string value = row.Observed?.ToString("R", CultureInfo.InvariantCulture) ?? "";
            output.WriteLine($"{time},{Csv(row.Device.Title)},{Csv(row.Hardware)},{Csv(row.Label)},{value},{Csv(row.Value)}");
        }
        output.Flush();
    }

    public void Dispose()
    {
        var output = writer;
        writer = null;
        output?.Dispose();
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}
