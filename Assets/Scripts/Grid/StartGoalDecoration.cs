using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Start and Goal decorations that read from straight above too (see
    /// 0078) - the planning view's cards are the top view of these blocks
    /// (see 0077), so a Start/Goal must be recognizable without any label.
    /// Both are a round hole in the block's top at the groove's sealed end,
    /// with a light lip around it:
    /// - Start: a dark hole - the marble comes up out of the block through
    ///   it, from an angled tube inside the block (see StartHoleMarbleTrace),
    ///   and rolls on along the groove.
    /// - Goal: the opening is filled with a checkered pattern - the marble
    ///   rolls into it and sinks away (see GoalHoleMarbleTrace).
    /// The hole is a disc lying just above the surface: anything of the
    /// marble below it is covered, so a marble passing through the disc
    /// plane reads as coming out of / dropping into a real hole - no cut
    /// into the block mesh needed. The disc is wider than the groove and
    /// covers its sealed end.
    /// All in the block's own local space (see TrackBlock): local +Z is the
    /// marble's travel direction, the shoulders lie at Y 0, the groove
    /// floor at -grooveRadius. A child of the block without a collider
    /// (the marble never touches it in Kinematic3D), destroyed with it.
    /// </summary>
    public static class StartGoalDecoration
    {
        private const int Segments = 32;
        private const float HoleY = 0.003f; // just above the shoulders, so it never z-fights with them
        private const float LipY = 0.004f;
        private const float CheckerSquaresAcross = 4f; // Goal pattern: squares across the hole's diameter (2 x 2 texture, see TrackBlockSpawner)

        /// Radius of the Start/Goal hole - wider than the groove and the
        /// marble, so the disc covers the groove's sealed end and the whole
        /// marble while it is below the surface.
        public static float HoleRadius(float grooveRadius, float marbleRadius) => Mathf.Max(grooveRadius, marbleRadius) * 1.3f;

        /// Local Z of the Start hole's center: the groove's sealed end
        /// (-railExtension) lies under the front part of the disc.
        public static float StartHoleZ(float railExtension, float holeRadius) => -railExtension + holeRadius * 0.5f;

        /// Local Z of the Goal hole's center: the groove's sealed end
        /// (+railExtension) lies under the back part of the disc.
        public static float GoalHoleZ(float railExtension, float holeRadius) => railExtension - holeRadius * 0.5f;

        public static void BuildStart(TrackBlock block, float railExtension, float grooveRadius, float marbleRadius, Material holeMaterial, Material lipMaterial)
        {
            float radius = HoleRadius(grooveRadius, marbleRadius);
            BuildHole(block, "StartHole", StartHoleZ(railExtension, radius), radius, holeMaterial, lipMaterial);
        }

        public static void BuildGoal(TrackBlock block, float railExtension, float grooveRadius, float marbleRadius, Material checkerMaterial, Material lipMaterial)
        {
            float radius = HoleRadius(grooveRadius, marbleRadius);
            BuildHole(block, "GoalHole", GoalHoleZ(railExtension, radius), radius, checkerMaterial, lipMaterial);
        }

        /// Disc (submesh 0, `fillMaterial`) and lip ring (submesh 1) around
        /// local (0, -, z). UVs are planar across the disc, so a textured
        /// fill (the Goal's checker) shows CheckerSquaresAcross squares.
        private static void BuildHole(TrackBlock block, string name, float z, float radius, Material fillMaterial, Material lipMaterial)
        {
            float lipWidth = radius * 0.18f;
            float uvScale = CheckerSquaresAcross * 0.5f / (2f * radius); // 2 squares per UV unit (2 x 2 texture)

            List<Vector3> vertices = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> fill = new List<int>();
            List<int> lip = new List<int>();

            // Disc: a fan around the center.
            int center = AddVertex(vertices, uvs, new Vector3(0f, HoleY, z), z, uvScale);
            int discRing = vertices.Count;
            for (int i = 0; i < Segments; i++) AddVertex(vertices, uvs, RingPoint(i, radius, HoleY, z), z, uvScale);

            // Lip: an annulus around it.
            int innerRing = vertices.Count;
            for (int i = 0; i < Segments; i++) AddVertex(vertices, uvs, RingPoint(i, radius, LipY, z), z, uvScale);
            int outerRing = vertices.Count;
            for (int i = 0; i < Segments; i++) AddVertex(vertices, uvs, RingPoint(i, radius + lipWidth, LipY, z), z, uvScale);

            for (int i = 0; i < Segments; i++)
            {
                int next = (i + 1) % Segments;
                AddUpTriangle(vertices, fill, center, discRing + i, discRing + next);
                AddUpTriangle(vertices, lip, innerRing + i, outerRing + i, outerRing + next);
                AddUpTriangle(vertices, lip, innerRing + i, outerRing + next, innerRing + next);
            }

            Mesh mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(fill, 0);
            mesh.SetTriangles(lip, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject go = new GameObject(name);
            go.transform.SetParent(block.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { fillMaterial, lipMaterial };
        }

        private static Vector3 RingPoint(int index, float radius, float y, float z)
        {
            float angle = 2f * Mathf.PI * index / Segments;
            return new Vector3(Mathf.Sin(angle) * radius, y, z + Mathf.Cos(angle) * radius);
        }

        private static int AddVertex(List<Vector3> vertices, List<Vector2> uvs, Vector3 position, float centerZ, float uvScale)
        {
            vertices.Add(position);
            uvs.Add(new Vector2(position.x * uvScale, (position.z - centerZ) * uvScale));
            return vertices.Count - 1;
        }

        /// Unity's front face is the one for which Cross(b - a, c - a)
        /// points towards the viewer - the winding is swapped so the
        /// triangle faces up.
        private static void AddUpTriangle(List<Vector3> vertices, List<int> triangles, int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            triangles.Add(a);
            if (normal.y >= 0f) { triangles.Add(b); triangles.Add(c); }
            else { triangles.Add(c); triangles.Add(b); }
        }
    }
}
