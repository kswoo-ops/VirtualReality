using System;
using UnityEngine;

namespace FloorPlanVR
{
    [Serializable]
    public sealed class DemoFurniture
    {
        public enum Kind
        {
            [InspectorName("테이블")] Table,
            [InspectorName("의자")] Chair,
            [InspectorName("카운터")] Counter
        }

        [SerializeField] internal Texture2D image;
        [SerializeField] internal Kind kind;
        [SerializeField] internal Rect area;
        [SerializeField] internal float height;

        private static Material furnitureMaterial;

        public static float DefaultHeight(Kind kind) => kind switch
        {
            Kind.Chair => 0.85f,
            Kind.Counter => 0.90f,
            _ => 0.75f
        };

        private static Material GetFurnitureMaterial()
        {
            if (furnitureMaterial != null)
                return furnitureMaterial;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit");

            if (shader != null)
                furnitureMaterial = new Material(shader);

            return furnitureMaterial;
        }

        internal void Create(Transform parent, float metersPerPixel)
        {
            float width = area.width * metersPerPixel;
            float depth = area.height * metersPerPixel;
            if (!(width > 0f && depth > 0f && height > 0f) || float.IsInfinity(height))
                return;

            var item = new GameObject(kind.ToString());
            item.transform.SetParent(parent, false);
            item.transform.localPosition = new Vector3(area.center.x * metersPerPixel, 0f, area.center.y * metersPerPixel);
            var collider = item.AddComponent<BoxCollider>();
            collider.size = new Vector3(width, height, depth);
            collider.center = Vector3.up * (height / 2f);

            var wood = new Color(0.58f, 0.35f, 0.21f);
            var frame = new Color(0.19f, 0.20f, 0.21f);
            float top = Mathf.Min(height * 0.12f, 0.06f);
            if (kind == Kind.Counter)
            {
                Part("Cabinet", Vector3.up * ((height - top) / 2f), new Vector3(width * 0.94f, height - top, depth * 0.94f), frame);
                Part("Top", Vector3.up * (height - top / 2f), new Vector3(width, top, depth), wood);
                return;
            }

            float surface = kind == Kind.Chair ? height * 0.54f : height;
            Part("Top", Vector3.up * (surface - top / 2f), new Vector3(width, top, depth), wood);
            float leg = Mathf.Min(0.055f, Mathf.Min(width, depth) * 0.18f);
            float legHeight = surface - top;
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    Part("Leg", new Vector3(x * (width / 2f - leg), legHeight / 2f, z * (depth / 2f - leg)),
                        new Vector3(leg, legHeight, leg), frame);

            if (kind == Kind.Chair)
            {
                float back = Mathf.Min(top, depth * 0.15f);
                Part("Back", new Vector3(0f, (surface + height) / 2f, (back - depth) / 2f),
                    new Vector3(width, height - surface, back), wood);
            }

            void Part(string name, Vector3 position, Vector3 size, Color color)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.name = name;
                part.transform.SetParent(item.transform, false);
                part.transform.localPosition = position;
                part.transform.localScale = size;
                part.GetComponent<BoxCollider>().enabled = false;

                var renderer = part.GetComponent<Renderer>();
                if (renderer != null)
                {
                    Material mat = GetFurnitureMaterial();
                    if (mat != null)
                        renderer.sharedMaterial = mat;
                    FloorPlanDemo.Tint(renderer, color);
                }
            }
        }
    }
}