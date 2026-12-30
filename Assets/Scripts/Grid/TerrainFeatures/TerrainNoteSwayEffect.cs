using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Example effect (ticket 0090, Phase 5): vegetation reacts to the music
    /// - when a note is played nearby (TerrainFeatureEvents.NotePlayed),
    /// the plant sways away from it and settles again. Closer = stronger.
    /// </summary>
    [CreateAssetMenu(menuName = "MarbleOrchestra/Terrain Feature Effect/Wippen bei Musik", fileName = "Wippen bei Musik")]
    public sealed class TerrainNoteSwayEffect : TerrainFeatureEffect
    {
        [Tooltip("Bis zu welcher Entfernung von einem gespielten Ton die Pflanze reagiert (Welteinheiten, 1 Feld = 1,2).")]
        [Min(0.01f)] public float radius = 1.8f;
        [Tooltip("Stärkster Ausschlag direkt neben dem Ton (Grad).")]
        [Range(0f, 30f)] public float angle = 7f;
        [Tooltip("Wie lange das Wippen dauert, bis die Pflanze wieder still steht (Sekunden).")]
        [Min(0.05f)] public float duration = 0.9f;

        public override bool AppliesTo(TerrainFeaturePart part) => part == TerrainFeaturePart.Instance;

        public override void Attach(TerrainFeatureView view) =>
            view.gameObject.AddComponent<TerrainNoteSway>().Configure(radius, angle, duration);
    }
}
