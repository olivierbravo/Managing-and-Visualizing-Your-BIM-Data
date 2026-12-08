namespace LidarScope.Terrain
{
    /// <summary>Source d'altitudes. Le paramètre <c>distance</c> permet de choisir la résolution.</summary>
    public interface ITerrainSampler
    {
        /// <summary>Altitude (m) en (x, y) Lambert-93, ou NaN si inconnue.</summary>
        float Height(double x, double y, double distanceFromViewer);
    }
}
