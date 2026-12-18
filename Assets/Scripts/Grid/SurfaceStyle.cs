namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// How a level's 3D view is built (see 0088) - set once per LevelData
    /// in the Level Grid Editor's Visuals tab.
    /// Blocks: every cell is its own block with edges - track blocks with
    /// their groove, flat filler blocks around them (the classic look).
    /// SeamlessTerrain: the rail blocks are embedded in one continuous
    /// terrain mesh (SeamlessTerrain) that meets their shoulders exactly,
    /// so there are no edges or steps between cells. On a terrain puzzle
    /// the terrain follows the placed terrain blocks' heightmaps.
    /// </summary>
    public enum SurfaceStyle
    {
        Blocks,
        SeamlessTerrain
    }
}
