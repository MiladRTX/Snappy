using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Snappy.Output;

public static partial class FileNames
{
    /// <summary>
    /// Expands a file-name pattern. Each <c>{...}</c> holds a .NET date/time format, e.g.
    /// <c>Snappy_{yyyy-MM-dd_HH-mm-ss}</c>. Characters Windows forbids in file names become "_".
    /// </summary>
    public static string Format(string pattern, DateTime time)
    {
        string name;
        try
        {
            name = DateToken().Replace(pattern, m => time.ToString(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        catch (FormatException)
        {
            name = pattern;
        }

        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        if (name.Length == 0) return "Snappy";
        return IsDeviceName(name) ? "_" + name : name;
    }

    /// <summary>
    /// Whether Windows would open a device instead of a file for this name: CON, PRN, AUX, NUL,
    /// COM1-9 and LPT1-9, with or without anything after a dot ("NUL.png" is still the null device).
    /// </summary>
    internal static bool IsDeviceName(string name)
    {
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9');
    }

    /// <summary>"name.png", or "name (2).png", "name (3).png", ... when taken.</summary>
    public static string UniquePath(string folder, string name, string extension, Func<string, bool> exists)
    {
        var path = Path.Combine(folder, name + extension);
        for (int n = 2; exists(path); n++) path = Path.Combine(folder, $"{name} ({n}){extension}");
        return path;
    }

    [GeneratedRegex(@"\{([^{}]+)\}")]
    private static partial Regex DateToken();
}
