using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Turns terrain blocks into simple meshes: a heightmap top surface plus
    /// side walls down to the shared floor (y = 0), colored per sample by a
    /// tiny texture (feature + height). Used by the Level Grid Editor's
    /// terrain preview today; meant as the starting point for the real 3D
    /// terrain reconstruction in the simulation (Phase 5). No groove is cut
    /// yet - the track corridor only shows as flat, sand-colored ground.
    /// </summary>
    public static class TerrainBlockMeshBuilder
    {
        private static readonly Color GroundLow = new Color(0.26f, 0.42f, 0.18f);
        private static readonly Color GroundHigh = new Color(0.55f, 0.62f, 0.30f);
        private static readonly Color TrackColor = new Color(0.72f, 0.60f, 0.40f);
        private static readonly Color RiverColor = new Color(0.20f, 0.50f, 0.85f);
        private static readonly Color LakeColor = new Color(0.12f, 0.36f, 0.70f);
        private static readonly Color MountainLow = new Color(0.45f, 0.42f, 0.40f);
        private static readonly Color MountainHigh = new Color(0.92f, 0.92f, 0.95f);

        /// Builds every placed block of an arrangement under `root`, cell
        /// (x, y) centered at ((x + 0.5) * cellSize, 0, (y + 0.5) * cellSize)
        /// in root's local space, each at its evaluated absolute height.
        public static void BuildArrangement(TerrainPuzzleData data, TerrainArrangementEvaluation evaluation, int width, float cellSize, Transform root)
        {
            for (int index = 0; index < evaluation.Placement.Length; index++)
            {
                TerrainBlockData block = data.GetBlock(evaluation.Placement[index]);
                if (block == null) continue;

                Vector2Int cell = new Vector2Int(index % width, index / width);
                GameObject go = BuildBlock(block, evaluation.PlacedReference[index], cellSize);
                go.name = $"TerrainBlock_{block.BlockId}_at_{cell.x}_{cell.y}";
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3((cell.x + 0.5f) * cellSize, 0f, (cell.y + 0.5f) * cellSize);
            }
        }

        /// One block as a GameObject centered on its cell (local origin =
        /// cell center at floor level).
        public static GameObject BuildBlock(TerrainBlockData block, float absoluteReference, float cellSize)
        {
            GameObject go = new GameObject($"TerrainBlock_{block.BlockId}");
            go.AddComponent<MeshFilter>().sharedMesh = BuildMesh(block, absoluteReference, cellSize);

            Material material = new Material(RuntimeShaders.Lit) { name = $"TerrainBlock_{block.BlockId}" };
            material.mainTexture = BuildTexture(block);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        public static Mesh BuildMesh(TerrainBlockData block, float absoluteReference, float cellSize)
        {
            int n = block.Resolution;
            List<Vector3> vertices = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> triangles = new List<int>();

            Vector3 TopPoint(int i, int j) => new Vector3((i / (n - 1f) - 0.5f) * cellSize, Mathf.Max(0f, absoluteReference + block.GetHeight(i, j)), (j / (n - 1f) - 0.5f) * cellSize);
            Vector2 Uv(int i, int j) => new Vector2((i + 0.5f) / n, (j + 0.5f) / n);

            // Top surface.
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    vertices.Add(TopPoint(i, j));
                    uvs.Add(Uv(i, j));
                }
            }
            for (int j = 0; j < n - 1; j++)
            {
                for (int i = 0; i < n - 1; i++)
                {
                    int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                    triangles.AddRange(new[] { a, c, b, b, c, d });
                }
            }

            // Side walls down to the floor - they make a seam between two
            // blocks visible as a step.
            // Unity's front faces wind clockwise as seen from outside.
            AddWall(n, vertices, uvs, triangles, k => (k, 0), TopPoint, Uv, flip: true);           // Down (-z)
            AddWall(n, vertices, uvs, triangles, k => (k, n - 1), TopPoint, Uv, flip: false);      // Up (+z)
            AddWall(n, vertices, uvs, triangles, k => (0, k), TopPoint, Uv, flip: false);          // Left (-x)
            AddWall(n, vertices, uvs, triangles, k => (n - 1, k), TopPoint, Uv, flip: true);       // Right (+x)

            Mesh mesh = new Mesh { name = $"TerrainBlock_{block.BlockId}" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            FinishMesh(mesh);
            return mesh;
        }

        /// Normals, tangents and bounds - with every zero/NaN normal or
        /// tangent replaced by a valid one. A wall of zero height or with
        /// the same UV top and bottom (as these walls have) yields them,
        /// and URP renders such a vertex as a NaN pixel that bloom blows up
        /// into a white flash over the whole view (same fix as TrackBlock's
        /// SanitizeNormals/SanitizeTangents).
        public static void FinishMesh(Mesh mesh)
        {
            mesh.RecalculateNormals();
            Vector3[] normals = mesh.normals;
            for (int i = 0; i < normals.Length; i++)
            {
                Vector3 n = normals[i];
                if (float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z) || float.IsInfinity(n.x) || float.IsInfinity(n.y) || float.IsInfinity(n.z) || n.sqrMagnitude < 1e-8f)
                    normals[i] = Vector3.up;
            }
            mesh.normals = normals;

            mesh.RecalculateTangents();
            Vector4[] tangents = mesh.tangents;
            for (int i = 0; i < tangents.Length; i++)
            {
                Vector4 t = tangents[i];
                Vector3 t3 = new Vector3(t.x, t.y, t.z);
                bool finite = !(float.IsNaN(t.x) || float.IsNaN(t.y) || float.IsNaN(t.z) || float.IsNaN(t.w) || float.IsInfinity(t.x) || float.IsInfinity(t.y) || float.IsInfinity(t.z));
                if (finite && t3.sqrMagnitude > 1e-8f && Mathf.Abs(Vector3.Dot(t3.normalized, normals[i])) < 0.99f) continue;

                Vector3 axis = Mathf.Abs(normals[i].x) < 0.9f ? Vector3.right : Vector3.forward;
                Vector3 tangent = Vector3.Cross(axis, normals[i]).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, 1f);
            }
            mesh.tangents = tangents;
            mesh.RecalculateBounds();
        }

        private static void AddWall(int n, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            System.Func<int, (int i, int j)> edgeSample, System.Func<int, int, Vector3> topPoint, System.Func<int, int, Vector2> uv, bool flip)
        {
            int start = vertices.Count;
            for (int k = 0; k < n; k++)
            {
                (int i, int j) = edgeSample(k);
                Vector3 top = topPoint(i, j);
                vertices.Add(top);
                vertices.Add(new Vector3(top.x, 0f, top.z));
                uvs.Add(uv(i, j));
                uvs.Add(uv(i, j));
            }
            for (int k = 0; k < n - 1; k++)
            {
                int top0 = start + k * 2, bottom0 = top0 + 1, top1 = top0 + 2, bottom1 = top0 + 3;
                if (flip) triangles.AddRange(new[] { top0, top1, bottom0, bottom0, top1, bottom1 });
                else triangles.AddRange(new[] { top0, bottom0, top1, top1, bottom0, bottom1 });
            }
        }

        public static Texture2D BuildTexture(TerrainBlockData block)
        {
            int n = block.Resolution;
            Texture2D texture = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = $"TerrainBlock_{block.BlockId}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color[] pixels = new Color[n * n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    pixels[j * n + i] = SampleColor(block.GetFeature(i, j), block.ReferenceHeight + block.GetHeight(i, j));
                }
            }
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        /// The preview's palette - also a reasonable base for the 2D planning
        /// cards' top-down terrain look later (Phase 5).
        public static Color SampleColor(TerrainFeature feature, float absoluteHeight)
        {
            float t = Mathf.InverseLerp(0f, 1.5f, absoluteHeight);
            switch (feature)
            {
                case TerrainFeature.Track: return TrackColor;
                case TerrainFeature.River: return RiverColor;
                case TerrainFeature.Lake: return LakeColor;
                case TerrainFeature.Mountain: return Color.Lerp(MountainLow, MountainHigh, t);
                default: return Color.Lerp(GroundLow, GroundHigh, t);
            }
        }
    }
}
