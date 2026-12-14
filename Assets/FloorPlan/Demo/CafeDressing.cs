using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace FloorPlanVR
{
    internal static class CafeDressing
    {
        internal static void Add(Transform interior, Transform ceiling, Transform furniture, IReadOnlyList<EditableWall> walls, float ceilingY)
        {
            var longCounters = furniture.GetComponentsInChildren<BoxCollider>()
                .Where(item => item.enabled && item.gameObject.name == nameof(DemoFurniture.Kind.Counter) && item.bounds.size.x > 3f)
                .Select(item => item.bounds).OrderByDescending(counter => counter.center.z).ToArray();
            if (longCounters.Length == 0)
                return;

            Bounds back = longCounters[0];
            var details = new GameObject("Cafe details").transform;
            details.SetParent(interior, false);
            Vector3 machine = new Vector3(back.center.x - 0.56f, back.max.y, back.center.z);
            Box("Espresso machine", machine + Vector3.up * 0.20f, new Vector3(0.74f, 0.40f, 0.39f), DemoFinishes.Charcoal);
            Box("Steel panel", machine + new Vector3(0f, 0.245f, -0.199f), new Vector3(0.68f, 0.225f, 0.013f),
                new Color(0.55f, 0.52f, 0.46f), 0.43f);
            Box("Drip tray", machine + new Vector3(0f, 0.035f, -0.236f), new Vector3(0.63f, 0.043f, 0.15f), DemoFinishes.Bronze);
            for (int i = -1; i <= 1; i++)
            {
                Box("Portafilter handle", machine + new Vector3(i * 0.19f, 0.164f, -0.267f), new Vector3(0.037f, 0.027f, 0.17f), DemoFinishes.Charcoal);
                Mug(machine + new Vector3(i * 0.16f, 0.40f, 0.034f));
            }
            Vector3 grinder = machine + new Vector3(0.64f, 0f, 0.03f);
            Box("Grinder base", grinder + Vector3.up * 0.14f, new Vector3(0.20f, 0.28f, 0.25f), DemoFinishes.Charcoal);
            Round("Bean hopper", grinder + Vector3.up * 0.36f, new Vector3(0.19f, 0.16f, 0.19f), DemoFinishes.Bronze);

            Plant(new Vector3(back.max.x - 0.43f, back.max.y, back.center.z));
            if (longCounters.Length > 1)
            {
                Bounds bar = longCounters[1];
                Plant(new Vector3(bar.min.x + 0.43f, bar.max.y, bar.center.z));
                for (int i = -1; i <= 1; i++)
                {
                    float x = bar.center.x + i * bar.size.x * 0.29f;
                    AddPendant(ceiling, new Vector3(x, ceilingY, bar.center.z));
                }
            }

            var surfaces = walls.Select(wall => (wall.transform, bounds: wall.GetComponent<Renderer>().bounds)).ToArray();
            var menuWall = surfaces.Where(wall => wall.bounds.min.z > back.center.z && wall.bounds.size.x > 1.8f && wall.bounds.size.z < 0.55f &&
                    wall.bounds.min.x < back.center.x && back.center.x < wall.bounds.max.x)
                .OrderBy(wall => wall.bounds.min.z).FirstOrDefault();
            if (menuWall.transform != null)
            {
                Bounds wall = menuWall.bounds;
                float accentWidth = Mathf.Min(2.72f, wall.size.x - 0.06f);
                float signX = Mathf.Clamp(back.center.x, wall.min.x + accentWidth / 2f, wall.max.x - accentWidth / 2f);
                var sign = new Vector3(signX, Mathf.Min(ceilingY - 0.43f, back.max.y + 1.22f), wall.min.z - 0.068f);
                var menu = new GameObject("Cafe menu").transform;
                menu.position = sign;
                var accent = new Vector3(signX, wall.center.y, wall.min.z - 0.013f);
                Surface("Walnut accent backing", menu, accent, new Vector3(accentWidth, wall.size.y - 0.007f, 0.028f), DemoFinishes.Charcoal);
                int slats = Mathf.RoundToInt(accentWidth / 0.075f);
                float spacing = accentWidth / slats;
                for (int i = 0; i < slats; i++)
                {
                    var center = accent + new Vector3(spacing * (i + 0.5f - slats * 0.5f), 0f, -0.024f);
                    var walnut = Color.Lerp(new Color(0.38f, 0.25f, 0.15f), new Color(0.53f, 0.35f, 0.20f), (i * 7 % 11) / 10f);
                    Surface("Walnut slat", menu, center, new Vector3(spacing * 0.81f, wall.size.y - 0.012f, 0.027f), walnut);
                }
                Surface("Oak menu frame", menu, sign, new Vector3(1.64f, 0.65f, 0.045f), DemoFinishes.Oak);
                Surface("Painted menu board", menu, sign - Vector3.forward * 0.024f, new Vector3(1.55f, 0.56f, 0.016f), DemoFinishes.Green);
                Label("COFFEE BAR", menu, sign + new Vector3(0f, 0.085f, -0.039f), 0.13f, FontStyle.Bold);
                Label("ESPRESSO   /   FILTER   /   TEA", menu, sign + new Vector3(0f, -0.12f, -0.039f), 0.068f, FontStyle.Normal);
                menu.SetParent(menuWall.transform, true);
            }

            var galleryWall = surfaces.Where(wall => wall.bounds.max.x < back.min.x && wall.bounds.size.z > 4f)
                .OrderByDescending(wall => wall.bounds.size.z).FirstOrDefault();
            if (galleryWall.transform != null)
                AddArtwork(galleryWall.transform, galleryWall.bounds);

            void Mug(Vector3 position)
            {
                Round("Ceramic cup", position + Vector3.up * 0.040f, new Vector3(0.085f, 0.080f, 0.085f), DemoFinishes.Cream);
                Round("Cup opening", position + Vector3.up * 0.081f, new Vector3(0.065f, 0.006f, 0.065f), DemoFinishes.Bronze);
            }

            void Plant(Vector3 position)
            {
                Round("Ceramic planter", position + Vector3.up * 0.098f, new Vector3(0.21f, 0.196f, 0.21f),
                    new Color(0.68f, 0.40f, 0.25f));
                Round("Potting soil", position + Vector3.up * 0.197f, new Vector3(0.18f, 0.01f, 0.18f), DemoFinishes.Charcoal);
                for (int i = 0; i < 8; i++)
                {
                    Quaternion turn = Quaternion.Euler(0f, i * 137.5f, 0f);
                    float rise = 0.24f + 0.05f * (i % 3);
                    var leaf = Primitive("Plant leaf", PrimitiveType.Sphere, details,
                        position + turn * new Vector3(0.07f + 0.02f * (i % 2), rise, 0f), new Vector3(0.075f, 0.28f, 0.11f),
                        Color.Lerp(DemoFinishes.Green, new Color(0.45f, 0.53f, 0.24f), (i % 4) / 4f));
                    leaf.transform.rotation = turn * Quaternion.Euler(0f, 0f, -38f - i * 3f);
                }
            }

            void Box(string name, Vector3 position, Vector3 size, Color color, float gloss = 0.22f) =>
                Surface(name, details, position, size, color, gloss);

            void Round(string name, Vector3 position, Vector3 size, Color color) =>
                Primitive(name, PrimitiveType.Cylinder, details, position, size, color);

            void Label(string text, Transform parent, Vector3 position, float size, FontStyle style)
            {
                var label = new GameObject(text).AddComponent<TextMesh>();
                label.transform.SetParent(parent, false);
                label.transform.position = position;
                label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                label.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
                label.anchor = TextAnchor.MiddleCenter;
                label.alignment = TextAlignment.Center;
                label.fontSize = 128;
                label.characterSize = size * 0.08f;
                label.fontStyle = style;
                label.color = DemoFinishes.Cream;
                label.text = text;
            }
        }

        private static void AddArtwork(Transform wall, Bounds bounds)
        {
            var group = new GameObject("Cafe framed prints").transform;
            group.position = new Vector3(bounds.max.x, bounds.min.y + 1.64f, Mathf.Lerp(bounds.min.z, bounds.max.z, 0.59f));
            var colors = new[] { new Color(0.63f, 0.32f, 0.18f), DemoFinishes.Green, DemoFinishes.Bronze };
            for (int i = 0; i < colors.Length; i++)
            {
                Vector3 center = group.position + new Vector3(0.017f, 0f, (i - 1) * 0.69f);
                Surface("Matte oak frame", group, center, new Vector3(0.028f, 0.71f, 0.51f), DemoFinishes.Oak);
                Surface("Print paper", group, center + Vector3.right * 0.017f, new Vector3(0.009f, 0.655f, 0.455f), DemoFinishes.Cream);
                var shape = Primitive("Printed circle", PrimitiveType.Cylinder, group, center + new Vector3(0.023f, 0.09f, (i - 1) * 0.053f),
                    new Vector3(0.22f + 0.02f * i, 0.0015f, 0.22f + 0.02f * i), colors[i]);
                shape.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
                Surface("Printed line", group, center + new Vector3(0.023f, -0.11f, 0f), new Vector3(0.002f, 0.016f, 0.25f), DemoFinishes.Charcoal);
                Surface("Printed line", group, center + new Vector3(0.023f, -0.16f, 0.021f * (i - 1)), new Vector3(0.002f, 0.012f, 0.21f), colors[i]);
            }
            group.SetParent(wall, true);
        }

        private static void Surface(string name, Transform parent, Vector3 position, Vector3 size, Color color, float gloss = 0.22f) =>
            DemoFinishes.Paint(FloorPlanDemo.CreateBox(name, parent, position, size, false), color, gloss);

        private static void AddPendant(Transform ceiling, Vector3 position)
        {
            var stem = Primitive("Pendant stem", PrimitiveType.Cylinder, ceiling, position - Vector3.up * 0.18f,
                new Vector3(0.022f, 0.36f, 0.022f), DemoFinishes.Charcoal);
            var shade = Primitive("Bronze pendant", PrimitiveType.Sphere, ceiling, position - Vector3.up * 0.38f,
                new Vector3(0.38f, 0.20f, 0.38f), DemoFinishes.Bronze);
            var diffuser = Primitive("Pendant diffuser", PrimitiveType.Cylinder, ceiling, position - Vector3.up * 0.474f,
                new Vector3(0.232f, 0.018f, 0.232f), DemoFinishes.Cream);
            DemoFinishes.Paint(diffuser, DemoFinishes.Cream, emission: new Color(0.45f, 0.31f, 0.15f));
            stem.shadowCastingMode = shade.shadowCastingMode = diffuser.shadowCastingMode = ShadowCastingMode.Off;
            var light = new GameObject("Pendant spot").AddComponent<Light>();
            light.transform.SetParent(ceiling, false);
            light.transform.SetPositionAndRotation(position - Vector3.up * 0.49f, Quaternion.Euler(90f, 0f, 0f));
            light.type = LightType.Spot;
            light.color = new Color(1f, 0.79f, 0.55f);
            light.intensity = 0.44f;
            light.spotAngle = 89f;
            light.innerSpotAngle = 45f;
            light.range = 2.9f;
        }

        private static Renderer Primitive(string name, PrimitiveType kind, Transform parent, Vector3 position, Vector3 size, Color color)
        {
            var item = GameObject.CreatePrimitive(kind);
            item.name = name;
            item.transform.SetParent(parent, false);
            item.transform.position = position;
            if (kind == PrimitiveType.Cylinder)
                size.y *= 0.5f;
            item.transform.localScale = size;
            item.GetComponent<Collider>().enabled = false;
            var renderer = item.GetComponent<Renderer>();
            DemoFinishes.Paint(renderer, color, 0.26f);
            return renderer;
        }
    }
}
