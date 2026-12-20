using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain puzzle's height rules for the validator (see
    /// TerrainCompatibilityValidator.ChainHeights). The landscape itself
    /// comes from the authored terrain (TerrainAuthoringData), not from
    /// here. The type keeps its name so existing level assets still load.
    /// </summary>
    [System.Serializable]
    public class TerrainGenerationSettings
    {
        [Tooltip("Tiefste erlaubte Rillenhöhe (Welteinheiten). Eine Anordnung des Spielers, deren Trigger-Fälle die Bahn tiefer führen, ist ungültig.")]
        public float minTrackHeight = 0.15f;
        [Tooltip("Starthöhe für Felder ohne eigene Höhe bzw. SubLevel-Höhe (entspricht der Starthöhe des TrackBlockSpawners). Wird beim Erzeugen der Terrain-Blöcke gesetzt.")]
        public float defaultStartHeight = 1f;
    }
}
