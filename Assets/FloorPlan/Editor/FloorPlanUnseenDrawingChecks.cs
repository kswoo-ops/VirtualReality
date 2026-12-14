using System;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    internal static class FloorPlanUnseenDrawingChecks
    {
        internal static void Run()
        {
            CheckFaintJpegWithTwoDoors();
            CheckOutlinedRoom();
            CheckDoorSymbolRequired();
        }

        private static void CheckDoorSymbolRequired()
        {
            const float scale = 0.02f;
            var image = new Drawing(810, 320, 255, 30);
            image.Fill(50, 75, 100, 10);
            image.Fill(195, 75, 105, 10);
            image.Fill(305, 75, 70, 10);
            image.Fill(370, 90, 10, 175);
            image.Fill(420, 75, 100, 10);
            image.Fill(650, 75, 100, 10);
            image.DrawDoorSwing(new Vector2(149.5f, 79.5f), 45f);
            var completed = image.DetectLayout(scale);
            WallSegment door = completed.Single(wall => wall.Openings.Count > 0);
            Require(completed.Count == 5 && Mathf.Abs(door.Openings.Single().Width - 0.9f) < 0.001f &&
                completed.Any(wall => Mathf.Abs(wall.Start.x - 304.5f * scale) < 0.001f) &&
                completed.Any(wall => Mathf.Abs(wall.Start.y - 89.5f * scale) < 0.001f),
                "Only the marked doorway should be installed. Unmarked openings and missing wall ink must keep their geometry.");
            Debug.Log("SOURCE DOOR EVIDENCE PASSED (only the marked door is installed, unmarked gaps retained)");
        }

        private static void CheckFaintJpegWithTwoDoors()
        {
            var image = new Drawing(640, 460, paper: 240, ink: 178);
            const float scale = 0.02f;
            image.Fill(70, 76, 140, 12);
            image.Fill(254, 76, 25, 12);
            image.Fill(327, 76, 228, 12);
            image.Fill(70, 360, 485, 12);
            image.Fill(70, 76, 12, 296);
            image.Fill(543, 76, 12, 296);
            image.Fill(330, 232, 10, 140);
            image.Fill(330, 232, 225, 12);
            image.Fill(110, 53, 385, 1);
            image.Fill(110, 49, 1, 9);
            image.Fill(495, 49, 1, 9);
            image.Outline(124, 132, 84, 48);
            image.Outline(408, 279, 75, 41);

            image.Check(jpeg: true, scale, expectedCount: 8, walls =>
            {
                Require(walls.Any(wall => Math.Abs(wall.Start.y - 81.5f * scale) < 0.04f &&
                    Math.Abs(wall.Length - 0.50f) < 0.05f), "The 0.50 m wall between both doors was missed.");
                AssertOccupancy(walls, scale, true, new Vector2(266, 81), new Vector2(335, 305), new Vector2(460, 238));
                AssertOccupancy(walls, scale, false, new Vector2(230, 81), new Vector2(302, 81), new Vector2(160, 53), new Vector2(155, 132));
            });
            Debug.Log("UNSEEN JPEG PASSED (8 walls, 2 openings, 0.50 m pier, annotations ignored)");
        }

        private static void CheckOutlinedRoom()
        {
            var image = new Drawing(700, 510, paper: 250, ink: 38);
            const float scale = 0.018f;
            // The inner and outer strokes meet at corners, with different lengths along the same wall.
            image.Outline(90, 90, 500, 306);
            image.Outline(102, 102, 476, 282);
            image.Fill(240, 90, 59, 13, erase: true);
            image.Fill(239, 90, 1, 13);
            image.Fill(299, 90, 1, 13);
            image.Fill(110, 64, 471, 1);
            image.Fill(114, 69, 460, 1);
            image.Outline(139, 156, 72, 39);
            image.Check(jpeg: false, scale, expectedCount: 5, walls =>
            {
                Require(walls.All(wall => Math.Abs(wall.Thickness - 0.234f) < 0.001f),
                    "Outlined walls must use both edges to recover their thickness.");
                AssertOccupancy(walls, scale, true, new Vector2(95, 190), new Vector2(585, 191), new Vector2(305, 389), new Vector2(159, 96));
                AssertOccupancy(walls, scale, false, new Vector2(265, 96), new Vector2(171, 156), new Vector2(260, 64));
            });
            Debug.Log("UNSEEN OUTLINED PNG PASSED (5 walls, connected corners, clear doorway, furniture ignored)");
        }

        private static void AssertOccupancy(System.Collections.Generic.IReadOnlyList<EditableWall> walls,
            float scale, bool solid, params Vector2[] pixels)
        {
            var colliders = walls.Select(wall => wall.GetComponent<BoxCollider>().bounds).ToArray();
            foreach (Vector2 point in pixels)
            {
                var position = new Vector3(point.x * scale, 1f, point.y * scale);
                Require(colliders.Any(bounds => bounds.Contains(position)) == solid, $"Unexpected wall occupancy at {point}.");
            }
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition)
                throw new InvalidOperationException(failure);
        }

        private sealed class Drawing
        {
            private readonly int width;
            private readonly int height;
            private readonly Color32 paper;
            private readonly Color32 ink;
            private readonly Color32[] pixels;

            internal Drawing(int width, int height, byte paper, byte ink)
            {
                this.width = width;
                this.height = height;
                this.paper = new Color32(paper, paper, paper, 255);
                this.ink = new Color32(ink, ink, ink, 255);
                pixels = new Color32[width * height];
                Array.Fill(pixels, this.paper);
            }

            internal void Fill(int x, int y, int length, int rows, bool erase = false)
            {
                Color32 color = erase ? paper : ink;
                for (int row = y; row < y + rows; row++)
                    Array.Fill(pixels, color, row * width + x, length);
            }

            internal void Outline(int x, int y, int length, int rows)
            {
                Fill(x, y, length, 1);
                Fill(x, y + rows - 1, length, 1);
                Fill(x, y, 1, rows);
                Fill(x + length - 1, y, 1, rows);
            }

            internal System.Collections.Generic.List<WallSegment> DetectLayout(float scale)
            {
                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    texture.SetPixels32(pixels);
                    texture.Apply();
                    return FloorPlanGenerator.DetectWallsForLayout(texture, scale);
                }
                finally { UnityEngine.Object.DestroyImmediate(texture); }
            }

            internal void DrawDoorSwing(Vector2 hinge, float radius)
            {
                for (int step = 0; step <= Mathf.CeilToInt(radius); step++)
                    Fill(Mathf.RoundToInt(hinge.x), Mathf.RoundToInt(hinge.y + step), 1, 1);
                for (float degrees = 0f; degrees <= 90f; degrees += 0.5f)
                {
                    float radians = degrees * Mathf.Deg2Rad;
                    Vector2 point = hinge + radius * new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                    Fill(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), 1, 1);
                }
            }

            internal void Check(bool jpeg, float scale, int expectedCount,
                Action<System.Collections.Generic.IReadOnlyList<EditableWall>> inspectWalls)
            {
                var root = new GameObject("Unseen Floor Plan Check") { hideFlags = HideFlags.HideAndDontSave };
                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    texture.SetPixels32(pixels);
                    texture.Apply();
                    byte[] input = jpeg ? texture.EncodeToJPG(60) : texture.EncodeToPNG();
                    var walls = root.AddComponent<FloorPlanGenerator>().Generate(input, new Vector2(70f, 60f),
                        new Vector2(570f, 60f), 500f * scale, 2.8f);
                    Require(walls.Count == expectedCount, $"Expected {expectedCount} walls in the unseen {(jpeg ? "JPEG" : "PNG")}, found {walls.Count}.");
                    Physics.SyncTransforms();
                    inspectWalls(walls);

                    var automatic = root.GetComponent<FloorPlanGenerator>().GenerateAutomatically(input, out float estimate);
                    int doors = automatic.Sum(wall => wall.Openings.Count);
                    Require(automatic.Count == expectedCount && doors == 0 && estimate > 0f,
                        "Automatic preview must preserve unmarked gaps without installing a door based on width alone.");
                    Debug.Log($"AUTOMATIC {(jpeg ? "JPEG" : "PNG")} PASSED ({automatic.Count} editable walls, {doors} doorways, estimated {estimate:0.0000} m/px)");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }
    }
}
