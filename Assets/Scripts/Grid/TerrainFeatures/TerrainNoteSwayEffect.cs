using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Example effect (ticket 0090, Phase 5): vegetation reacts to the music
    /// - when a note is played nearby (TerrainFeatureEvents.NotePlayed),
    /// the plant swings away from it, hops (squash and stretch), flashes in a
    /// color and settles again. Closer = stronger.
    /// </summary>
    [CreateAssetMenu(menuName = "MarbleOrchestra/Terrain Feature Effect/Wippen bei Musik", fileName = "Wippen bei Musik")]
    public sealed class TerrainNoteSwayEffect : TerrainFeatureEffect
    {
        [Tooltip("Bis zu welcher Entfernung von einem gespielten Ton die Pflanze reagiert (Welteinheiten, 1 Feld = 1,2).")]
        [Min(0.01f)] public float radius = 1.8f;
        [Tooltip("Stärkster Ausschlag direkt neben dem Ton (Grad). Weiter entfernte Pflanzen schwingen schwächer.")]
        [Range(0f, 40f)] public float angle = 16f;
        [Tooltip("Wie lange die Reaktion dauert, bis die Pflanze wieder still steht (Sekunden).")]
        [Min(0.05f)] public float duration = 1.1f;
        [Tooltip("Wie stark die Pflanze beim Ton gestaucht wird und danach in die Höhe federt (0 = kein Hüpfen, 0,2 = 20 %).")]
        [Range(0f, 0.5f)] public float squash = 0.18f;
        [Tooltip("Farbe, in der die Pflanze beim Ton kurz aufleuchtet.")]
        public Color flashColor = new Color(1f, 0.92f, 0.45f);
        [Tooltip("Wie deutlich die Pflanze diese Farbe annimmt (0 = gar nicht, 1 = ganz). Der Farbblitz klingt schneller ab als das Schwingen.")]
        [Range(0f, 1f)] public float flashStrength = 0.65f;

        public override bool AppliesTo(TerrainFeaturePart part) => part == TerrainFeaturePart.Instance;

        public override void Attach(TerrainFeatureView view) =>
            view.gameObject.AddComponent<TerrainNoteSway>().Configure(radius, angle, duration, squash, flashColor, flashStrength);
    }
}
