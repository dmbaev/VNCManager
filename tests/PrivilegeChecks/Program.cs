using System.ComponentModel;
using System.Diagnostics;
using VncTray;
using VncTray.Core;

try { await Run(args); } catch (Exception ex) { Console.Error.WriteLine(ex); if (Environment.GetEnvironmentVariable("VNC_TEST_TRACE") is { } log) File.AppendAllText(log, ex.ToString()); Environment.Exit(1); }
static async Task Run(string[] args)
{
if (args.Length == 2 && args[0] == "--check-update-access")
{
    NormalUserProcess.CheckUpdateAccess(args[1]);
    Console.WriteLine("PASS: running application directory does not cause false elevation");
    return;
}
// No UAC prompts: exercises the real IPC, identity/PID checks and handoff at medium integrity.
if (args.Contains("--normal-retry"))
{
    if (Environment.GetEnvironmentVariable("VNC_TEST_TRACE") is { } log) File.AppendAllText(log, "Child started\n");
    var retry = Elevation.ReceiveRetry()!;
    if (Elevation.IsAdministrator || retry.Operation != "save" || retry.Settings?.RefreshIntervalSeconds != 4321)
        throw new Exception("Invalid operation, settings or token after handoff");
    File.WriteAllText(retry.Path!, "PASS: retry received after parent exit; settings preserved; child is not administrator");
    return;
}
if (args.Length != 1) throw new Exception("Pass a receipt file path in a test directory.");
if (Elevation.IsAdministrator) throw new Exception("Run this non-elevated test under an ordinary token.");
try
{
    await Elevation.TransferAsync(new("refresh"), _ => throw new Win32Exception(1223));
    throw new Exception("Cancellation not propagated");
}
catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Console.WriteLine("PASS: UAC cancellation propagated; original process still running"); }
await Elevation.TransferAsync(new("save", new Settings { RefreshIntervalSeconds = 4321 }, Path.GetFullPath(args[0])), name =>
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["VNC_TEST_TRACE"] = Path.GetFullPath(args[0]) + ".trace";
    start.ArgumentList.Add("--normal-retry");
    start.ArgumentList.Add(name);
    start.ArgumentList.Add(Environment.ProcessId.ToString());
    return Process.Start(start)!;
});
if (File.Exists(args[0])) throw new Exception("Child continued before parent exited");
Console.WriteLine("PASS: authenticated child ready; it waits for original process exit");

}
