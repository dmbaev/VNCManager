using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VncTray.Core;

namespace VncTray;

internal sealed record ElevatedRetry(string Operation, Settings? Settings = null, string? Path = null);

internal static class Elevation
{
    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static Task RequestAsync(ElevatedRetry retry, bool normalUser = false) => TransferAsync(retry, name =>
    {
        if (normalUser) return NormalUserProcess.Start(name);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("--elevated-retry");
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Process.Start(start) ?? throw new IOException("Не удалось запустить приложение.");
    });

    internal static async Task TransferAsync(ElevatedRetry retry, Func<string, Process> launch)
    {
        // Explicit user SID + medium integrity permits the same account across UAC levels.
        // CurrentUserOnly instead compares token owners and rejects split-token handoffs.
        var name = "VncTray.elevation." + Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        using var pipe = CreatePipe(name, identity.User!.Value);
        using var child = launch(name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await pipe.WaitForConnectionAsync(timeout.Token);
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) || pid != child.Id)
            throw new IOException("Не удалось проверить процесс администратора.");
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(retry).AsMemory(), timeout.Token);
        if (await reader.ReadLineAsync(timeout.Token) != "ready")
            throw new IOException("Повторный запуск не подтвердил готовность. Текущее приложение продолжает работать.");
    }

    private static NamedPipeServerStream CreatePipe(string name, string sid)
    {
        // Native creation avoids .NET requesting ACCESS_SYSTEM_SECURITY for a label-only SACL.
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor($"D:P(A;;GA;;;{sid})S:(ML;;NW;;;ME)", 1, out var descriptor, out _))
            throw new Win32Exception();
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            var handle = CreateNamedPipe(@"\\.\pipe\" + name, 0x40080003, 8, 1, 4096, 4096, 0, ref attributes);
            if (handle.IsInvalid) { var error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error); }
            try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { LocalFree(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public int Length; public nint Descriptor; public int Inherit; }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint revision, out nint descriptor, out uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(string name, uint access, uint mode, uint instances, uint outputSize, uint inputSize, uint timeout, ref SecurityAttributes attributes);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    // Called before acquiring the single-instance mutex; only the old process may hand us a retry.
    public static ElevatedRetry? ReceiveRetry()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "--elevated-retry");
        var normalUser = false;
        if (index < 0) { index = Array.IndexOf(args, "--normal-retry"); normalUser = index >= 0; }
        if (index < 0) return null;
        const string prefix = "VncTray.elevation.";
        if (index + 2 >= args.Length || !args[index + 1].StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(args[index + 1][prefix.Length..], "N", out _) ||
            !int.TryParse(args[index + 2], out var parentId) || parentId <= 0 || IsAdministrator == normalUser)
            throw new InvalidDataException("Неверный запрос запуска с правами администратора.");
        using var parent = Process.GetProcessById(parentId);
        if (!NormalUserProcess.IsSameApplication(parentId))
            throw new InvalidDataException("Запрос получен от другого приложения.");
        using var pipe = new NamedPipeClientStream(".", args[index + 1], PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        pipe.ConnectAsync(timeout.Token).GetAwaiter().GetResult();
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverId) || serverId != parentId)
            throw new InvalidDataException("Не удалось проверить отправителя запроса.");
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        var json = reader.ReadLineAsync(timeout.Token).GetAwaiter().GetResult();
        var retry = JsonSerializer.Deserialize<ElevatedRetry>(json ?? "null") ?? throw new InvalidDataException("Пустой запрос повтора.");
        if (retry.Operation is not ("refresh" or "save" or "update" or "check" or "launch" or "history"))
            throw new InvalidDataException("Неизвестная операция повтора.");
        retry.Settings?.Validated();
        writer.WriteLine("ready");
        if (!parent.WaitForExit(30000)) throw new IOException("Предыдущий процесс не завершился. Повтор отменён.");
        return retry;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);
}
