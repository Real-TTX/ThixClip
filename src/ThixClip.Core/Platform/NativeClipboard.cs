using ThixClip.Core.Platform.Mac;
using ThixClip.Core.Platform.Windows;

namespace ThixClip.Core.Platform;

/// <summary>
/// The system clipboard, the same on Windows, macOS and Linux: a change counter (cheap to poll), reading a snapshot and
/// writing text or an image. Tests replace it with <see cref="UseForTests"/>.
/// </summary>
internal static class NativeClipboard
{
    private static IClipboardBackend? _testBackend;

    public static bool IsSupported => _testBackend is not null || OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || (OperatingSystem.IsLinux() && (IsWayland || LinuxDesk.IsThere));

    /// <summary>Linux: the desktop has the Wayland interface for clipboard managers; else it goes through X11.</summary>
    private static bool IsWayland => LinuxClipboard.IsThere;

    public static long ChangeCount
    {
        get
        {
            if (_testBackend is not null)
            {
                return _testBackend.ChangeCount;
            }

            if (OperatingSystem.IsWindows())
            {
                return WindowsClipboard.ChangeCount;
            }

            return OperatingSystem.IsMacOS() ? MacClipboard.ChangeCount : OperatingSystem.IsLinux() ? IsWayland ? LinuxClipboard.Changes : LinuxDesk.Changes : 0;
        }
    }

    public static ClipboardSnapshot Read(bool includeImages)
    {
        if (_testBackend is not null)
        {
            return _testBackend.Read();
        }

        if (OperatingSystem.IsWindows())
        {
            return WindowsClipboard.Read(includeImages);
        }

        if (OperatingSystem.IsLinux())
        {
            var clip = IsWayland ? LinuxClipboard.Read(includeImages) : LinuxDesk.Read(includeImages);
            return new ClipboardSnapshot(clip.Text, clip.Png, false, clip.IsSecret);
        }

        return OperatingSystem.IsMacOS() ? MacClipboard.Read(includeImages) : ClipboardSnapshot.Empty;
    }

    public static void WriteText(string text)
    {
        if (_testBackend is not null)
        {
            _testBackend.Write(new ClipboardSnapshot(text, null, false, false));
        }
        else if (OperatingSystem.IsWindows())
        {
            WindowsClipboard.WriteText(text);
        }
        else if (OperatingSystem.IsMacOS())
        {
            MacClipboard.WriteText(text);
        }
        else if (OperatingSystem.IsLinux())
        {
            WriteLinux(text, null);
        }
    }

    public static void WriteImage(byte[] png)
    {
        if (_testBackend is not null)
        {
            _testBackend.Write(new ClipboardSnapshot(null, png, false, false));
        }
        else if (OperatingSystem.IsWindows())
        {
            WindowsClipboard.WriteImage(png);
        }
        else if (OperatingSystem.IsMacOS())
        {
            MacClipboard.WriteImage(png);
        }
        else if (OperatingSystem.IsLinux())
        {
            WriteLinux(null, png);
        }
    }

    private static void WriteLinux(string? text, byte[]? png)
    {
        if (IsWayland)
        {
            LinuxClipboard.Write(text, png);
        }
        else
        {
            LinuxDesk.Write(text, png);
        }
    }

    internal static void UseForTests(IClipboardBackend? backend) => _testBackend = backend;
}

/// <summary>A clipboard in memory for tests.</summary>
internal interface IClipboardBackend
{
    long ChangeCount { get; }

    ClipboardSnapshot Read();

    void Write(ClipboardSnapshot snapshot);
}
