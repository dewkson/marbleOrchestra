using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain surface of one track cell in the terrain-first workflow
    /// (ticket 0085): the block becomes landscape, only its groove is set
    /// in. Built on a fine n x n grid over the cell and split exactly along
    /// the groove's edge - every grid triangle is clipped against the hole
    /// function (negative = inside the groove), so the edge follows straight
    /// and curved grooves alike without stair steps. The part outside the
    /// groove goes to `outsideTriangles`; the inside either to
    /// `insideTriangles` (e.g. the editor preview's carved groove) or, with
    /// null, is cut away (in the game the TrackBlock's groove insert fills
    /// it). Vertices are shared within each side, so the surface shades
    /// smoothly; a point on the groove's edge exists once per side.
    ///
    /// Positions are spawner-local X/Z; the heights come from the caller.
    /// Used by SeamlessTerrain (game) and TerrainAuthoringPreview (editor),
    /// so both show the same cut.
    /// </summary>
    public static class RailCellSurface
    {
        public static void Append(Vector2 cellMin, float cellSize, int n,
            Func<Vector2, float> hole, Func<Vector2, float> outsideHeight, Func<Vector2, float> insideHeight,
            List<Vector3> vertices, List<Vector2> uvs, Func<Vector2, Vector2> uvOf,
            List<int> outsideTriangles, List<int> insideTriangles)
        {
            n = Mathf.Max(1, n);
            int points = n + 1;
            Vector2[] position = new Vector2[points * points];
            float[] holeValue = new float[points * points];
            for (int j = 0; j < points; j++)
            {
                for (int i = 0; i < points; i++)
                {
                    Vector2 p = cellMin + new Vector2(i / (float)n * cellSize, j / (float)n * cellSize);
                    position[j * points + i] = p;
                    holeValue[j * points + i] = hole(p);
                }
            }

            Dictionary<long, int> outsideIndex = new Dictionary<long, int>();
            Dictionary<long, int> insideIndex = new Dictionary<long, int>();
            List<Vector2> polygonP = new List<Vector2>(4);
            List<float> polygonS = new List<float>(4);
            List<Vector2> clipped = new List<Vector2>(5);

            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    int a = j * points + i, b = a + 1, c = a + points, d = c + 1;
                    ClipTriangle(a, c, b);
                    ClipTriangle(b, c, d);
                }
            }

            void ClipTriangle(int i0, int i1, int i2)
            {
                polygonP.Clear(); polygonS.Clear();
                polygonP.Add(position[i0]); polygonS.Add(holeValue[i0]);
                polygonP.Add(position[i1]); polygonS.Add(holeValue[i1]);
                polygonP.Add(position[i2]); polygonS.Add(holeValue[i2]);

                bool anyOutside = holeValue[i0] >= 0f || holeValue[i1] >= 0f || holeValue[i2] >= 0f;
                bool anyInside = holeValue[i0] < 0f || holeValue[i1] < 0f || holeValue[i2] < 0f;

                if (anyOutside && Clip(keepOutside: true)) Emit(outsideTriangles, outsideIndex, outsideHeight);
                if (anyInside && insideTriangles != null && Clip(keepOutside: false)) Emit(insideTriangles, insideIndex, insideHeight);
            }

            // Sutherland-Hodgman against the zero line of the (linearly
            // interpolated) hole function - a triangle stays convex.
            bool Clip(bool keepOutside)
            {
                clipped.Clear();
                int count = polygonP.Count;
                for (int k = 0; k < count; k++)
                {
                    Vector2 p0 = polygonP[k], p1 = polygonP[(k + 1) % count];
                    float s0 = polygonS[k], s1 = polygonS[(k + 1) % count];
                    bool in0 = keepOutside ? s0 >= 0f : s0 < 0f;
                    bool in1 = keepOutside ? s1 >= 0f : s1 < 0f;
                    if (in0) clipped.Add(p0);
                    if (in0 != in1)
                    {
                        float t = s0 / (s0 - s1);
                        clipped.Add(Vector2.Lerp(p0, p1, t));
                    }
                }
                return clipped.Count >= 3;
            }

            void Emit(List<int> triangles, Dictionary<long, int> index, Func<Vector2, float> heightAt)
            {
                int first = IndexOf(clipped[0], index, heightAt);
                for (int k = 1; k + 1 < clipped.Count; k++)
                {
                    int second = IndexOf(clipped[k], index, heightAt);
                    int third = IndexOf(clipped[k + 1], index, heightAt);
                    if (first == second || second == third || first == third) continue;

                    // Facing up: Cross(v1 - v0, v2 - v0).y > 0 (Unity, clockwise seen from above).
                    Vector3 v0 = vertices[first], v1 = vertices[second], v2 = vertices[third];
                    float crossY = (v1.z - v0.z) * (v2.x - v0.x) - (v1.x - v0.x) * (v2.z - v0.z);
                    if (Mathf.Abs(crossY) < 1e-12f) continue;
                    triangles.Add(first);
                    if (crossY > 0f) { triangles.Add(second); triangles.Add(third); }
                    else { triangles.Add(third); triangles.Add(second); }
                }
            }

            int IndexOf(Vector2 p, Dictionary<long, int> index, Func<Vector2, float> heightAt)
            {
                long key = ((long)Mathf.RoundToInt(p.x * 100000f) << 32) ^ (uint)Mathf.RoundToInt(p.y * 100000f);
                if (index.TryGetValue(key, out int existing)) return existing;
                int created = vertices.Count;
                vertices.Add(new Vector3(p.x, heightAt(p), p.y));
                uvs?.Add(uvOf != null ? uvOf(p) : p);
                index[key] = created;
                return created;
            }
        }
    }
}
