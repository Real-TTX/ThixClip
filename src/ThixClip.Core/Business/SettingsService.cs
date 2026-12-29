using MatCloud.Contract.Clip;
using ThixClip.Core.Infrastructure;
using ThixClip.Core.Models;

namespace ThixClip.Core.Business;

/// <summary>
/// Reading and changing the settings of this computer. Every change is checked here (values, policy) before it is
/// saved; the UI only offers. <see cref="Changed"/> tells the app (hotkey, theme, monitor) what is new.
/// </summary>
public static class SettingsService
{
    /// <summary>Raised after every saved change (any thread).</summary>
    public static event EventHandler<AppSettings>? Changed;

    public static AppSettings Get() => SettingsStore.Read();

    /// <summary>Changes general settings (not the cloud connection: <see cref="SyncService"/>).</summary>
    public static AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var current = SettingsStore.Read();
        var next = change(current) with { Cloud = current.Cloud };
        Validate(next);
        return Save(_ => next);
    }

    public static AppSettings SetHotkey(string text)
    {
        var hotkey = HotkeyService.Parse(text) ?? throw new BusinessException(T("Dieses Tastenkürzel wird nicht unterstützt.", "This shortcut is not supported."), nameof(AppSettings.Hotkey));
        HotkeyService.Validate(hotkey);
        return Update(settings => settings with { Hotkey = HotkeyService.Format(hotkey) });
    }

    /// <summary>What the desktop of Linux keeps (only <see cref="HotkeyService"/>); the keys the person chose there are the shortcut. No configuration lock: the desktop decides.</summary>
    internal static AppSettings SetDesktopShortcut(string hotkey, DesktopShortcut? shortcut) => Save(settings => settings with { Hotkey = hotkey, DesktopShortcut = shortcut });

    /// <summary>
    /// Changes how long entries are kept. With the cloud it is the setting of the whole account: the cloud is told and
    /// cleans up on every device.
    /// </summary>
    public static async Task<AppSettings> SetRetentionAsync(int days)
    {
        if (!ClipContract.IsValidRetention(days))
        {
            throw new BusinessException(T("Diese Speicherdauer gibt es nicht.", "This Keep history option is not available."), nameof(AppSettings.RetentionDays));
        }

        var settings = Update(current => current with { RetentionDays = days });
        if (settings.Cloud.IsConnected)
        {
            await SyncService.PushRetentionAsync(days);
        }

        ClipService.RemoveExpired();
        return settings;
    }

    /// <summary>The stored part of a pause (only <see cref="RecordingService"/>): no configuration lock, it is an everyday switch.</summary>
    internal static AppSettings SetRecordingPaused(bool paused, DateTimeOffset? until) =>
        Save(settings => settings with { IsRecordingPaused = paused, RecordingPausedUntil = paused ? until : null });

    /// <summary>Things the app remembers by itself (window size, folded menu, welcome shown): no configuration lock.</summary>
    public static AppSettings Remember(Func<AppSettings, AppSettings> change)
    {
        var current = SettingsStore.Read();
        var next = change(current);
        return Save(_ => current with
        {
            WindowWidth = Math.Clamp(next.WindowWidth, 640, 4000),
            WindowHeight = Math.Clamp(next.WindowHeight, 420, 3000),
            IsSidebarCollapsed = next.IsSidebarCollapsed,
            WelcomeShown = next.WelcomeShown,
        });
    }

    /// <summary>The cloud part (only <see cref="SyncService"/>).</summary>
    internal static AppSettings UpdateCloud(Func<CloudSettings, CloudSettings> change) =>
        Save(settings => settings with { Cloud = change(settings.Cloud) });

    /// <summary>The account's retention as the cloud reports it (no lock: it comes from the account).</summary>
    internal static void ApplyRetentionFromCloud(int days)
    {
        if (!ClipContract.IsValidRetention(days) || Get().RetentionDays == days)
        {
            return;
        }

        Save(settings => settings with { RetentionDays = days });
        ClipService.RemoveExpired();
    }

    private static AppSettings Save(Func<AppSettings, AppSettings> change)
    {
        var saved = SettingsStore.Update(change);
        Changed?.Invoke(null, saved);
        return saved;
    }

    private static void Validate(AppSettings settings)
    {
        if (!ClipContract.IsValidRetention(settings.RetentionDays))
        {
            throw new BusinessException(T("Diese Speicherdauer gibt es nicht.", "This Keep history option is not available."), nameof(AppSettings.RetentionDays));
        }

        var hotkey = HotkeyService.Parse(settings.Hotkey) ?? throw new BusinessException(T("Dieses Tastenkürzel wird nicht unterstützt.", "This shortcut is not supported."), nameof(AppSettings.Hotkey));
        if (settings.Hotkey != settings.DesktopShortcut?.Keys) // what the person chose at the desktop of Linux is theirs
        {
            HotkeyService.Validate(hotkey);
        }
    }
}
