using System.Reflection;

namespace VncTray.Core;

public static class AppVersion
{
    public static Version Current => typeof(AppVersion).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);
    public static string Display => Format(Current);
    public static string Format(Version version) => version.Revision > 0 ? version.ToString(4) :
        version.Build > 0 ? version.ToString(3) : version.ToString(2);
    public static Version Parse(string text)
    {
        if (!Version.TryParse(text, out var value) || value.Major < 0 || value.Minor < 0)
            throw new InvalidDataException(Loc.Format("ErrBadVersion", text));
        return new Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));
    }
}
