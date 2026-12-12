using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class LauncherText
{
    static readonly Dictionary<string, string> English = ReadTranslations();
    static readonly Regex Placeholder = new Regex(@"\{(\d+)\}");
    static readonly KeyValuePair<Regex, string>[] Messages = English.Where(pair => Placeholder.IsMatch(pair.Key))
        .Select(pair => new KeyValuePair<Regex, string>(TemplatePattern(pair.Key), pair.Value)).ToArray();
    static readonly ConditionalWeakTable<object, Source> Sources = new ConditionalWeakTable<object, Source>();
    static string preferences;
    internal static bool IsEnglish { get; private set; }

    sealed class Source
    {
        internal string Text, AccessibleName;
    }

    internal static void Load(string directory)
    {
        preferences = Path.Combine(directory, "HFDSP-Data", "language.txt");
        IsEnglish = ServerInstallation.ReadOptional(preferences).Trim().Equals("en", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Change(bool english)
    {
        IsEnglish = english;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preferences));
            File.WriteAllText(preferences, english ? "en" : "ru");
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static string T(string text)
    {
        string translation;
        return IsEnglish && text != null && English.TryGetValue(text, out translation) ? translation : text;
    }

    internal static string Format(string text, params object[] values) { return string.Format(T(text), values); }

    internal static string Message(string text)
    {
        if (!IsEnglish || string.IsNullOrEmpty(text)) return text;
        string translation;
        if (English.TryGetValue(text, out translation)) return translation;
        foreach (var template in Messages)
        {
            Match match = template.Key.Match(text);
            if (match.Success) return Placeholder.Replace(template.Value, token => match.Groups["arg" + token.Groups[1].Value].Value);
        }
        return text;
    }

    internal static void Apply(Control control)
    {
        var source = Sources.GetValue(control, key => new Source { Text = control.Text, AccessibleName = control.AccessibleName });
        if (control is Form || control is TabPage || control is Label || control is ButtonBase)
            control.Text = T(source.Text);
        if (!string.IsNullOrEmpty(source.AccessibleName)) control.AccessibleName = T(source.AccessibleName);
        var list = control as ListView;
        if (list != null)
            foreach (ColumnHeader column in list.Columns)
                column.Text = T(Sources.GetValue(column, key => new Source { Text = column.Text }).Text);
        foreach (Control child in control.Controls) Apply(child);
        if (control is TabControl || control is ListView) control.Invalidate();
    }

    static Dictionary<string, string> ReadTranslations()
    {
        var translations = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HFDSP.English.txt"))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                int separator = line.IndexOf('\t');
                if (separator > 0) translations.Add(line.Substring(0, separator), line.Substring(separator + 1));
            }
        }
        return translations;
    }

    static Regex TemplatePattern(string template)
    {
        var pattern = new StringBuilder(@"\A");
        int end = 0;
        foreach (Match token in Placeholder.Matches(template))
        {
            pattern.Append(Regex.Escape(template.Substring(end, token.Index - end)));
            pattern.Append("(?<arg").Append(token.Groups[1].Value).Append(">.*?)");
            end = token.Index + token.Length;
        }
        pattern.Append(Regex.Escape(template.Substring(end))).Append(@"\z");
        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
    }
}
