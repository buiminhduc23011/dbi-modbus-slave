using System.Text;

namespace DBI.ModbusSlave.App;

static class Program
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DBI", "Modbus Slave", "logs", "startup.log");

    /// <summary>The main entry point for the application.</summary>
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        bool smoke = args.Contains("--smoke", StringComparer.OrdinalIgnoreCase);
        bool notified = false;
        Application.ThreadException += (_, e) =>
        {
            Log("UI thread", e.Exception);
            if (smoke || notified) return;
            notified = true;
            MessageBox.Show("An unexpected error interrupted the current action. You can continue using the app." +
                "\n\nDiagnostic log:\n" + LogPath, "DBI Modbus Slave", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("Unhandled", e.ExceptionObject as Exception);

        if (smoke)
        {
            try
            {
                using var form = new MainForm(smoke: true);
                form.Show();
                for (int i = 0; i < 40; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(25);
                }
                Log("Smoke", null, "OK " + form.SmokeSummary());
                Log("Smoke", null, form.SmokeWorkspace());
                string roundTrip = form.SmokeRoundTrip();
                Log("Smoke", roundTrip.Contains("reply=00420000000701030443668000", StringComparison.Ordinal) ? null : new InvalidOperationException("Round-trip failed."), roundTrip);
                return roundTrip.StartsWith("port=", StringComparison.Ordinal) &&
                       roundTrip.Contains("reply=00420000000701030443668000", StringComparison.Ordinal) ? 0 : 1;
            }
            catch (Exception ex)
            {
                Log("Smoke", ex);
                return 1;
            }
        }

        try
        {
            Application.Run(new MainForm());
            return 0;
        }
        catch (Exception ex)
        {
            Log("Startup", ex);
            MessageBox.Show("DBI Modbus Slave could not start:\n" + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Log(string context, Exception? exception, string? message = null)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            var text = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("O")).Append(' ').Append(context).Append(": ")
                .AppendLine(message ?? exception?.GetType().Name ?? "OK");
            if (exception is not null)
                text.AppendLine(exception.ToString());
            File.AppendAllText(LogPath, text.ToString(), Encoding.UTF8);
        }
        catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
        {
            // Diagnostics must never mask the original failure.
        }
    }
}
