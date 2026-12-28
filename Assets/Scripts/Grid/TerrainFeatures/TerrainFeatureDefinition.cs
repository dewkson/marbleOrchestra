using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The two families of terrain features (ticket 0090): Local features
    /// sit inside one cell (a tree, a rock) and travel with that cell's
    /// terrain block; Path features (a river, a road, a ridge) follow a
    /// course over several cells and keep one shared identity (Phase 3).
    /// </summary>
    public enum TerrainFeatureKind
    {
        Local = 0,
        Path = 1
    }

    /// <summary>
    /// What is drawn when a definition has no prefab - a simple
    /// procedural stand-in (see TerrainFeaturePlaceholder), so features
    /// can be placed and tested before real art exists.
    /// </summary>
    public enum TerrainFeaturePlaceholderShape
    {
        Tree = 0,
        Bush = 1,
        Rock = 2
    }

    /// <summary>
    /// Rules for placing a Local feature on the terrain. Phase 1 only stores
    /// them (and uses SurfaceOffset/AlignToSurface when drawing); the
    /// placement tools of Phase 2 enforce the rest.
    /// </summary>
    [System.Serializable]
    public class TerrainFeaturePlacementRules
    {
        [Tooltip("Steilster Hang (Grad), auf dem das Feature noch platziert wird. 90 = überall, kleine Werte = nur auf flachem Gelände.")]
        [Range(0f, 90f)] public float maxSlopeDegrees = 35f;
        [Tooltip("Mindestabstand (Welteinheiten, 1 Feld = 1,2) zu anderen Features beim Malen. Größer = lockerer Wald, 0 = beliebig dicht.")]
        [Min(0f)] public float minSpacing = 0.12f;
        [Tooltip("Wie stark sich das Feature an die Hangneigung anlehnt. 0 = steht immer senkrecht (Bäume), 1 = liegt flach auf dem Hang (Felsen, Gras).")]
        [Range(0f, 1f)] public float alignToSurface = 0f;
        [Tooltip("Verschiebt das Feature senkrecht zur Oberfläche (Welteinheiten). Negativ = sinkt etwas ein, damit es auf Hängen nicht schwebt.")]
        public float surfaceOffset = -0.01f;
        [Tooltip("An: Das Feature wird nie in den Schienenkorridor gesetzt, damit die Kugelbahn frei bleibt.")]
        public bool avoidTrackCorridor = true;
    }

    /// <summary>
    /// A reusable feature type (ticket 0090) - "Kiefer", "Busch", "Fels",
    /// later "Fluss". Placed features (TerrainFeatureInstance) reference it
    /// directly as an asset, like LevelData references its PipeDefinitions,
    /// so renaming or moving the asset never breaks a level. FeatureTypeId
    /// is a stable, human-readable key stored next to it for debugging and
    /// validation (Phase 5).
    /// </summary>
    [CreateAssetMenu(menuName = "MarbleOrchestra/Terrain Feature Definition", fileName = "TerrainFeature")]
    public class TerrainFeatureDefinition : ScriptableObject
    {
        [Tooltip("Eindeutiger Schlüssel dieses Feature-Typs (z. B. „pine_tree“). Wird beim Anlegen aus dem Dateinamen gebildet; später nicht mehr ändern, weil Prüfungen ihn verwenden.")]
        [SerializeField] private string featureTypeId;
        [Tooltip("Name, der im Level Editor angezeigt wird.")]
        [SerializeField] private string displayName;
        [Tooltip("Lokal = sitzt in einem Feld und wandert mit dessen Block (Baum, Fels). Verlauf = zieht sich über mehrere Felder (Fluss, Straße – ab Phase 3).")]
        [SerializeField] private TerrainFeatureKind kind = TerrainFeatureKind.Local;

        [Header("Darstellung")]
        [Tooltip("Das Objekt, das im Spiel und in der Vorschau erscheint. Leer = einfacher Platzhalter in der Form unten.")]
        [SerializeField] private GameObject prefab;
        [Tooltip("Form des Platzhalters, solange kein Prefab gesetzt ist.")]
        [SerializeField] private TerrainFeaturePlaceholderShape placeholderShape = TerrainFeaturePlaceholderShape.Tree;
        [Tooltip("Farbe des Platzhalters (Krone, Busch oder Fels).")]
        [SerializeField] private Color placeholderColor = new Color(0.22f, 0.45f, 0.20f);

        [Header("Standardwerte")]
        [Tooltip("Kleinste und größte Größe beim Platzieren (1 = Originalgröße). Jedes Feature bekommt einen zufälligen Wert dazwischen.")]
        [SerializeField] private Vector2 scaleRange = new Vector2(0.85f, 1.15f);
        [Tooltip("An: Jedes Feature wird beim Platzieren zufällig um die Hochachse gedreht.")]
        [SerializeField] private bool randomYaw = true;

        [Header("Platzierung")]
        [SerializeField] private TerrainFeaturePlacementRules placement = new TerrainFeaturePlacementRules();

        public string FeatureTypeId => string.IsNullOrEmpty(featureTypeId) ? name : featureTypeId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public TerrainFeatureKind Kind => kind;
        public GameObject Prefab => prefab;
        public TerrainFeaturePlaceholderShape PlaceholderShape => placeholderShape;
        public Color PlaceholderColor => placeholderColor;
        public float MinScale => Mathf.Max(0.01f, Mathf.Min(scaleRange.x, scaleRange.y));
        public float MaxScale => Mathf.Max(0.01f, Mathf.Max(scaleRange.x, scaleRange.y));
        public bool RandomYaw => randomYaw;
        public TerrainFeaturePlacementRules Placement => placement ?? (placement = new TerrainFeaturePlacementRules());

        /// Sets up a new definition (editor "create example" buttons, tests).
        public void Configure(string typeId, string label, TerrainFeatureKind featureKind, TerrainFeaturePlaceholderShape shape, Color color)
        {
            featureTypeId = typeId;
            displayName = label;
            kind = featureKind;
            placeholderShape = shape;
            placeholderColor = color;
        }

        private void OnValidate()
        {
            if (string.IsNullOrEmpty(featureTypeId)) featureTypeId = name;
        }
    }
}
