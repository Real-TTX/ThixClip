using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace ThixClip.Web.Presentation;

/// <summary>Small helpers for the markup of the toolkit (MatUi): icons of the page's sprite, sizes and numbers as people read them.</summary>
public static partial class Ui
{
    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex NameRegex();

    /// <summary>An icon from the page's inline sprite (the toolkit's; the host's layout draws it).</summary>
    public static IHtmlContent Icon(string name, string? extraClass = null)
    {
        if (!NameRegex().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is not an icon name.", nameof(name));
        }

        var cls = string.IsNullOrEmpty(extraClass) ? "mat-icon" : $"mat-icon {extraClass}";
        return new HtmlString($"<svg class=\"{cls}\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-{name}\"></use></svg>");
    }

    /// <summary>A size in bytes as people read it (German: 1,4 MB), the number and the unit held together by a no-break space.</summary>
    public static string Bytes(long? bytes)
    {
        if (bytes is null)
        {
            return "–";
        }

        const char space = '\u00A0';
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        string Format(double value, string unit) => value.ToString(value < 10 ? "0.0" : "0", culture).Replace('.', ',') + space + unit;
        return bytes.Value switch
        {
            < 1024 => $"{bytes.Value}{space}B",
            < 1024 * 1024 => Format(bytes.Value / 1024d, "KB"),
            < 1024L * 1024 * 1024 => Format(bytes.Value / 1024d / 1024d, "MB"),
            _ => Format(bytes.Value / 1024d / 1024d / 1024d, "GB"),
        };
    }

    /// <summary>A number with a German thousands separator (12.345).</summary>
    public static string Number(long value)
    {
        var text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (i > 0 && (text.Length - i) % 3 == 0 && text[i - 1] != '-')
            {
                sb.Append('.');
            }

            sb.Append(text[i]);
        }

        return sb.ToString();
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="prefix"/> or below it (the active entry of the menu).</summary>
    public static bool Under(string path, string prefix)
        => path.Equals(prefix, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
}
