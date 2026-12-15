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
            [InspectorName("카운터")] Counter,
            [InspectorName("소파")] Sofa
        }

        [SerializeField] internal Texture2D image;
        [SerializeField] internal Kind kind;
        [SerializeField] internal Rect area;
        [SerializeField] internal float height;
        [SerializeField] internal int quarterTurns;

        public static float DefaultHeight(Kind kind) => kind switch
        {
            Kind.Chair => 0.46f, // a round backless stool: it has no front, so it never needs turning
            Kind.Counter => 0.90f,
            Kind.Sofa => 0.80f,
            _ => 0.75f
        };

        // A round stool with a padded seat on a single column. It looks the same from every side.
        private void CreateStool(Transform parent, float width, float depth, float height, DemoFinishes finishes)
        {
            float diameter = Mathf.Min(width, depth) * 0.9f;
            var item = new GameObject(kind.ToString());
            item.transform.SetParent(parent, false);
            item.transform.localPosition = new Vector3(area.center.x * (width / area.width), 0f, area.center.y * (depth / area.height));
            var collider = item.AddComponent<BoxCollider>();
            collider.size = new Vector3(diameter, height, diameter);
            collider.center = Vector3.up * (height / 2f);

            float seat = Mathf.Min(0.06f, height * 0.14f);
            Disc("Padded seat", height - seat / 2f, diameter, seat, new Color(0.34f, 0.43f, 0.33f));
            Disc("Seat board", height - seat - 0.01f, diameter * 0.96f, 0.02f, DemoFinishes.Oak);
            float column = height - seat - 0.02f;
            Disc("Column", column / 2f, Mathf.Max(0.04f, diameter * 0.14f), column, DemoFinishes.Charcoal);
            Disc("Base", 0.01f, diameter * 0.72f, 0.02f, DemoFinishes.Charcoal);

            void Disc(string name, float centerHeight, float discDiameter, float thickness, Color color)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                part.name = name;
                part.transform.SetParent(item.transform, false);
                part.transform.localPosition = Vector3.up * centerHeight;
                part.transform.localScale = new Vector3(discDiameter, thickness / 2f, discDiameter);
                part.GetComponent<Collider>().enabled = false;
                DemoFinishes.Paint(part.GetComponent<Renderer>(), color, 0.2f, null, new Vector4(1f, 1f, 0f, 0f));
            }
        }

        internal void Create(Transform parent, float metersPerPixel, DemoFinishes finishes)
        {
            float width = area.width * metersPerPixel;
            float depth = area.height * metersPerPixel;
            // Plans drawn with taller chairs still get a stool of seat height.
            float height = kind == Kind.Chair && this.height > 0.6f ? DefaultHeight(Kind.Chair) : this.height;
            if (!(width > 0f && depth > 0f && height > 0f) || float.IsInfinity(height))
                return;
            if (kind == Kind.Chair)
            {
                CreateStool(parent, width, depth, height, finishes);
                return;
            }

            var item = new GameObject(kind.ToString());
            item.transform.SetParent(parent, false);
            item.transform.localPosition = new Vector3(area.center.x * metersPerPixel, 0f, area.center.y * metersPerPixel);
            item.transform.localRotation = Quaternion.Euler(0f, quarterTurns * 90f, 0f);
            if ((quarterTurns & 1) != 0)
                (width, depth) = (depth, width);
            var collider = item.AddComponent<BoxCollider>();
            collider.size = new Vector3(width, height, depth);
            collider.center = Vector3.up * (height / 2f);

            Color wood = DemoFinishes.Oak;
            Color frame = DemoFinishes.Charcoal;
            float top = Mathf.Min(height * 0.10f, 0.055f);
            if (kind == Kind.Sofa)
            {
                var fabric = new Color(0.36f, 0.43f, 0.50f);
                var cushion = new Color(0.45f, 0.53f, 0.60f);
                float arm = Mathf.Min(0.16f, width * 0.1f);
                float seatTop = 0.42f;
                Part("Sofa frame", new Vector3(0f, seatTop * 0.5f - 0.02f, 0f), new Vector3(width, seatTop - 0.04f, depth), fabric, 0.03f);
                Part("Seat cushion", new Vector3(0f, seatTop + 0.05f, depth * 0.08f), new Vector3(width - 2f * arm, 0.12f, depth * 0.80f), cushion, 0.04f);
                float backHeight = height - seatTop;
                Part("Backrest", new Vector3(0f, seatTop + backHeight / 2f, -depth * 0.39f), new Vector3(width, backHeight, depth * 0.22f), fabric, 0.05f);
                for (int side = -1; side <= 1; side += 2)
                    Part("Armrest", new Vector3(side * (width / 2f - arm / 2f), seatTop + 0.12f, 0f), new Vector3(arm, 0.28f, depth), fabric, 0.04f);
                return;
            }
            if (kind == Kind.Counter)
            {
                float baseHeight = Mathf.Min(height * 0.09f, 0.075f);
                float cabinetHeight = height - top - baseHeight;
                float cabinetCenter = baseHeight + cabinetHeight / 2f;
                Part("Recessed plinth", Vector3.up * (baseHeight / 2f), new Vector3(width * 0.97f, baseHeight, depth * 0.83f), frame);
                Part("Cabinet", Vector3.up * cabinetCenter, new Vector3(width * 0.98f, cabinetHeight, depth * 0.92f), DemoFinishes.Green);
                Part("Oak worktop", Vector3.up * (height - top / 2f), new Vector3(width, top, depth), wood, 0.012f, true);
                int panels = Mathf.Clamp(Mathf.RoundToInt(width / 0.50f), 1, 18);
                float panelWidth = width * 0.96f / panels;
                for (int i = 0; i < panels; i++)
                    Part("Raised front panel", new Vector3(panelWidth * (i + 0.5f - panels * 0.5f), cabinetCenter, -depth * 0.462f),
                        new Vector3(panelWidth * 0.97f, cabinetHeight * 0.96f, depth * 0.047f), DemoFinishes.Green, 0.006f);
                return;
            }

            float surface = kind == Kind.Chair ? height * 0.54f : height;
            Part("Rounded oak top", Vector3.up * (surface - top / 2f), new Vector3(width, top, depth), wood, 0.017f, true);
            float leg = Mathf.Min(0.042f, Mathf.Min(width, depth) * 0.16f);
            float legHeight = surface - top;
            for (int x = -1; x <= 1; x += 2)
            for (int z = -1; z <= 1; z += 2)
                Part("Leg", new Vector3(x * (width / 2f - leg), legHeight / 2f, z * (depth / 2f - leg)),
                    new Vector3(leg, legHeight, leg), frame, 0.004f);

            if (kind == Kind.Chair)
            {
                float cushion = Mathf.Min(0.026f, height * 0.035f);
                Part("Sage seat pad", Vector3.up * (surface + cushion / 2f),
                    new Vector3(width * 0.89f, cushion, depth * 0.86f), new Color(0.34f, 0.43f, 0.33f), 0.012f);
                float backDepth = Mathf.Min(0.037f, depth * 0.15f);
                float backHeight = (height - surface) * 0.60f;
                float backZ = (backDepth - depth) / 2f;
                Part("Oak backrest", new Vector3(0f, height - backHeight / 2f, backZ),
                    new Vector3(width * 0.93f, backHeight, backDepth), wood, 0.013f, true);
                float supportHeight = height - surface - backHeight * 0.8f;
                for (int side = -1; side <= 1; side += 2)
                    Part("Backrest support", new Vector3(side * width * 0.32f, surface + supportHeight / 2f, backZ),
                        new Vector3(leg, supportHeight, leg), frame, 0.004f);
            }

            void Part(string name, Vector3 position, Vector3 size, Color color, float bevel = 0f, bool oak = false)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.name = name;
                part.transform.SetParent(item.transform, false);
                part.transform.localPosition = position;
                part.GetComponent<BoxCollider>().enabled = false;
                if (bevel > 0f)
                    part.GetComponent<MeshFilter>().sharedMesh = finishes.RoundedBox(size, bevel);
                else
                    part.transform.localScale = size;
                DemoFinishes.Paint(part.GetComponent<Renderer>(), color, oak ? 0.29f : 0.18f,
                    oak ? finishes.Wood : null, new Vector4(Mathf.Max(0.5f, size.x / 0.9f), 1f, 0f, 0f));
            }
        }
    }
}
