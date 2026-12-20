using NUnit.Framework;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of TerrainSculptRules (ticket 0085, Phase 3): what a
    /// brush stroke on the sculpt workbench may change. A hand-made frame
    /// of four samples: pinned, inside the protected margin, halfway
    /// through the blend, free landscape.
    /// </summary>
    public class TerrainSculptRulesTests
    {
        private const float Eps = 1e-5f;

        private static BaseTerrainSettings Settings => new BaseTerrainSettings
        {
            protectionMargin = 0.2f,
            blendDistance = 1f,
            minHeight = 0.05f,
            maxHeight = 3f
        };

        private static TerrainRailFrame Frame() => new TerrainRailFrame
        {
            SamplesX = 4,
            SamplesY = 1,
            Steps = 4,
            AnyRail = true,
            Pinned = new[] { true, false, false, false },
            PinValue = new[] { 1.25f, 0f, 0f, 0f },
            RailDistance = new[] { 0f, 0.1f, 0.7f, 5f }
        };

        [Test]
        public void Corridor_GoesBackToTheRailHeight()
        {
            Assert.AreEqual(1.25f, TerrainSculptRules.Apply(0, 1.25f, 2f, Frame(), Settings, protectMargin: true), Eps);
            Assert.AreEqual(1.25f, TerrainSculptRules.Apply(0, 1.25f, 0.3f, Frame(), Settings, protectMargin: false), Eps, "also without margin protection");
        }

        [Test]
        public void Margin_FadesTheStrokeOutTowardsTheTrack()
        {
            TerrainRailFrame frame = Frame();
            Assert.AreEqual(1f, TerrainSculptRules.Apply(1, 1f, 2f, frame, Settings, true), Eps, "inside the protection margin: no change");
            float half = TerrainSculptRules.Apply(2, 1f, 2f, frame, Settings, true);
            Assert.AreEqual(1.5f, half, Eps, "halfway through the blend: half the stroke (smoothstep(0.5) = 0.5)");
            Assert.AreEqual(2f, TerrainSculptRules.Apply(3, 1f, 2f, frame, Settings, true), Eps, "free landscape: the full stroke");
            Assert.AreEqual(2f, TerrainSculptRules.Apply(1, 1f, 2f, frame, Settings, false), Eps, "margin protection off");
        }

        [Test]
        public void HeightRange_IsKept()
        {
            Assert.AreEqual(3f, TerrainSculptRules.Apply(3, 1f, 9f, Frame(), Settings, true), Eps);
            Assert.AreEqual(0.05f, TerrainSculptRules.Apply(3, 1f, -2f, Frame(), Settings, true), Eps);
        }

        [Test]
        public void ApplyAll_CountsCorrections()
        {
            float[] before = { 1.25f, 1f, 1f, 1f };
            float[] sculpted = { 2f, 2f, 2f, 1f };
            int corrected = TerrainSculptRules.ApplyAll(before, sculpted, Frame(), Settings, protectMargin: true);
            Assert.AreEqual(3, corrected, "corridor, margin and blend corrected; the untouched sample not");
            CollectionAssert.AreEqual(new[] { 1.25f, 1f, 1.5f, 1f }, sculpted);
        }
    }
}
