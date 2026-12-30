using System.Globalization;
using System.Text.Json;
using System.Windows.Markup;

namespace SickPointer;

// Switching UI language never changes numeric formats or the SDK protocol.
internal static class TextCatalog
{
    internal static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["zh"] = "简体中文", ["en"] = "English", ["ja"] = "日本語", ["ko"] = "한국어", ["es"] = "Español"
    };
    internal static string SystemCode => Resolve(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    internal static string Resolve(string? code) => code != null && Names.ContainsKey(code) ? code : "en";
    internal static string Active { get; private set; } = "zh";
    static IReadOnlyDictionary<string, string> messages = Load(Active);

    internal static IReadOnlyDictionary<string, string> Load(string code)
    {
        using var data = typeof(TextCatalog).Assembly.GetManifestResourceStream($"SickPointer.Languages.{code}.json")
            ?? throw new InvalidDataException($"Missing language resource {code}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(data) ?? throw new InvalidDataException(code);
    }
    internal static void Use(string? preference)
    {
        string code = preference == null ? SystemCode : Resolve(preference);
        if (code == Active) return;
        messages = Load(code);
        Active = code;
    }

    internal static string T(string key) => messages[key];
    internal static string T(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, messages[key], args);
}

public sealed class TrExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => TextCatalog.T(key);
}

internal sealed class LanguagePreference(string directory)
{
    readonly string path = Path.Combine(directory, "language.txt");

    internal string? Read()
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 32) return null;
            string value = File.ReadAllText(path).Trim();
            return TextCatalog.Names.ContainsKey(value) ? value : null;
        }
        catch (Exception ex) when (CursorStore.Expected(ex)) { return null; }
    }

    internal bool Save(string? code)
    {
        if (code != null && !TextCatalog.Names.ContainsKey(code)) return false;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (code == null) { File.Delete(path); return true; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, code);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (CursorStore.Expected(ex))
        {
            try { File.Delete(temp); } catch (Exception cleanup) when (CursorStore.Expected(cleanup)) { }
            return false;
        }
    }
}
