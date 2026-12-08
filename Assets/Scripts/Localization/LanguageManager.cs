using UnityEngine;

namespace MarbleOrchestra.Localization
{
    /// <summary>
    /// Scene object that sets the game's UI language (English/German,
    /// default English). Change "Language" in the Inspector - also while
    /// playing, the UI switches immediately - or call SetLanguage /
    /// ToggleLanguage from code or a UI button. Runs before the UI scripts
    /// (DefaultExecutionOrder) so they build their texts in the chosen
    /// language right away.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class LanguageManager : MonoBehaviour
    {
        [Tooltip("UI language of the game.")]
        [SerializeField] private Language language = Loc.DefaultLanguage;

        public Language Language => language;

        private void Awake()
        {
            Loc.SetLanguage(language);
        }

        private void OnValidate()
        {
            if (Application.isPlaying) Loc.SetLanguage(language);
        }

        public void SetLanguage(Language newLanguage)
        {
            language = newLanguage;
            Loc.SetLanguage(language);
        }

        [ContextMenu("Toggle Language (English/German)")]
        public void ToggleLanguage()
        {
            SetLanguage(language == Language.English ? Language.German : Language.English);
        }

        public void SetEnglish() => SetLanguage(Language.English);
        public void SetGerman() => SetLanguage(Language.German);
    }
}
