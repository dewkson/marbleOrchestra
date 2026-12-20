using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Every knob of the terrain puzzle's generation (see TerrainGenerator).
    /// Deterministic: the same level + the same settings always produce the
    /// exact same terrain and block heights, so the original landscape can
    /// always be rebuilt. Lengths are in CELLS unless noted, heights in
    /// world units (same as TrackBlockSpawner's heights).
    /// </summary>
    [System.Serializable]
    public class TerrainGenerationSettings
    {
        [Tooltip("Startwert für alle Zufallsentscheidungen (Hügel, Flusslauf). Gleicher Wert = exakt dasselbe Gelände.")]
        public int seed = 1;

        [Tooltip("Höhenpunkte pro Blockkante (inklusive beider Ecken). Mehr = feinere Landschaft. Nachbarblöcke teilen sich ihre Kantenpunkte – deshalb passen sie im Original nahtlos zusammen.")]
        [Range(3, 33)] public int samplesPerEdge = 9;

        [Header("Strecke")]
        [Tooltip("Tiefste erlaubte Rillenhöhe (Welteinheiten). Eine Anordnung des Spielers, deren Trigger-Fälle die Bahn tiefer führen, ist ungültig.")]
        public float minTrackHeight = 0.15f;
        [Tooltip("Starthöhe für Felder ohne eigene Höhe bzw. SubLevel-Höhe (entspricht der Starthöhe des TrackBlockSpawners).")]
        public float defaultStartHeight = 1f;

        [Header("Landschaft")]
        [Tooltip("Halbe Breite des flachen Streifens um die Rille (in Feldern). Größer = breiterer ebener Weg neben der Bahn.")]
        [Range(0.05f, 0.5f)] public float trackCorridorHalfWidth = 0.28f;
        [Tooltip("Wie weit (in Feldern) das Gelände braucht, um vom flachen Streifen in die freie Landschaft überzugehen. Klein = steile Böschung, groß = sanfter Übergang.")]
        [Range(0.05f, 2f)] public float blendDistance = 0.5f;
        [Tooltip("Wie hoch Hügel und wie tief Mulden abseits der Bahn werden (Welteinheiten). 0 = flach.")]
        [Min(0f)] public float noiseAmplitude = 0.35f;
        [Tooltip("Wie dicht die Geländeformen liegen (Wellen pro Feld). Klein = wenige große, groß = viele kleine.")]
        [Min(0.01f)] public float noiseFrequency = 0.45f;
        [Tooltip("Ab diesem Wert (0–1) wird eine Erhebung zum Berg. Kleiner = mehr Berge.")]
        [Range(0f, 1f)] public float mountainThreshold = 0.45f;
        [Tooltip("Unterhalb dieses Werts (0–1, nach unten gemessen) entsteht ein See. Kleiner = mehr Seen.")]
        [Range(0f, 1f)] public float lakeThreshold = 0.35f;
        [Tooltip("Tiefster erlaubter Geländepunkt (Welteinheiten). Die Blöcke stehen auf einem gemeinsamen Boden bei 0.")]
        public float minTerrainHeight = 0.03f;

        [Header("Fluss")]
        [Tooltip("Ob ein Fluss durch die Landschaft läuft.")]
        public bool river = true;
        [Tooltip("Halbe Breite des Flussbetts (in Feldern).")]
        [Range(0.05f, 1f)] public float riverWidth = 0.22f;
        [Tooltip("Tiefe des Flussbetts (Welteinheiten).")]
        [Min(0f)] public float riverDepth = 0.2f;
        [Tooltip("Wie stark der Fluss Schleifen zieht (in Feldern). 0 = gerade.")]
        [Min(0f)] public float riverMeander = 0.8f;

        public int Resolution => Mathf.Clamp(samplesPerEdge, 3, 33);

        public TerrainGenerationSettings Clone() => (TerrainGenerationSettings)MemberwiseClone();
    }
}
