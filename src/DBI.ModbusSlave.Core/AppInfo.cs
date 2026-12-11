using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DBI.ModbusSlave.Core;

public static class AppInfo
{
    private static readonly Assembly Assembly = typeof(AppInfo).Assembly;
    public static string ProductName => Assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "DBI Modbus Slave";
    public static string Version => Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? Assembly.GetName().Version?.ToString() ?? "0.0.0";
    public static string VersionLabel => "v" + Version;
    public static string Company => Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "DBI";
    public static string Copyright => Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";
    public static string RuntimeDescription => RuntimeInformation.FrameworkDescription;
    public static string OperatingSystemDescription => RuntimeInformation.OSDescription;
    public const string WebsiteUrl = "https://dbivn.com/";
    public const string WebsiteDisplay = "dbivn.com";
    public static void OpenWebsite() => Process.Start(new ProcessStartInfo(WebsiteUrl) { UseShellExecute = true });
}
