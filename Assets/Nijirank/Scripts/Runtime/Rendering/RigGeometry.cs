using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Nijirank.Rendering
{
    public sealed class RigPart
    {
        public uint Id;
        public Vector3[] Vertices;
        public Vector2[] UV;
        public int[] Triangles;
        public float Z;
        public Color Tint;
        public bool Visible;
        public JObject Source;
    }

    /// <summary>Evaluates INP geometry in file coordinates (+Y down). UVs and draw order are untouched.</summary>
    public sealed class RigGeometry
    {
        // Additive channels precede the multiplicative channels.
        enum Key { Deform, X, Y, Z, RollX, RollY, RollZ, Sort, Length,
            ScaleX, ScaleY, Red, Green, Blue, Alpha, Gravity, Frequency, AngleDamping, LengthDamping, OutX, OutY }

        static Key ReadKey(string key) => key switch
        {
            "deform" => Key.Deform, "zSort" => Key.Sort,
            "transform.t.x" => Key.X, "transform.t.y" => Key.Y, "transform.t.z" => Key.Z,
            "transform.r.x" => Key.RollX, "transform.r.y" => Key.RollY, "transform.r.z" => Key.RollZ,
            "transform.s.x" => Key.ScaleX, "transform.s.y" => Key.ScaleY,
            "opacity" => Key.Alpha, "tint.r" => Key.Red, "tint.g" => Key.Green, "tint.b" => Key.Blue,
            "gravity" => Key.Gravity, "frequency" => Key.Frequency, "length" => Key.Length,
            "angleDamping" => Key.AngleDamping, "lengthDamping" => Key.LengthDamping,
            "outputScale.x" => Key.OutX, "outputScale.y" => Key.OutY,
            _ => throw new NotSupportedException($"Unsupported INP binding '{key}'.")
        };

        static Vector2 Pair(JToken p) => new Vector2((float)p[0], (float)p[1]);

        sealed class Node
        {
            readonly Node parent, space;
            readonly float[] rest = new float[(int)Key.OutY + 1];
            readonly Vector3[] positions;
            public readonly RigPart Part;
            public readonly bool Enabled;
            public Matrix4x4 World;
            public float Sort;
            readonly float[] pose = new float[(int)Key.OutY + 1];
            public float this[Key key] => pose[(int)key];

            public Node(JObject n, Node parent, Node root)
            {
                this.parent = parent;
                space = (bool?)n["lockToRoot"] == true ? root : parent;
                Enabled = ((bool?)n["enabled"] ?? true) && (parent == null || parent.Enabled);
                var tr = n["transform"];
                for (int i = 0; i < 3; i++)
                {
                    rest[(int)Key.X + i] = (float)tr["trans"][i];
                    rest[(int)Key.RollX + i] = (float)tr["rot"][i];
                }
                rest[(int)Key.ScaleX] = (float)tr["scale"][0];
                rest[(int)Key.ScaleY] = (float)tr["scale"][1];
                rest[(int)Key.Sort] = (float?)n["zsort"] ?? 0;
                if ((string)n["type"] == "SimplePhysics")
                {
                    rest[(int)Key.Length] = (float)n["length"];
                    rest[(int)Key.Gravity] = (float)n["gravity"];
                    rest[(int)Key.Frequency] = (float)n["frequency"];
                    rest[(int)Key.AngleDamping] = (float)n["angle_damping"];
                    rest[(int)Key.LengthDamping] = (float)n["length_damping"];
                    rest[(int)Key.OutX] = (float)n["output_scale"][0];
                    rest[(int)Key.OutY] = (float)n["output_scale"][1];
                }
                if ((string)n["type"] != "Part") return;
                var mesh = n["mesh"];
                var verts = (JArray)mesh["verts"];
                var uv = (JArray)mesh["uvs"];
                var indices = (JArray)mesh["indices"];
                if (verts.Count % 2 != 0 || verts.Count != uv.Count || indices.Count % 3 != 0)
                    throw new InvalidDataException($"Invalid mesh dimensions for {n["name"]}.");
                int count = verts.Count / 2;
                positions = new Vector3[count];
                Part = new RigPart { Id = (uint)n["uuid"], Source = n, Vertices = new Vector3[count],
                    UV = new Vector2[count], Triangles = new int[indices.Count] };
                Vector2 origin = Pair(mesh["origin"]);
                for (int i = 0; i < count; i++)
                {
                    positions[i] = new Vector2((float)verts[i * 2], (float)verts[i * 2 + 1]) - origin;
                    Part.UV[i] = new Vector2((float)uv[i * 2], (float)uv[i * 2 + 1]);
                }
                for (int i = 0; i < indices.Count; i++)
                {
                    int idx = (int)indices[i];
                    if ((uint)idx >= (uint)count) throw new InvalidDataException($"Invalid vertex index in {n["name"]}.");
                    Part.Triangles[i] = idx;
                }
                rest[(int)Key.Red] = (float)n["tint"][0];
                rest[(int)Key.Green] = (float)n["tint"][1];
                rest[(int)Key.Blue] = (float)n["tint"][2];
                rest[(int)Key.Alpha] = (float)n["opacity"];
            }

            public void Reset()
            {
                Array.Copy(rest, pose, rest.Length);
                if (Part != null) Array.Copy(positions, Part.Vertices, positions.Length);
            }

            public void Bind(Key key, float value)
            {
                if ((int)key < (int)Key.ScaleX) pose[(int)key] += value;
                else pose[(int)key] *= value;
            }

            public void Transform()
            {
                var translation = new Vector3(this[Key.X], this[Key.Y], this[Key.Z]);
                var rotation = new Vector3(this[Key.RollX], this[Key.RollY], this[Key.RollZ]);
                var scale = new Vector3(this[Key.ScaleX], this[Key.ScaleY], 1);
                var local = Matrix4x4.TRS(translation, Quaternion.Euler(rotation * Mathf.Rad2Deg), scale);
                World = space == null ? local : space.World * local;
                Sort = this[Key.Sort] + (parent == null ? 0 : parent.Sort);
            }

            public void Bake()
            {
                if (Part == null) return;
                Part.Z = Sort;
                Part.Tint = new Color(Mathf.Clamp01(this[Key.Red]), Mathf.Clamp01(this[Key.Green]),
                    Mathf.Clamp01(this[Key.Blue]), Mathf.Clamp01(this[Key.Alpha]));
                Part.Visible = Enabled && Part.Tint.a > 0;
                var vertices = Part.Vertices;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = World.MultiplyPoint3x4(vertices[i]);
            }
        }

        // Compile the physical axis positions once. Axis points need not be evenly spaced.
        sealed class Axis
        {
            readonly float[] keys;
            public int Count => keys.Length;

            public Axis(JObject parameter, int axis)
            {
                var points = (JArray)parameter["axis_points"][axis];
                float lo = (float)parameter["min"][axis], hi = (float)parameter["max"][axis];
                keys = new float[points.Count];
                for (int i = 0; i < keys.Length; i++) keys[i] = Mathf.LerpUnclamped(lo, hi, (float)points[i]);
            }

            public int Locate(float value, out float t)
            {
                int i = 0;
                while (i + 2 < keys.Length && value >= keys[i + 1]) i++;
                t = keys.Length == 1 ? 0 : Mathf.InverseLerp(keys[i], keys[i + 1], value);
                return i;
            }
        }

        sealed class Binding
        {
            readonly Node target;
            readonly Key key;
            readonly bool nearest;
            readonly int stride;
            readonly float[] scalars;
            readonly Vector2[] offsets;

            public Binding(JObject b, Node node, int nx, int ny)
            {
                target = node;
                key = ReadKey((string)b["param_name"]);
                string mode = (string)b["interpolate_mode"];
                if (mode != "Nearest" && mode != "Linear")
                    throw new NotSupportedException($"Unsupported INP interpolation '{mode}'.");
                nearest = mode == "Nearest";
                stride = ny;
                if (key == Key.Deform)
                    offsets = new Vector2[checked(nx * ny * target.Part.Vertices.Length)];
                else scalars = new float[nx * ny];
                var grid = b["values"];
                for (int x = 0; x < nx; x++)
                for (int y = 0; y < ny; y++)
                {
                    var value = grid[x][y];
                    int index = x * ny + y;
                    if (key != Key.Deform) { scalars[index] = (float)value; continue; }
                    int count = target.Part.Vertices.Length;
                    if (((JArray)value).Count != count) throw new InvalidDataException("INP deformation size mismatch.");
                    for (int i = 0; i < count; i++) offsets[index * count + i] = Pair(value[i]);
                }
            }

            public void Apply(int x, int y, float tx, float ty)
            {
                int first = x * stride + y;
                if (nearest)
                {
                    if (tx >= .5f) first += stride;
                    if (ty >= .5f) first++;
                    tx = ty = 0;
                }
                if (key == Key.Deform)
                {
                    AddShape(first, (1 - tx) * (1 - ty));
                    if (tx > 0) AddShape(first + stride, tx * (1 - ty));
                    if (ty > 0) AddShape(first + 1, (1 - tx) * ty);
                    if (tx > 0 && ty > 0) AddShape(first + stride + 1, tx * ty);
                    return;
                }
                float a = scalars[first];
                if (ty > 0) a = Mathf.LerpUnclamped(a, scalars[first + 1], ty);
                if (tx > 0)
                {
                    float b = scalars[first + stride];
                    if (ty > 0) b = Mathf.LerpUnclamped(b, scalars[first + stride + 1], ty);
                    a = Mathf.LerpUnclamped(a, b, tx);
                }
                target.Bind(key, a);
            }

            void AddShape(int index, float weight)
            {
                if (weight == 0) return;
                var vertices = target.Part.Vertices;
                int start = index * vertices.Length;
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i].x += offsets[start + i].x * weight;
                    vertices[i].y += offsets[start + i].y * weight;
                }
            }
        }

        sealed class Parameter
        {
            public readonly int Slot;
            public bool Driven;
            readonly Axis x, y;
            readonly Binding[] bindings;

            public Parameter(JObject p, Dictionary<uint, Node> nodes, int slot)
            {
                Slot = slot;
                x = new Axis(p, 0);
                if ((bool)p["is_vec2"]) y = new Axis(p, 1);
                var list = (JArray)p["bindings"];
                bindings = new Binding[list.Count];
                for (int i = 0; i < list.Count; i++)
                    bindings[i] = new Binding((JObject)list[i], nodes[(uint)list[i]["node"]], x.Count, y?.Count ?? 1);
            }

            public void Apply(float[] values)
            {
                int ix = x.Locate(values[Slot], out float tx);
                float ty = 0;
                int iy = y == null ? 0 : y.Locate(values[Slot + 1], out ty);
                foreach (var binding in bindings) binding.Apply(ix, iy, tx, ty);
            }
        }

        sealed class Spring
        {
            readonly Node node;
            readonly Parameter output;
            readonly string map;
            readonly bool local;
            Vector2 bob, velocity, anchor;
            float gravity, stiffness, relaxed, angularDrag, radialDrag;
            bool initialized;

            public Spring(JObject n, Node node, Parameter output)
            {
                if ((string)n["model_type"] != "SpringPendulum")
                    throw new NotSupportedException($"Unsupported INP driver {n["model_type"]}.");
                this.node = node;
                this.output = output;
                output.Driven = true;
                map = (string)n["map_mode"];
                local = (bool?)n["local_only"] == true;
            }

            public void Reset()
            {
                initialized = false;
                velocity = Vector2.zero;
            }

            public void Advance(float[] values, float time, float gravityPixels)
            {
                anchor = local ? new Vector2(node[Key.X], node[Key.Y]) : new Vector2(node.World.m03, node.World.m13);
                float length = node[Key.Length];
                float omega = 2 * Mathf.PI * node[Key.Frequency];
                if (length <= 0 || omega <= 0) throw new InvalidDataException("Spring length and frequency must be positive.");
                gravity = Mathf.Max(0, gravityPixels * node[Key.Gravity]);
                stiffness = omega * omega;
                relaxed = length - gravity / stiffness;
                angularDrag = 2 * Mathf.Sqrt(gravity / length) * node[Key.AngleDamping];
                radialDrag = 2 * omega * node[Key.LengthDamping];

                if (!initialized)
                {
                    bob = anchor + new Vector2(0, length);
                    initialized = true;
                }
                while (time > 0)
                {
                    float h = Mathf.Min(time, .01f);
                    Integrate(h);
                    time -= h;
                }

                Vector2 offset = bob - anchor;
                Vector2 direction = local ? offset : (Vector2)node.World.inverse.MultiplyPoint3x4(bob);
                float ratio = offset.magnitude / length;
                Vector2 displacement = direction.normalized * ratio;
                displacement.y = 1 - displacement.y;
                Vector2 mapped = map switch
                {
                    "XY" => displacement,
                    "YX" => new Vector2(displacement.y, displacement.x),
                    "AngleLength" => new Vector2(Mathf.Atan2(-direction.x, direction.y) / Mathf.PI, ratio),
                    "LengthAngle" => new Vector2(ratio, Mathf.Atan2(-direction.x, direction.y) / Mathf.PI),
                    _ => throw new NotSupportedException($"Unsupported INP mapping '{map}'.")
                };
                values[output.Slot] = mapped.x * node[Key.OutX];
                values[output.Slot + 1] = mapped.y * node[Key.OutY];
            }

            Vector2 Acceleration(Vector2 point, Vector2 speed)
            {
                var delta = point - anchor;
                float distance = delta.magnitude;
                var n = distance > 1e-6f ? delta / distance : Vector2.up;
                float force = (relaxed - distance) * stiffness;
                // Preserve the driver's coupled angular/radial velocity convention.
                float lateral = speed.x * n.y + speed.y * n.x;
                float axial = speed.y * n.y - speed.x * n.x;
                return new Vector2((force - axial) * n.x - lateral * angularDrag * n.y,
                    gravity + (force - axial * radialDrag) * n.y + lateral * n.x);
            }

            // RK4 for coupled bob position and velocity, holding the pivot fixed within a frame.
            void Integrate(float h)
            {
                float half = h * .5f;
                var a1 = Acceleration(bob, velocity);
                var v2 = velocity + a1 * half;
                var a2 = Acceleration(bob + velocity * half, v2);
                var v3 = velocity + a2 * half;
                var a3 = Acceleration(bob + v2 * half, v3);
                var v4 = velocity + a3 * h;
                var a4 = Acceleration(bob + v3 * h, v4);
                bob += (velocity + 2 * (v2 + v3) + v4) * (h / 6);
                velocity += (a1 + 2 * (a2 + a3) + a4) * (h / 6);
            }
        }

        readonly List<Node> nodes = new List<Node>();
        readonly List<RigPart> parts = new List<RigPart>();
        readonly List<Spring> springs = new List<Spring>();
        readonly Parameter[] parameters;
        readonly float gravityPixels;

        public IReadOnlyList<RigPart> Parts => parts;

        public RigGeometry(JObject root)
        {
            var byId = new Dictionary<uint, Node>();
            var drivers = new List<JObject>();
            void Visit(JObject item, Node parent)
            {
                var node = new Node(item, parent, parent == null ? null : nodes[0]);
                nodes.Add(node);
                byId.Add((uint)item["uuid"], node);
                if (node.Part != null) parts.Add(node.Part);
                if ((string)item["type"] == "SimplePhysics" && node.Enabled) drivers.Add(item);
                if (item["children"] is JArray children)
                    foreach (JObject child in children) Visit(child, node);
            }
            Visit((JObject)root["nodes"], null);
            var list = (JArray)root["param"];
            parameters = new Parameter[list.Count];
            var parametersById = new Dictionary<uint, Parameter>();
            float[] defaults = new float[parameters.Length * 2];
            for (int i = 0; i < list.Count; i++)
            {
                var p = (JObject)list[i];
                parameters[i] = new Parameter(p, byId, i * 2);
                parametersById.Add((uint)p["uuid"], parameters[i]);
                defaults[i * 2] = (float)p["defaults"][0];
                defaults[i * 2 + 1] = (float)p["defaults"][1];
            }
            foreach (var driver in drivers)
                springs.Add(new Spring(driver, byId[(uint)driver["uuid"]], parametersById[(uint)driver["param"]]));
            if (springs.Count > 0)
                gravityPixels = (float)root["physics"]["gravity"] * (float)root["physics"]["pixelsPerMeter"];
            Evaluate(defaults, 0);
        }

        /// <summary>Two physical-value slots per parameter in file order. Physics overwrites driven slots.</summary>
        public void Evaluate(float[] values, float deltaTime, bool physics = true)
        {
            if (values == null || values.Length != parameters.Length * 2)
                throw new ArgumentException("Expected two slots per INP parameter.", nameof(values));
            foreach (var node in nodes) node.Reset();
            foreach (var parameter in parameters)
                if (!parameter.Driven) parameter.Apply(values);

            if (springs.Count > 0)
            {
                if (physics)
                {
                    foreach (var node in nodes) node.Transform();
                    float dt = Mathf.Clamp(deltaTime, 0, .25f);
                    foreach (var spring in springs) spring.Advance(values, dt, gravityPixels);
                }
                else foreach (var spring in springs) spring.Reset();
                foreach (var parameter in parameters)
                    if (parameter.Driven) parameter.Apply(values);
            }
            foreach (var node in nodes)
            {
                node.Transform();
                node.Bake();
            }
        }
    }
}
