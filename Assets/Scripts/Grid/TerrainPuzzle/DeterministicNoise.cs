using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Seeded value noise from an integer hash - never UnityEngine.Random or
    /// Mathf.PerlinNoise - so terrain generation (BaseTerrainGenerator,
    /// BaseTerrainGenerator) is reproducible everywhere, tests included.
    /// </summary>
    public static class DeterministicNoise
    {
        /// Hash of an integer lattice point, in [0, 1].
        public static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        /// Smoothly interpolated lattice noise, in [0, 1].
        public static float ValueNoise(float x, float y, int seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = SmoothStep01(x - ix);
            float fy = SmoothStep01(y - iy);
            float a = Mathf.Lerp(Hash(ix, iy, seed), Hash(ix + 1, iy, seed), fx);
            float b = Mathf.Lerp(Hash(ix, iy + 1, seed), Hash(ix + 1, iy + 1, seed), fx);
            return Mathf.Lerp(a, b, fy);
        }

        /// Three octaves of value noise, normalized to [0, 1].
        public static float Fbm(float x, float y, int seed)
        {
            float sum = 0f, amplitude = 1f, total = 0f, frequency = 1f;
            for (int octave = 0; octave < 3; octave++)
            {
                sum += ValueNoise(x * frequency, y * frequency, seed + octave * 101) * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                frequency *= 2f;
            }
            return sum / total;
        }

        public static float SmoothStep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
