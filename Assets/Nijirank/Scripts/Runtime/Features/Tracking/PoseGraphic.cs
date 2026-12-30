using Nijirank.Tracking;
using UnityEngine;
using UnityEngine.UI;
using F = Nijirank.Tracking.FaceChannel;

namespace Nijirank.Features.Tracking
{
    // A local diagnostic mesh. Its landmarks are driven by expression weights,
    // not the sender's raw vertex positions.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PoseGraphic : MaskableGraphic
    {
        // Height, half width, front and back of each transverse section.
        static readonly Vector4[] Profile =
        {
            new(150, 1, -8, -10), new(144, 36, 29, -48), new(130, 64, 59, -78),
            new(109, 84, 80, -100), new(83, 96, 93, -114), new(56, 102, 100, -120),
            new(32, 104, 102, -122), new(15, 103, 96, -121), new(-5, 102, 94, -117),
            new(-23, 101, 98, -108), new(-40, 96, 98, -92), new(-57, 91, 100, -71),
            new(-72, 87, 102, -50), new(-88, 82, 98, -25), new(-105, 75, 90, -2),
            new(-122, 58, 90, 26), new(-137, 38, 88, 48), new(-146, 19, 82, 62),
            new(-149, 1, 74, 72)
        };
        const int Sides = 28;
        readonly Vector2[] nodes = new Vector2[Profile.Length * Sides];
        readonly bool[] visible = new bool[(Profile.Length - 1) * Sides];

        static readonly Color Ink = new Color32(91, 205, 222, 255);
        static readonly Color Light = new Color32(151, 244, 248, 255);
        static readonly Color Warm = new Color32(250, 189, 112, 255);
        static readonly Color Shade = new Color32(9, 34, 41, 255);

        FaceFrame sample;
        Quaternion rotation;
        Vector2 origin;
        float scale, jaw, slide;
        VertexHelper mesh;

        public void Present(FaceFrame frame)
        {
            sample = frame;
            SetVerticesDirty();
        }

        float Weight(F key) => sample != null && sample.Tracked ? sample[key] : 0;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var area = rectTransform.rect;
            scale = Mathf.Min(area.width / 348, area.height / 368);
            if (scale <= 0) return;
            mesh = vh;
            origin = area.center;
            rotation = sample != null && sample.Tracked ? sample.Rotation : Quaternion.identity;
            jaw = Weight(F.JawOpen);
            slide = 9 * (Weight(F.JawLeft) - Weight(F.JawRight));

            Head();
            if ((rotation * Vector3.back).z < -.14f)
            {
                Eye(-1);
                Eye(1);
                Nose();
                Mouth();
            }
            mesh = null;
        }

        Vector2 Project(float x, float y, float depth)
        {
            var p = rotation * new Vector3(x, y, -depth);
            return origin + new Vector2(p.x, p.y) * (scale * 1150 / (1150 + p.z));
        }

        void Head()
        {
            for (int i = 0; i < Sides; i++)
            {
                float a = 2 * Mathf.PI * i / Sides, u = Mathf.Sin(a), v = Mathf.Cos(a);
                for (int r = 0; r < Profile.Length; r++)
                {
                    var row = Profile[r];
                    float lower = Mathf.Clamp01((-row.x - 50) / 60);
                    float cheek = Mathf.Clamp01(1 - Mathf.Abs(row.x + 29) / 44);
                    float nose = Mathf.Max(0, 1 - Mathf.Abs(row.x + 31) / 64);
                    float z = Mathf.Lerp(row.w, row.z, (1 + v) * .5f);
                    if (v > 0)
                    {
                        z += (12 + 5 * cheek) * u * u * v;
                        if (i == 0) z += 26 * nose;
                        z += 6 * lower * Weight(F.JawForward);
                    }
                    float x = u * (row.y + cheek * 5 * Weight(F.CheekPuff)) + lower * slide;
                    float y = row.x - 20 * lower * jaw + u * u * (lower * 17 - 5 * cheek);
                    nodes[r * Sides + i] = Project(x, y, z);
                }
            }

            // Face orientation in screen space determines both visibility and the
            // moving silhouette. Each shared edge is emitted only once.
            for (int i = 0; i < visible.Length; i++)
            {
                int j = Next(i);
                var h = nodes[j] - nodes[i];
                var v = nodes[i + Sides] - nodes[i];
                visible[i] = h.x * v.y < h.y * v.x;
            }
            for (int i = 0; i < visible.Length; i++)
            {
                if (!visible[i]) continue;
                int r = i / Sides, col = i % Sides, j = Next(i);
                int prev = col == 0 ? i + Sides - 1 : i - 1;
                var a = nodes[i]; var b = nodes[j];
                var c = nodes[i + Sides]; var d = nodes[j + Sides];
                float tint = .055f + .065f * Mathf.InverseLerp(-110, 90, Profile[r].x);
                bool flip = ((r + col) & 1) != 0;
                if (flip) (a, b, c, d) = (b, a, d, c);
                Triangle(a, b, c, Alpha(Ink, tint));
                Triangle(b, c, d, Alpha(Ink, tint + .04f));
                bool features = r >= 5 && r <= 13 && (col < 3 || col >= Sides - 3);
                Line(b, c, Ink, .83f, features ? .095f : .22f);
                Line(a, b, Ink, .93f, features ? .17f : .40f);
                Line(nodes[i], nodes[i + Sides], Ink, .96f, features ? .19f : .44f);
                if (!visible[prev]) Edge(nodes[i], nodes[i + Sides]);
                if (!visible[j]) Edge(nodes[j], nodes[j + Sides]);
                if (r == 0 || !visible[i - Sides]) Edge(a, b);
                if (r == Profile.Length - 2 || !visible[i + Sides]) Edge(c, d);
                if (r % 3 == 0 && col % 2 == 0 && !features) Point(nodes[i], 1.45f, Ink, .85f);
            }
        }

        static int Next(int i) => i % Sides == Sides - 1 ? i - Sides + 1 : i + 1;

        void Edge(Vector2 a, Vector2 b)
        {
            Line(a, b, Ink, 3.4f, .23f);
            Line(a, b, Ink, 1.35f, .96f);
        }

        void Eye(int side)
        {
            bool left = side > 0;
            float strength = Mathf.Clamp01(-(rotation * new Vector3(.52f * side, 0, -1)).z * 3);
            if (strength <= 0) return;
            float open = (1 - Weight(left ? F.EyeBlinkLeft : F.EyeBlinkRight)) *
                (1 + .48f * Weight(left ? F.EyeWideLeft : F.EyeWideRight)
                    - .55f * Weight(left ? F.EyeSquintLeft : F.EyeSquintRight));
            float inner = 10 * Weight(F.BrowInnerUp) - 7 * Weight(left ? F.BrowDownLeft : F.BrowDownRight);
            float outer = 12 * Weight(left ? F.BrowOuterUpLeft : F.BrowOuterUpRight);
            Vector2 up = default, down = default, brow = default;
            for (int i = 0; i <= 16; i++)
            {
                float t = i / 16f, arc = 4 * t * (1 - t), x = 20 + 45 * t;
                float y = 5 + 3 * t - 2 * arc;
                float z = 98 - .0028f * x * x;
                var a = Project(side * x, y + 9 * open * arc, z);
                var b = Project(side * x, y - 4 * open * arc, z);
                var c = Project(side * (16 + 56 * t), 28 + 5 * t + 7 * arc + Mathf.Lerp(inner, outer, t), z + 5);
                if (i > 0)
                {
                    Quad(up, a, b, down, Alpha(Shade, strength));
                    Line(up, a, Light, 1.62f, strength);
                    Line(down, b, Ink, 1.1f, .84f * strength);
                    Line(brow, c, Ink, 1.1f + 1.3f * arc, strength);
                }
                if (i == 0 || i == 16) Point(a, 1.9f, Light, strength);
                if (i == 10) Point(c, 2.1f, Light, strength);
                up = a; down = b; brow = c;
            }
            if (open < .09f) return;
            float outwards = Weight(left ? F.EyeLookOutLeft : F.EyeLookOutRight) -
                Weight(left ? F.EyeLookInLeft : F.EyeLookInRight);
            float upwards = Weight(left ? F.EyeLookUpLeft : F.EyeLookUpRight) -
                Weight(left ? F.EyeLookDownLeft : F.EyeLookDownRight);
            var center = Project(side * (42 + 10 * outwards), 7 + 3 * upwards * open, 94);
            float radius = 5 * Mathf.Min(1, open);
            Point(center, radius, Ink, strength);
            Point(center, radius * .53f, Shade, strength);
        }

        void Nose()
        {
            var tip = Project(0, -35, 129);
            var basePoint = Project(0, -48, 106);
            for (int side = -1; side <= 1; side += 2)
            {
                var bridge = Project(side * 6, 10, 108);
                var ridge = Project(side * 9, -30, 120);
                var wing = Project(side * 18, -41 + 4 * Weight(side > 0 ? F.NoseSneerLeft : F.NoseSneerRight), 107);
                var lower = Project(side * 9, -43, 116);
                Line(bridge, ridge, Ink, 1.2f, .64f);
                Line(ridge, wing, Ink, 1, .74f);
                Line(ridge, tip, Ink, .9f, .75f);
                Line(wing, lower, Light, 1.25f, .94f);
                Line(lower, basePoint, Ink, 1.25f, .95f);
                Line(lower, tip, Ink, 1, .72f);
                Point(wing, 1.75f, Ink, 1);
            }
            Point(tip, 2.65f, Warm, 1);
        }

        void Mouth()
        {
            float tongue = Weight(F.TongueOut);
            float gap = Mathf.Max(20 * tongue, 26 * jaw * (1 - Weight(F.MouthClose)) + 8 * Weight(F.MouthFunnel));
            float pucker = Weight(F.MouthPucker);
            float width = 34 - 13 * pucker - 8 * Weight(F.MouthFunnel);
            float center = slide * .55f + 8 * (Weight(F.MouthLeft) - Weight(F.MouthRight));
            Vector2 up = default, down = default, lip = default, bottom = default;
            for (int i = 0; i <= 24; i++)
            {
                float t = i / 12f - 1, arc = 1 - t * t;
                bool left = t > 0;
                float smile = Weight(left ? F.MouthSmileLeft : F.MouthSmileRight);
                float frown = Weight(left ? F.MouthFrownLeft : F.MouthFrownRight);
                float stretch = Weight(left ? F.MouthStretchLeft : F.MouthStretchRight);
                float x = center + t * (width + 6 * smile + 6 * stretch);
                float y = -74 + t * t * (1 + 10 * smile - 7 * frown) - 5 * jaw;
                float z = 105 - 9 * t * t + 10 * pucker;
                float high = y + arc * (.25f * gap + 5 * Weight(left ? F.MouthUpperUpLeft : F.MouthUpperUpRight));
                float low = y - arc * (.75f * gap + 5 * Weight(left ? F.MouthLowerDownLeft : F.MouthLowerDownRight));
                var a = Project(x, high, z);
                var b = Project(x, low, z);
                var c = Project(x, high + arc * (5 + 4 * Mathf.Sin(Mathf.Abs(t) * 5)), z);
                var d = Project(x, low - arc * 7, z);
                if (i > 0)
                {
                    Quad(up, a, b, down, Shade);
                    Line(up, a, Light, 1.25f, 1);
                    Line(down, b, Ink, 1.05f, .92f);
                    Line(lip, c, Ink, .98f, .74f);
                    Line(bottom, d, Ink, 1.12f, .86f);
                }
                if (i == 0 || i == 24) Point(a, 2.35f, Warm, 1);
                up = a; down = b; lip = c; bottom = d;
            }
            if (tongue > .05f)
            {
                var last = Project(center - 12, -80 - .44f * gap, 106);
                for (int i = 1; i <= 16; i++)
                {
                    float t = i * Mathf.PI / 16;
                    var p = Project(center - Mathf.Cos(t) * 12, -80 - .44f * gap - 14 * tongue * Mathf.Sin(t), 105 + 14 * tongue);
                    Line(last, p, Warm, 1.6f, tongue);
                    last = p;
                }
            }
        }

        static Color Alpha(Color c, float opacity) { c.a = opacity; return c; }

        void Triangle(Vector2 a, Vector2 b, Vector2 c, Color tint)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
        }

        void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        // Feather both edges without a custom shader or material.
        void Line(Vector2 a, Vector2 b, Color tint, float width, float opacity)
        {
            Vector2 v = b - a;
            var n = new Vector2(-v.y, v.x).normalized * (width * scale);
            int i = mesh.currentVertCount;
            var clear = Alpha(tint, 0);
            tint.a = opacity;
            mesh.AddVert(a - n, clear, Vector2.zero);
            mesh.AddVert(b - n, clear, Vector2.zero);
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(a + n, clear, Vector2.zero);
            mesh.AddVert(b + n, clear, Vector2.zero);
            for (int j = i; j < i + 4; j++) mesh.AddTriangle(j, j + 1, j + 2);
        }

        void Point(Vector2 p, float radius, Color tint, float opacity)
        {
            int first = mesh.currentVertCount;
            tint.a = opacity;
            mesh.AddVert(p, tint, Vector2.zero);
            for (int i = 0; i <= 12; i++)
            {
                float a = i * (Mathf.PI / 6);
                mesh.AddVert(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (radius * scale), tint, Vector2.zero);
                if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
            }
        }
    }
}
