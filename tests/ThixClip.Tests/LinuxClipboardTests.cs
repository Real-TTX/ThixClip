using System.Diagnostics;
using System.Text;
using ThixClip.Core.Platform;

namespace ThixClip.Tests;

/// <summary>
/// The clipboard of a Wayland desktop, with a real one that needs no screen (Sway; the step "Clipboard under Wayland" of the CI job linux starts it and says so with THIXCLIP_WAYLAND_TEST) and
/// wl-copy and wl-paste as the other program. Without it there is nothing to check.
/// </summary>
public sealed class LinuxClipboardTests
{
    private static bool HasDesktop => OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("THIXCLIP_WAYLAND_TEST") == "1";

    [Fact]
    public void Sees_what_another_program_copies_and_gives_it_the_own_copy()
    {
        if (!HasDesktop)
        {
            return;
        }

        Assert.True(LinuxClipboard.IsThere);
        Assert.Equal("Grüße aus Sway", After(() => Run("wl-copy", "", "Grüße aus Sway"u8.ToArray())).Text);

        var picture = new byte[3_000_000]; // more than a pipe holds
        new Random(1).NextBytes(picture);
        Assert.Equal(picture, After(() => Run("wl-copy", "--type image/png", picture)).Png);

        Assert.Equal("Von ThixClip – äöü", After(() => LinuxClipboard.Write("Von ThixClip – äöü", null)).Text);
        Assert.Equal("Von ThixClip – äöü", Encoding.UTF8.GetString(Run("wl-paste", "--no-newline")));
        After(() => LinuxClipboard.Write(null, picture));
        Assert.Equal(picture, Run("wl-paste", "--type image/png"));

        for (var turn = 0; turn < 20; turn++)
        {
            Assert.Equal($"fremd-{turn}", After(() => Run("wl-copy", $"fremd-{turn}")).Text);
            Assert.Equal($"eigen {turn}", After(() => LinuxClipboard.Write($"eigen {turn}", null)).Text);
        }
    }

    private static LinuxClip After(Action change)
    {
        var before = LinuxClipboard.Changes;
        change();
        for (var turn = 0; turn < 300 && LinuxClipboard.Changes == before; turn++)
        {
            Thread.Sleep(10);
        }

        return LinuxClipboard.Read(true);
    }

    private static byte[] Run(string program, string arguments, byte[]? input = null)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        process.StandardInput.BaseStream.Write(input ?? []);
        process.StandardInput.Close();
        if (program == "wl-copy")
        {
            process.WaitForExit(); // its child keeps the output open as long as the copy lives
            return [];
        }

        using var all = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(all);
        process.WaitForExit();
        return all.ToArray();
    }
}
