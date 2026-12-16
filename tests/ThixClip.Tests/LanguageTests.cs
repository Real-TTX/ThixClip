using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixClip.Core.Business;
using ThixClip.Core.Models;
using ThixClip.Pages;

namespace ThixClip.Tests;

/// <summary>
/// ThixClip in English (MatDesign docs/LANGUAGES.md, section 6): the history with the sample entries in every section, every tab of the settings, About, the dialogs
/// (clear history, pause, viewer) and on Windows the pages of the setup show no German text: no ä, ö, ü or ß and none of the German words of <see cref="GermanWord"/>.
/// The texts read are what a person reads or hears: the text of a text block, the content and header of a control, a watermark, a tooltip, the name for a screen reader,
/// the title, description, label and hint of MatDesktop's rows and fields. The entries of the history are data (what a person copied): their texts, recognised texts
/// and source apps are collected from the history, not typed here.
/// </summary>
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    private readonly TestData _data;

    public LanguageTests()
    {
        App.ApplyLanguage("en");
        _data = new TestData();
    }

    public void Dispose()
    {
        App.ApplyLanguage("de");
        _data.Dispose();
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Verlauf|Eintrag|Einträge|Einfügen|Kopieren|Anheften|Angeheftet|Favorit|Favoriten|Bilder|Bild|Suchen|Einstellungen|Speichern|Zurück|Abbrechen|Schließen|Öffnen|Pausieren|Fortsetzen|Pausiert|Aufzeichnung|Speicherdauer|Tastenkürzel|Gerät|Konto|Anmelden|Abmelden|Trennen|Verbinden|Heute|Gestern|Tage|Stunde|Stunden|Minuten|Strg|Umschalt|Entf|Uhr|Neu|Erweitert|Allgemein)\b")]
    private static partial Regex GermanWord();

    [GeneratedRegex(@"[äöüÄÖÜß]")]
    private static partial Regex Umlaut();

    private static RawInputModifiers CommandModifier => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    [AvaloniaFact]
    public void The_history_the_settings_about_the_dialogs_and_the_setup_speak_english()
    {
        // a result kept once per process (an earlier German test made it) would keep German: the language is applied again right before the look
        App.ApplyLanguage("en");
        Assert.False(MatLanguage.IsGerman);
        SampleHistory.Create();

        // what a person copied is data: every line of the entries (text, recognised text, the app it came from)
        var data = ClipService.Query(new ClipQuery())
            .SelectMany(entry => new[] { entry.Text, entry.OcrText, entry.Source })
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .SelectMany(text => text!.Split('\n'))
            .Select(line => line.Trim())
            .Where(line => line.Length >= 4)
            .ToList();
        var dataJoined = string.Join(" ", data);

        bool IsData(string text)
        {
            var shown = text.TrimEnd('…', ' ', '.');
            return shown.Length >= 4 && (data.Any(line => line.Contains(shown, StringComparison.Ordinal)) || dataJoined.Contains(shown, StringComparison.Ordinal));
        }

        var found = new SortedSet<string>(StringComparer.Ordinal);

        void Look(Window window, string where)
        {
            Settle(window);
            foreach (var text in TextsOf(window))
            {
                if (Allowed.Contains(text) || IsData(text))
                {
                    continue;
                }

                var rest = data.OrderByDescending(line => line.Length).Aggregate(text, (all, line) => all.Replace(line, "", StringComparison.Ordinal));
                if (GermanWord().IsMatch(rest))
                {
                    found.Add($"{where}: {text}");
                }
            }
        }

        SettingsService.Remember(settings => settings with { WindowWidth = 1360, WindowHeight = 860 });
        var window = new MainWindow { Width = 1360, Height = 860 };
        window.ShowFromTray(rememberForeground: false);
        Settle(window);

        foreach (var section in new[] { ClipSection.History, ClipSection.Images, ClipSection.Favorites })
        {
            window.ShowSection(section);
            Look(window, $"History, {section}");
        }

        window.ShowSettings();
        Settle(window);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();
        for (var tab = 0; tab < tabs.ItemCount; tab++)
        {
            tabs.SelectedIndex = tab;
            Look(window, $"Settings, tab {tab + 1}");
        }

        window.ShowAbout();
        Look(window, "About");

        // the dialogs, opened as a person opens them
        window.ShowSection(ClipSection.History);
        Settle(window);
        foreach (var (name, key, modifiers) in new[]
        {
            ("Clear history", OperatingSystem.IsMacOS() ? PhysicalKey.Backspace : PhysicalKey.Delete, CommandModifier | RawInputModifiers.Shift),
            ("Pause", PhysicalKey.P, CommandModifier | RawInputModifiers.Shift),
            ("Viewer", PhysicalKey.O, CommandModifier),
        })
        {
            window.KeyPressQwerty(key, modifiers);
            Settle(window);
            var dialog = Assert.Single(window.OwnedWindows);
            Look(dialog, name);
            dialog.Close();
            Settle(window);
        }

        window.Close();

        if (OperatingSystem.IsWindows())
        {
            foreach (var (name, update, uninstall) in new[] { ("Setup", false, false), ("Update", true, false), ("Uninstall", false, true) })
            {
                var setup = Setup.ThixClipSetup.Create(uninstall, update, "0.9.0", Path.Combine(_data.Folder, "program"), _ => Task.CompletedTask);
                setup.Show();
                Look(setup, name);
                if (!update && !uninstall)
                {
                    setup.GoTo(MatSetupStepKind.Options);
                    Look(setup, "Setup, options");
                }

                setup.Close();
            }
        }

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        App.ApplyLanguage("en");
        var page = new SettingsPage();
        var row = page.FindControl<MatLanguageRow>("LanguageRow")!;
        Assert.Equal(["Deutsch", "English"], row.Choice.Items.OfType<MatLanguageChoice>().Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", row.Choice.Items.OfType<MatLanguageChoice>().First().Label, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_texts_of_times_and_the_tray_follow_the_language()
    {
        App.ApplyLanguage("en");
        Assert.DoesNotMatch(Umlaut(), Ui.RetentionText(0));
        Assert.DoesNotMatch(GermanWord(), Ui.RetentionText(7));
        Assert.DoesNotMatch(GermanWord(), Ui.PauseShortcut);
    }

    private static void Settle(Window window)
    {
        for (var round = 0; round < 8; round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(window.Title))
        {
            yield return window.Title.Trim();
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
