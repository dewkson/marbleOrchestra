using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Localization
{
    public enum Language
    {
        English,
        German
    }

    /// Every player-visible UI text. Add a key here and its translations in
    /// Loc.Table.
    public enum LocKey
    {
        PlayCaption,
        PauseCaption,
        ConnectHint,
        TrackReady,
        LevelCompletePlanning,
        LevelCompletePlaying,
        AutoCycleOn,
        AutoCycleOff,
        GodModeSolved,
        GodModeFailed,
        RoleStart,
        RoleGoal,
        StarPath,
        StarMusic,
        StarLandscape
    }

    /// <summary>
    /// Static string table for the game's UI texts (English/German).
    /// The active language is set by LanguageManager in the scene; without
    /// one, English is used. UI that builds its text only once subscribes
    /// to LanguageChanged; UI that sets its text every frame just calls Get.
    /// </summary>
    public static class Loc
    {
        public const Language DefaultLanguage = Language.English;

        public static Language Current { get; private set; } = DefaultLanguage;

        /// Raised after the language changed.
        public static event Action LanguageChanged;

        private static readonly Dictionary<LocKey, (string en, string de)> Table = new()
        {
            { LocKey.PlayCaption, ("Test track", "Bahn testen") },
            { LocKey.PauseCaption, ("Plan track", "Bahn planen") },
            { LocKey.ConnectHint, ("Connect start and goal to test the track.", "Verbinde Start und Ziel, um die Bahn zu testen.") },
            { LocKey.TrackReady, ("Connected! You can test the track now.", "Verbindung steht! Du kannst die Bahn jetzt testen.") },
            { LocKey.LevelCompletePlanning, ("Level complete. You can test the track now.", "Level abgeschlossen. Du kannst die Bahn jetzt testen.") },
            { LocKey.LevelCompletePlaying, ("Level complete. Nice beat!", "Level abgeschlossen. Nicer Track") },
            { LocKey.AutoCycleOn, ("Auto switch: on", "Auto-Wechsel: an") },
            { LocKey.AutoCycleOff, ("Auto switch: off", "Auto-Wechsel: aus") },
            { LocKey.GodModeSolved, ("Godmode: level solved", "Godmode: Level gelöst") },
            { LocKey.GodModeFailed, ("Godmode: no complete solution found", "Godmode: keine vollständige Lösung gefunden") },
            { LocKey.RoleStart, ("Start", "Start") },
            { LocKey.RoleGoal, ("Goal", "Ziel") },
            { LocKey.StarPath, ("Path", "Pfad") },
            { LocKey.StarMusic, ("Music", "Musik") },
            { LocKey.StarLandscape, ("Landscape", "Landschaft") },
        };

        public static string Get(LocKey key)
        {
            if (!Table.TryGetValue(key, out var entry)) return key.ToString();
            return Current == Language.German ? entry.de : entry.en;
        }

        public static void SetLanguage(Language language)
        {
            if (language == Current) return;
            Current = language;
            LanguageChanged?.Invoke();
        }

        // Static state survives play sessions when domain reload is off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = DefaultLanguage;
            LanguageChanged = null;
        }
    }
}
