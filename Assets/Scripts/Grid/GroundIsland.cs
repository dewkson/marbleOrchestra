using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// A floating "diorama island" the whole level stands on (see 0075):
    /// a rounded-rectangle slab under the full grid (every SubLevel's area),
    /// its top face just below the track blocks' shared floor (spawner-local
    /// Y 0 - see TrackBlockSpawner's shared-floor invariant). Visible in
    /// both views, so the 2D->3D camera swing (CameraModeTransition) reads
    /// as tilting one continuous scene: top-down you look onto the island's
    /// top under the blocks, and while the camera tilts its edge and side
    /// walls come into view with the SkyBackground around it - instead of
    /// the blocks suddenly hanging in front of the sky.
    /// Procedural mesh (top + side walls as two submeshes, own colors),
    /// lit with RuntimeShaders.Lit so the blocks cast their shadows onto
    /// it. No collider - purely cosmetic, never touches the marble physics
    /// or input raycasts. Rebuilt whenever the grid's size or cell size
    /// changes (level load). Parented to the TrackBlockSpawner, whose local
    /// space is the one the blocks are laid out in.
    /// Lives on its own scene object (menu "Marble Orchestra > Umgebung
    /// (Himmel + Insel) in Szene anlegen") so its settings are editable in
    /// the Inspector; if the scene has none, CameraModeTransition adds one
    /// to the camera at runtime as a fallback.
    /// </summary>
    public class GroundIsland : MonoBehaviour
    {
        [SerializeField] private PathGrid grid;
        [SerializeField] private TrackBlockSpawner terrain;

        [Header("Shape")]
        [Tooltip("Extra ground around the grid, in cells.")]
        [SerializeField, Min(0f)] private float marginCells = 0.8f;
        [Tooltip("Corner radius, in cells.")]
        [SerializeField, Min(0f)] private float cornerRadiusCells = 0.9f;
        [Tooltip("How far the side walls reach down, in world units.")]
        [SerializeField, Min(0.01f)] private float thickness = 1.2f;
        [Tooltip("Spawner-local Y of the top face - just below the blocks' floor at 0.")]
        [SerializeField] private float topY = -0.01f;
        [SerializeField, Range(1, 16)] private int cornerSegments = 8;

        [Header("Colors")]
        [SerializeField] private Color topColor = new Color(0.94f, 0.84f, 0.66f); // warm sand - reads apart from the green blocks, fits blue and orange skies
        [SerializeField] private Color sideColor = new Color(0.66f, 0.46f, 0.32f); // earthy brown walls

        private GameObject island;
        private Mesh mesh;
        private Material topMaterial;
        private Material sideMaterial;
        private int builtWidth = -1;
        private int builtHeight = -1;
        private float builtCellSize = -1f;

        private void Awake()
        {
            if (grid == null) grid = FindAnyObjectByType<PathGrid>();
            if (terrain == null) terrain = FindAnyObjectByType<TrackBlockSpawner>();
        }

        private void OnDestroy()
        {
            if (island != null) Destroy(island);
            if (mesh != null) Destroy(mesh);
            if (topMaterial != null) Destroy(topMaterial);
            if (sideMaterial != null) Destroy(sideMaterial);
        }

        private void LateUpdate()
        {
            if (grid == null || grid.Width <= 0 || grid.Height <= 0) return;
            if (grid.Width == builtWidth && grid.Height == builtHeight && Mathf.Approximately(grid.CellSize, builtCellSize)) return;
            Rebuild();
        }

        private void Rebuild()
        {
            builtWidth = grid.Width;
            builtHeight = grid.Height;
            builtCellSize = grid.CellSize;

            if (island == null) CreateIsland();
            topMaterial.color = topColor;
            sideMaterial.color = sideColor;

            // Footprint in spawner-local XZ - the same space BuildTrack
            // places blocks in (cell local position x/y -> x/z).
            Vector3 a = grid.CellToLocalPosition(Vector2Int.zero);
            Vector3 b = grid.CellToLocalPosition(new Vector2Int(grid.Width - 1, grid.Height - 1));
            float half = grid.CellSize * (0.5f + marginCells);
            float minX = Mathf.Min(a.x, b.x) - half, maxX = Mathf.Max(a.x, b.x) + half;
            float minZ = Mathf.Min(a.y, b.y) - half, maxZ = Mathf.Max(a.y, b.y) + half;
            float radius = Mathf.Min(grid.CellSize * cornerRadiusCells, (maxX - minX) * 0.5f, (maxZ - minZ) * 0.5f);

            BuildMesh(RoundedRectOutline(minX, maxX, minZ, maxZ, radius, cornerSegments), new Vector2((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f));
        }

        private void CreateIsland()
        {
            island = new GameObject("GroundIsland");
            Transform parent = terrain != null ? terrain.transform : null;
            island.transform.SetParent(parent, false);

            mesh = new Mesh { name = "GroundIsland" };
            island.AddComponent<MeshFilter>().sharedMesh = mesh;

            topMaterial = MakeMaterial(0.15f);
            sideMaterial = MakeMaterial(0.05f);
            MeshRenderer renderer = island.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { topMaterial, sideMaterial };
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Material MakeMaterial(float smoothness)
        {
            Material material = new Material(RuntimeShaders.Lit); // not Shader.Find - see RuntimeShaders
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            return material;
        }

        /// Counter-clockwise (seen from above) outline points of a rounded
        /// rectangle in XZ.
        private static List<Vector2> RoundedRectOutline(float minX, float maxX, float minZ, float maxZ, float radius, int segments)
        {
            List<Vector2> points = new List<Vector2>();
            Vector2[] centers =
            {
                new Vector2(maxX - radius, minZ + radius),
                new Vector2(maxX - radius, maxZ - radius),
                new Vector2(minX + radius, maxZ - radius),
                new Vector2(minX + radius, minZ + radius)
            };
            for (int c = 0; c < 4; c++)
            {
                float startAngle = -90f + c * 90f;
                for (int s = 0; s <= segments; s++)
                {
                    float angle = (startAngle + 90f * s / segments) * Mathf.Deg2Rad;
                    points.Add(centers[c] + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                }
            }
            return points;
        }

        private void BuildMesh(List<Vector2> outline, Vector2 center)
        {
            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<int> top = new List<int>();
            List<int> sides = new List<int>();
            int n = outline.Count;

            // Top: fan around the center (the outline is convex).
            vertices.Add(new Vector3(center.x, topY, center.y));
            normals.Add(Vector3.up);
            for (int i = 0; i < n; i++)
            {
                vertices.Add(new Vector3(outline[i].x, topY, outline[i].y));
                normals.Add(Vector3.up);
            }
            for (int i = 0; i < n; i++)
            {
                int current = 1 + i;
                int next = 1 + (i + 1) % n;
                // Clockwise seen from above = facing up in Unity.
                top.Add(0);
                top.Add(next);
                top.Add(current);
            }

            // Side walls: one quad per outline edge, own vertices for flat
            // per-edge normals.
            float bottomY = topY - thickness;
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = outline[i];
                Vector2 p1 = outline[(i + 1) % n];
                Vector2 edge = p1 - p0;
                Vector3 normal = new Vector3(edge.y, 0f, -edge.x).normalized; // outward for a CCW outline

                int start = vertices.Count;
                vertices.Add(new Vector3(p0.x, topY, p0.y));
                vertices.Add(new Vector3(p1.x, topY, p1.y));
                vertices.Add(new Vector3(p1.x, bottomY, p1.y));
                vertices.Add(new Vector3(p0.x, bottomY, p0.y));
                for (int k = 0; k < 4; k++) normals.Add(normal);

                // Clockwise seen from outside = facing outward.
                sides.Add(start);
                sides.Add(start + 1);
                sides.Add(start + 2);
                sides.Add(start);
                sides.Add(start + 2);
                sides.Add(start + 3);
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(top, 0);
            mesh.SetTriangles(sides, 1);
            mesh.RecalculateBounds();
        }
    }
}
