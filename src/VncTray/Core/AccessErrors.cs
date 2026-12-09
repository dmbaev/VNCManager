using System.ComponentModel;

namespace VncTray.Core;

public static class AccessErrors
{
    public static bool IsPermissionDenied(Exception error) => error is UnauthorizedAccessException ||
        error is Win32Exception { NativeErrorCode: 5 or 740 or 1314 } ||
        error is IOException && (error.HResult & 0xffff) is 5 or 1314;
}
