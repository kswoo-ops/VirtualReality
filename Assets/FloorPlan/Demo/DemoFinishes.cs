using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    internal sealed class DemoFinishes
    {
        internal static readonly Color Oak = new Color(0.73f, 0.48f, 0.26f);
        internal static readonly Color Bronze = new Color(0.39f, 0.28f, 0.17f);
        internal static readonly Color Charcoal = new Color(0.15f, 0.16f, 0.13f);
        internal static readonly Color Green = new Color(0.21f, 0.32f, 0.26f);
        internal static readonly Color Cream = new Color(0.91f, 0.84f, 0.71f);

        internal readonly Texture2D Wood = CreateOakTexture(false);
        internal readonly Texture2D Planks = CreateOakTexture(true);
        private readonly Dictionary<(Vector3 size, float radius), Mesh> roundedBoxes = new();

        private static Material baseMaterial;

        // Primitives created at run time carry the built-in Standard material, which renders pink under URP.
        private static Material BaseMaterial()
        {
            if (baseMaterial != null)
                return baseMaterial;
            Shader shader = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null
                ? Shader.Find("Standard")
                : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null)
                return null;
            baseMaterial = new Material(shader) { name = "Floor plan demo finish" };
            baseMaterial.EnableKeyword("_EMISSION");
            return baseMaterial;
        }

        internal static void Paint(Renderer renderer, Color color, float gloss = 0.18f,
            Texture texture = null, Vector4 textureTransform = default, Color emission = default)
        {
            bool scriptable = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
            Material material = scriptable ? BaseMaterial() : null;
            if (material != null && renderer.sharedMaterial != material &&
                (renderer.sharedMaterial == null || !renderer.sharedMaterial.shader.name.StartsWith("Universal Render Pipeline")))
                renderer.sharedMaterial = material;

            // Standard names first, URP Lit names second, so the same call works in either pipeline.
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", color);
            properties.SetColor("_BaseColor", color);
            properties.SetFloat("_Glossiness", gloss);
            properties.SetFloat("_Smoothness", gloss);
            if (texture != null)
            {
                properties.SetTexture("_MainTex", texture);
                properties.SetVector("_MainTex_ST", textureTransform);
                properties.SetTexture("_BaseMap", texture);
                properties.SetVector("_BaseMap_ST", textureTransform);
            }
            if (emission.maxColorComponent > 0f)
                properties.SetColor("_EmissionColor", emission);
            renderer.SetPropertyBlock(properties);
        }

        internal Mesh RoundedBox(Vector3 size, float radius)
        {
            if (roundedBoxes.TryGetValue((size, radius), out Mesh cached))
                return cached;

            Vector3 halfSize = size / 2f;
            float bevel = Mathf.Min(radius, 0.45f * Mathf.Min(size.x, Mathf.Min(size.y, size.z)));
            Vector3 inset = halfSize - Vector3.one * bevel;
            var vertices = new List<Vector3>(96);
            var normals = new List<Vector3>(96);
            var uv = new List<Vector2>(96);
            var triangles = new List<int>(324);
            foreach (Vector3 normal in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                Vector3 along = normal.y != 0f ? Vector3.right : Vector3.Cross(Vector3.up, normal);
                Vector3 across = Vector3.Cross(normal, along);
                float halfWidth = Vector3.Dot(Abs(along), halfSize);
                float halfHeight = Vector3.Dot(Abs(across), halfSize);
                float[] columns = { -halfWidth, -halfWidth + bevel, halfWidth - bevel, halfWidth };
                float[] rows = { -halfHeight, -halfHeight + bevel, halfHeight - bevel, halfHeight };
                int start = vertices.Count;
                for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                {
                    Vector3 point = Vector3.Scale(normal, halfSize) + along * columns[column] + across * rows[row];
                    Vector3 inner = Vector3.Min(Vector3.Max(point, -inset), inset);
                    Vector3 surfaceNormal = (point - inner).normalized;
                    vertices.Add(inner + surfaceNormal * bevel);
                    normals.Add(surfaceNormal);
                    uv.Add(new Vector2(columns[column] / (2f * halfWidth) + 0.5f, rows[row] / (2f * halfHeight) + 0.5f));
                    if (row == 0 || column == 0)
                        continue;
                    int corner = start + row * 4 + column;
                    triangles.Add(corner - 5);
                    triangles.Add(corner - 4);
                    triangles.Add(corner);
                    triangles.Add(corner - 5);
                    triangles.Add(corner);
                    triangles.Add(corner - 1);
                }
            }

            var mesh = new Mesh { name = "Rounded furniture part" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            roundedBoxes.Add((size, radius), mesh);
            return mesh;

            static Vector3 Abs(Vector3 vector) => new Vector3(Mathf.Abs(vector.x), Mathf.Abs(vector.y), Mathf.Abs(vector.z));
        }

        internal void Release()
        {
            Object.Destroy(Wood);
            Object.Destroy(Planks);
            foreach (Mesh mesh in roundedBoxes.Values)
                Object.Destroy(mesh);
        }

        private static Texture2D CreateOakTexture(bool planks)
        {
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGB24, true)
            {
                name = planks ? "Oak planks" : "Oak veneer",
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size * 2f * Mathf.PI;
                float v = y / (float)size * 2f * Mathf.PI;
                float wave = v + 0.073f * Mathf.Sin(u + 4f * v) + 0.022f * Mathf.Sin(3f * u + 7f * v);
                float grain = 3f * Mathf.Sin(34f * wave) + 4f * Mathf.Sin(59f * wave + u) + 9f * Mathf.Sin(12f * wave + 2f * u);
                float shade = 223f + grain;
                if (planks)
                {
                    int plank = y / 32;
                    int joint = (x + plank * 73) % 128;
                    shade += (plank * 19) % 23 - 11;
                    if (y % 32 < 1 || joint < 1)
                        shade *= 0.70f;
                    else if (y % 32 == 1 || joint == 1)
                        shade *= 0.91f;
                }
                byte tone = (byte)Mathf.Clamp(shade, 0f, 255f);
                pixels[y * size + x] = new Color32(tone, tone, tone, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }
}
