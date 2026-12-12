using DBI.ModbusSlave.Core;
using DBI.ModbusSlave.Serial;

if (args.Length == 0)
{
    Console.WriteLine($"{AppInfo.ProductName} {AppInfo.VersionLabel}");
    return 0;
}
if (args is not ["run", var path])
{
    Console.Error.WriteLine("Usage: DBI.ModbusSlave.Cli run <profile.json>");
    return 2;
}
try
{
    var profile = ProfileJson.Load(await File.ReadAllTextAsync(path));
    await using var host = new ModbusServerHost(ProfileFactory.CreateDevices(profile),
        SerialPortLine.CreateOptions(profile.Transport));
    using var quit = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Cancel(); };
    host.StateChanged += (_, _) => { if (host.State == ServerState.Faulted) quit.Cancel(); };
    var result = host.Start();
    if (!result.Success) { Console.Error.WriteLine(result.Error); return 1; }
    Console.WriteLine($"Running {profile.Transport.Type} " +
        (host.Options.Transport is TransportKind.Rtu or TransportKind.Ascii ? profile.Transport.SerialPort : host.ListeningPort));
    try { await Task.Delay(Timeout.Infinite, quit.Token); } catch (OperationCanceledException) { }
    if (host.State == ServerState.Faulted) { Console.Error.WriteLine(host.LastError); return 1; }
    return 0;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileValidationException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
