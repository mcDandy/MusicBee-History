using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

namespace MusicBeePlugin
{
    internal sealed class CustomTheme
    {
        public string Name { get; set; }
        public string Background { get; set; }
        public string Foreground { get; set; }
        public string AlternateBackground { get; set; }
        public string GridColor { get; set; }
        public string HeaderBackground { get; set; }
        public string HeaderForeground { get; set; }
        public string SelectionBackground { get; set; }
        public string SelectionForeground { get; set; }
        public string TabBackground { get; set; }
        public string TabForeground { get; set; }
        public string SelectedTabBackground { get; set; }
        public string SelectedTabForeground { get; set; }
        public string ScrollbarTrack { get; set; }
        public string ScrollbarThumb { get; set; }

        public Color GetColor(string propertyName)
        {
            string value;
            switch (propertyName)
            {
                case "Background": value = Background; break;
                case "Foreground": value = Foreground; break;
                case "AlternateBackground": value = AlternateBackground; break;
                case "GridColor": value = GridColor; break;
                case "HeaderBackground": value = HeaderBackground; break;
                case "HeaderForeground": value = HeaderForeground; break;
                case "SelectionBackground": value = SelectionBackground; break;
                case "SelectionForeground": value = SelectionForeground; break;
                case "TabBackground": value = TabBackground; break;
                case "TabForeground": value = TabForeground; break;
                case "SelectedTabBackground": value = SelectedTabBackground; break;
                case "SelectedTabForeground": value = SelectedTabForeground; break;
                case "ScrollbarTrack": value = ScrollbarTrack; break;
                case "ScrollbarThumb": value = ScrollbarThumb; break;
                default: throw new ArgumentOutOfRangeException(nameof(propertyName));
            }

            return ParseColor(value, propertyName);
        }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                throw new InvalidDataException("Theme name is required.");
            }

            string[] properties =
            {
                "Background", "Foreground", "AlternateBackground", "GridColor",
                "HeaderBackground", "HeaderForeground", "SelectionBackground", "SelectionForeground",
                "TabBackground", "TabForeground", "SelectedTabBackground", "SelectedTabForeground",
                "ScrollbarTrack", "ScrollbarThumb"
            };

            foreach (string property in properties)
            {
                GetColor(property);
            }
        }

        public static CustomTheme Load(string path)
        {
            string json = File.ReadAllText(path);
            CustomTheme theme = new JavaScriptSerializer().Deserialize<CustomTheme>(json);
            if (theme == null)
            {
                throw new InvalidDataException("Theme JSON must contain an object.");
            }

            theme.Validate();
            return theme;
        }

        private static Color ParseColor(string value, string propertyName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException("Theme color '" + propertyName + "' is required.");
            }

            try
            {
                Color color = ColorTranslator.FromHtml(value);
                if (color.IsEmpty)
                {
                    throw new InvalidDataException("Invalid color '" + value + "' for '" + propertyName + "'.");
                }
                return color;
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException("Invalid color '" + value + "' for '" + propertyName + "'.", ex);
            }
        }
    }

    internal static class ThemeManager
    {
        internal const string FolderName = "DetailedHistory themes";
        internal const string LegacyFileName = "Legacy.json";

        internal static string EnsureThemeDirectory(string pluginDirectory)
        {
            string themeDirectory = Path.Combine(pluginDirectory, FolderName);
            Directory.CreateDirectory(themeDirectory);
            Assembly assembly = Assembly.GetExecutingAssembly();
            EnsureEmbeddedThemeFile(assembly, themeDirectory, LegacyFileName, "MusicBeePlugin.Themes.Legacy.json");
            return themeDirectory;
        }

        private static void EnsureEmbeddedThemeFile(Assembly assembly, string themeDirectory, string fileName, string resourceName)
        {
            string themePath = Path.Combine(themeDirectory, fileName);
            if (File.Exists(themePath))
            {
                return;
            }

            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("The embedded theme resource '" + resourceName + "' is missing.");
                }

                using (FileStream output = File.Create(themePath))
                {
                    stream.CopyTo(output);
                }
            }
        }

        internal static CustomTheme LoadTheme(string themeDirectory, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetExtension(fileName), ".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The selected theme must be a JSON file in the theme folder.");
            }

            return CustomTheme.Load(Path.Combine(themeDirectory, fileName));
        }

        internal static List<KeyValuePair<string, string>> GetThemeChoices(string themeDirectory, out List<string> errors)
        {
            var choices = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Follow MusicBee", "follow-musicbee")
            };
            errors = new List<string>();

            foreach (string path in Directory.GetFiles(themeDirectory, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    CustomTheme theme = CustomTheme.Load(path);
                    choices.Add(new KeyValuePair<string, string>(theme.Name, Path.GetFileName(path)));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    errors.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            return choices;
        }
    }
}
