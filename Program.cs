using System.Text.Json;

namespace WirelessBattery;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--diagnose", var output])
        {
            var readings = Task.Run(() => BatteryProbe.ReadAsync(diagnostics: true)).GetAwaiter().GetResult();
            File.WriteAllText(output, JsonSerializer.Serialize(readings, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            return readings.All(reading => reading.Percent.HasValue) ? 0 : 2;
        }

        using var instance = new Mutex(true, @"Local\WirelessBatteryMonitor", out bool firstInstance);
        if (!firstInstance)
            return 0;

        ApplicationConfiguration.Initialize();
        using var app = new TrayApplication();
        Application.Run(app);
        return 0;
    }
}
