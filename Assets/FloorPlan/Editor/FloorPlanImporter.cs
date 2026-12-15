using UnityEditor;

namespace FloorPlanVR
{
    // Pictures dropped into a Resources/FloorPlans folder keep their exact pixels. By default Unity would shrink, stretch and compress them.
    internal sealed class FloorPlanImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Resources/FloorPlans/"))
                return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.isReadable = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 4096; // the detector does not use more
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.mipmapEnabled = true;  // for clean thumbnails
        }
    }
}
