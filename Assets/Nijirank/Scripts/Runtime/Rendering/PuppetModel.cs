using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Nijirank.Tracking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nijirank.Rendering
{
    public sealed class ModelAxis
    {
        public readonly int Slot;
        public readonly uint ParameterId;
        public readonly string Name;
        public readonly float Min, Max, Default;
        public readonly bool Physical;
        public float Current, Manual;
        public float InputLow, InputHigh = 1, OutputLow, OutputHigh;
        public float LastInput { get; private set; }
        public bool CustomRange => InputLow != 0 || InputHigh != 1 || OutputLow != Min || OutputHigh != Max;
        public static readonly string[] Sources = MakeSources();

        static string[] MakeSources()
        {
            var names = new List<string>(Enum.GetNames(typeof(FaceChannel)));
            names.AddRange(new[] { "HeadYaw", "HeadPitch", "HeadRoll", "PositionX", "PositionY", "PositionZ",
                "LeftEyeX", "LeftEyeY", "RightEyeX", "RightEyeY" });
            return names.ToArray();
        }

        float ReadInput(FaceFrame f, float time)
        {
            if (Source < 0) return _expression.Evaluate(f, time);
            if (Source < FaceFrame.ChannelCount) return f[(FaceChannel)Source];
            return (Source - FaceFrame.ChannelCount) switch
            {
                0 => f.RotationDegrees.x, 1 => f.RotationDegrees.y, 2 => f.RotationDegrees.z,
                3 => f.Position.x, 4 => f.Position.y, 5 => f.Position.z,
                6 => f.EyeLeft.x, 7 => f.EyeLeft.y, 8 => f.EyeRight.x, 9 => f.EyeRight.y,
                _ => 0
            };
        }

        public void RestoreMapping()
        {
            Source = -1;
            Damping = _originalDamping;
            Override = Invert = false;
            Manual = Default;
            ResetRange();
        }

        public void ResetRange()
        {
            int i = Source - FaceFrame.ChannelCount;
            float extent = i < 0 ? 1 : i < 3 ? 30 : 1;
            InputLow = i < 0 ? 0 : -extent;
            InputHigh = extent;
            OutputLow = Min;
            OutputHigh = Max;
        }
        public bool Override, Invert;
        int _originalDamping;
        public bool HasChanges => CustomRange || Override || Invert || Source >= 0 || Damping != _originalDamping;
        public int Damping;
        public int Source = -1;
        public string Issue { get; private set; }
        BindingExpression _expression;

        internal ModelAxis(JToken p, int slot, bool physics)
        {
            Slot = slot;
            ParameterId = (uint)p["uuid"];
            Physical = physics;
            int axis = slot % 2;
            Name = (string)p["name"] + ((bool?)p["is_vec2"] == true ? (axis == 0 ? " X" : " Y") : "");
            Min = (float)p["min"][axis];
            Max = (float)p["max"][axis];
            ResetRange();
            Current = Manual = Default = (float)p["defaults"][axis];
        }

        internal void Bind(JToken b)
        {
            Damping = _originalDamping = (int?)b["dampenLevel"] ?? 0;
            var expression = (string)b["expression"];
            if (string.IsNullOrEmpty(expression)) return;
            try { _expression = new BindingExpression(expression); }
            catch (FormatException e) { Issue = e.Message; }
        }

        internal float Sample(FaceFrame frame, float time, float dt)
        {
            float desired = Default;
            if (Source >= 0 || _expression != null)
            {
                LastInput = ReadInput(frame, time);
                if (float.IsFinite(LastInput))
                {
                    float unit = Mathf.InverseLerp(InputLow, InputHigh, LastInput);
                    desired = Mathf.Lerp(OutputLow, OutputHigh, Invert ? 1-unit : unit);
                }
            }
            if (Override) return Manual;
            if (Damping > 0)
                desired = Mathf.Lerp(Current, desired, 1 - Mathf.Exp(-dt * 95 / Damping));
            return Mathf.Clamp(desired, Mathf.Min(OutputLow, OutputHigh), Mathf.Max(OutputLow, OutputHigh));
        }
    }

    public sealed class PuppetModel : IAvatarRenderer
    {
        public readonly List<ModelAxis> Axes = new();
        public readonly List<PuppetClip> Clips = new();
        public string FilePath { get; private set; }
        public string Name { get; private set; }
        public Rect Bounds { get; private set; }
        public bool Playing = true, Loop = true, Physics = true;
        public bool PhysicsPaused;
        public float TimeSeconds, Speed = 1;
        public int ClipIndex = -1;
        public float ClipTime;
        public bool ClipPlaying;
        public int PartCount => _draw.Count;
        public bool IsImage => _geometry == null;
        internal List<PartDraw> Draws => _draw;
        readonly List<PartDraw> _draw = new();
        readonly Dictionary<uint,PartDraw> _parts = new();
        readonly List<Texture2D> _textures = new();
        float[] _values;
        RigGeometry _geometry;

        public async UniTask LoadAsync(string modelPath, CancellationToken token)
        {
            FilePath = Path.GetFullPath(modelPath);
            Name = Path.GetFileNameWithoutExtension(FilePath);
            var ext = Path.GetExtension(FilePath).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg")
            {
                var pixels = await UniTask.RunOnThreadPool(() => File.ReadAllBytes(FilePath), cancellationToken: token);
                var tex = LoadTexture(pixels, false);
                _draw.Add(PartDraw.Image(tex));
                Bounds = new Rect(0, 0, tex.width, tex.height);
                return;
            }
            if (ext is not (".inp" or ".inx")) throw new NotSupportedException("INP / INX / PNG / JPG");
            var file = await UniTask.RunOnThreadPool(() => InochiFile.Read(FilePath, token), cancellationToken: token);
            await Build(file, token);
        }

        public async UniTask LoadMemoryAsync(string name, byte[] data, CancellationToken token)
        {
            Name = Path.GetFileNameWithoutExtension(name);
            var file = await UniTask.RunOnThreadPool(() => InochiFile.Read(data, token), cancellationToken: token);
            token.ThrowIfCancellationRequested();
            await Build(file, token);
        }

        async UniTask Build(InochiFile file, CancellationToken token)
        {
            var root = file.Root;
            _geometry = new RigGeometry(root);
            var slots = new Dictionary<uint,int>();
            var parameters = (JArray)root["param"];
            _values = new float[parameters.Count*2];
            var drivers = new HashSet<uint>();
            foreach (var node in ((JObject)root["nodes"]).DescendantsAndSelf())
                if (node is JObject n && (string)n["type"] == "SimplePhysics" && n["param"] != null)
                    drivers.Add((uint)n["param"]);
            for (int i=0; i<parameters.Count; i++)
            {
                var p = parameters[i];
                uint id = (uint)p["uuid"];
                slots[id] = 2*i;
                for (int a=0; a<((bool?)p["is_vec2"] == true ? 2 : 1); a++)
                {
                    var axis = new ModelAxis(p, 2*i+a, drivers.Contains(id));
                    _values[axis.Slot] = axis.Default;
                    Axes.Add(axis);
                }
            }
            foreach (var b in file.Bindings)
                if (slots.TryGetValue((uint)b["param"], out int slot))
                    Axes.Find(a => a.Slot == slot + ((int?)b["axis"] ?? 0))?.Bind(b);
            if (root["animations"] is JObject animations)
                foreach (var clip in animations.Properties())
                    Clips.Add(new PuppetClip(clip.Name, (JObject)clip.Value, slots));

            var textures = new Dictionary<int,Texture2D>();
            var min = Vector2.positiveInfinity;
            var max = Vector2.negativeInfinity;
            foreach (var part in _geometry.Parts)
            {
                token.ThrowIfCancellationRequested();
                int index = (int)part.Source["textures"][0];
                if (!textures.TryGetValue(index, out var tex))
                {
                    if (index < 0 || index >= file.Textures.Length) throw new InvalidDataException("Invalid INP texture.");
                    textures.Add(index, tex = LoadTexture(file.Textures[index], true));
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                var draw = new PartDraw(part, tex, _draw.Count);
                _draw.Add(draw);
                _parts[part.Id] = draw;
                foreach (Vector2 v in part.Vertices)
                {
                    min = Vector2.Min(min,v);
                    max = Vector2.Max(max,v);
                }
                if (_draw.Count % 12 == 0) await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            if (_draw.Count == 0 || max.x <= min.x || max.y <= min.y)
                throw new InvalidDataException("Model has no renderable mesh.");
            foreach (var draw in _draw) draw.ResolveMasks(_parts);
            Bounds = new Rect(min, max-min);
        }

        internal Texture2D LoadTexture(byte[] data, bool premultiplied)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, premultiplied)
                { name = Name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            _textures.Add(tex);
            if (!ImageConversion.LoadImage(tex, data, true)) throw new InvalidDataException("Cannot decode image.");
            if (premultiplied) tex.mipMapBias = -.55f;
            return tex;
        }

        public void Apply(FaceFrame frame, float deltaTime)
        {
            float dt = Mathf.Min(.08f, deltaTime);
            SamplePose(frame, dt, PhysicsPaused ? 0 : dt);
        }

        // Sample the current inputs without advancing the clip or expression clocks.
        public void StepPhysics(FaceFrame frame, float seconds)
        {
            if (!Physics || !PhysicsPaused)
                throw new InvalidOperationException("Enable and pause physics before stepping.");
            if (!(seconds > 0 && seconds <= .25f)) throw new ArgumentOutOfRangeException(nameof(seconds));
            SamplePose(frame, 0, seconds);
        }

        public void ResetPhysics(FaceFrame frame)
        {
            _geometry?.Evaluate(_values, 0, false);
            Apply(frame, 0);
        }

        void SamplePose(FaceFrame frame, float dt, float physicsTime)
        {
            if (_geometry == null) return;
            if (Playing) TimeSeconds += dt * Speed;
            foreach (var axis in Axes) _values[axis.Slot] = axis.Sample(frame, TimeSeconds, dt);
            if (ClipIndex >= 0)
            {
                var clip = Clips[ClipIndex];
                if (ClipPlaying)
                {
                    ClipTime += dt*Speed;
                    if (ClipTime >= clip.Duration)
                    {
                        if (Loop && clip.Duration>0) ClipTime %= clip.Duration;
                        else { ClipTime = clip.Duration; ClipPlaying = false; }
                    }
                }
                clip.Apply(_values, ClipTime);
            }
            _geometry.Evaluate(_values, physicsTime, Physics);
            UpdateDraws();
        }

        // Two physical-value slots per INP parameter, including the solved springs and clip.
        public float[] Pose => _values;

        public void ApplyPose(float[] values)
        {
            if (values == null || values.Length != _values.Length) return;
            foreach (var axis in Axes)
            {
                float v = values[axis.Slot];
                _values[axis.Slot] = float.IsFinite(v) ? Mathf.Clamp(v, axis.Min, axis.Max) : axis.Default;
            }
            _geometry.Evaluate(_values, 0, false);
            UpdateDraws();
        }

        void UpdateDraws()
        {
            foreach (var axis in Axes) axis.Current = _values[axis.Slot];
            foreach (var d in _draw) d.UpdateVertices();
            _draw.Sort(PartDraw.Order);
        }

        public void Dispose()
        {
            foreach (var d in _draw) Object.Destroy(d.Mesh);
            foreach (var t in _textures) Object.Destroy(t);
            _draw.Clear(); _textures.Clear(); _parts.Clear();
            _geometry = null; _values = null; Axes.Clear(); Clips.Clear();
        }
    }
}
