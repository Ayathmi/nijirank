using System;
using Unity.Localization;

namespace Nijirank.Features.Tracking
{
    // The Nijirank collection is a referenced Unity Localization resource, preloaded
    // for all locales so searching a channel never switches the application's locale.
    internal static class UiStrings
    {
        const string Collection = "Nijirank";
        internal static Locale English => LocalizationSettings.Instance.GetLocale("en-US");

        static ResourceTable Table(Locale locale) =>
            LocalizationSettings.ResourceDatabase.GetTable(Collection, locale ?? LocalizationSettings.SelectedLocale);

        public static string Get(string key, Locale locale = null) =>
            Table(locale).GetEntry<StringEntry>(key).Value;

        // Device and file errors can contain unmodified OS diagnostics. Only the
        // known diagnostics belong to the catalog. Preserve all other details.
        public static string DiagnosticKey(string message) => "diagnostic." + message;
        public static bool Contains(string key) => Table(null).GetEntry<StringEntry>(key) != null;
    }

    public sealed partial class CaptureView
    {
        // These indices were persisted by StageLayout before Unity Localization.
        static readonly string[] LanguageCodes = { "zh-CN", "en-US", "ja-JP", "ko-KR", "zh-TW" };
        string LanguageCode => LocalizationSettings.SelectedLocale.Code;
        static string L(string key) => UiStrings.Get(key);

        void StartLocalization()
        {
            int index = _layout.language;
            if ((uint)index >= LanguageCodes.Length) index = 0;
            LocalizationSettings.SelectedLocale = LocalizationSettings.Instance.GetLocale(LanguageCodes[index]);
            LocalizationSettings.SelectedLocaleChanged += OnLanguageChanged;
        }

        void SetLanguage(string code)
        {
            var locale = LocalizationSettings.Instance.GetLocale(code);
            if (locale == null || !locale.Enabled)
                throw new ArgumentException($"Unsupported locale '{code}'.", nameof(code));
            LocalizationSettings.SelectedLocale = locale;
        }

        void OnLanguageChanged(Locale locale)
        {
            int index = Array.IndexOf(LanguageCodes, locale.Code);
            if (index < 0) return;
            _layout.language = index;
            _layout.english = index == 1;
            SaveStage();
            Redraw();
        }

        void LanguageChoices()
        {
            foreach (string code in LanguageCodes)
            {
                var locale = LocalizationSettings.Instance.GetLocale(code);
                Choice((locale.LocaleName, () => SetLanguage(code), code == LanguageCode));
            }
        }

        static readonly (string prefix, string key)[] ModelErrorPrefixes =
        {
            ("Unsupported INP binding ", "detail.UnsupportedINPBinding"),
            ("Invalid mesh dimensions for ", "detail.InvalidMeshDimensionsFor"),
            ("Invalid vertex index in ", "detail.InvalidVertexIndexIn"),
            ("Unsupported INP interpolation ", "detail.UnsupportedINPInterpolation"),
            ("Unsupported INP driver ", "detail.UnsupportedINPDriver"),
            ("Unsupported INP mapping ", "detail.UnsupportedINPMapping"),
            ("Invalid timing in animation ", "detail.InvalidTimingInAnimation"),
            ("Invalid axis in animation ", "detail.InvalidAxisInAnimation"),
            ("Texture encoding ", "detail.TextureEncoding"),
        };

        static string LocalizedError(string message)
        {
            if (string.IsNullOrEmpty(message)) return message;
            foreach (var (prefix, key) in ModelErrorPrefixes)
                if (message.StartsWith(prefix, StringComparison.Ordinal))
                    return L(key) + message.Substring(prefix.Length);

            string diagnostic = UiStrings.DiagnosticKey(message);
            return UiStrings.Contains(diagnostic) ? L(diagnostic) : message;
        }
    }
}
