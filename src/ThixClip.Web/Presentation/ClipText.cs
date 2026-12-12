namespace ThixClip.Web.Presentation;

/// <summary>What only ThixClip's pages need beside MatUi's Razor helpers (MatUi.Razor: UiHtml, UiDates …): the size of a picture, the active menu entry.</summary>
public static class ClipText
{
    /// <summary>A size in bytes as people read it (German: 1,4 MB), the number and the unit held together by a no-break space.</summary>
    public static string Bytes(long? bytes)
    {
        if (bytes is null)
        {
            return "–";
        }

        const char space = ' ';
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

    /// <summary>True when <paramref name="path"/> is <paramref name="prefix"/> or below it (the active entry of the menu).</summary>
    public static bool Under(string path, string prefix)
        => path.Equals(prefix, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
}
