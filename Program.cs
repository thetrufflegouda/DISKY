using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Security.Principal;
using System.Text.Json;

namespace Disky;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--check-study", var studyOutput])
            return ReviewCheck.Run(Path.GetFullPath(studyOutput));
        if (args is ["--verify", var output])
            return Verify(Path.GetFullPath(output));

        bool study = args.Contains("--study", StringComparer.Ordinal);
        bool elevated = IsElevated();
        if (!study && !elevated && !args.Contains("--limited", StringComparer.Ordinal) && RelaunchElevated())
            return 0;

        using var instance = new Mutex(true, study ? @"Local\DISKY.Study" : @"Local\DISKY.Dashboard", out var first);
        if (!first)
            return 0;

        string settings = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DISKY");
        if (study)
            settings = Path.Combine(settings, "Study");
        using var app = new DiskyWindow(new PreferenceStore(settings), study);
        using var stop = new CancellationTokenSource();
        Task? poll = null;
        if (study)
            Study.Load(app);
        else
        {
            app.SetLimitedAccess(!elevated);
            app.Shown += (_, _) => poll = Task.Run(() => app.Poll(stop.Token));
        }
        app.FormClosed += (_, _) => stop.Cancel();
        Application.Run(app);
        if (poll is not null)
        {
            try { poll.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
        return 0;
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool RelaunchElevated()
    {
        if (Environment.ProcessPath is not string path ||
            Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using var elevated = Process.Start(new ProcessStartInfo(path)
            {
                Verb = "runas",
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            });
            return elevated is not null;
        }
        catch (Win32Exception error)
        {
            Trace.WriteLine(error.Message);
            return false;
        }
    }

    private static int Verify(string prefix)
    {
        try
        {
            using var reader = new SensorReader();
            reader.Sample();
            Thread.Sleep(1100);
            var sample = reader.Sample();
            var sections = DashboardData.Build(sample);
            File.WriteAllText(prefix + ".json", JsonSerializer.Serialize(new { sample, sections },
                new JsonSerializerOptions { WriteIndented = true }));

            using var app = new DiskyWindow(new PreferenceStore(null));
            app.ApplySections(sections);
            app.Show();
            Application.DoEvents();
            using var bitmap = new Bitmap(app.ClientSize.Width, app.ClientSize.Height);
            app.DrawToBitmap(bitmap, app.ClientRectangle);
            bitmap.Save(prefix + ".png", ImageFormat.Png);
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(prefix + ".error.txt", error.ToString());
            return 1;
        }
    }
}
