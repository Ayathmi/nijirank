using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Nijirank.Rendering
{
    /// <summary>An INP animation sampled in seconds, in native parameter units.</summary>
    public sealed class PuppetClip
    {
        enum Curve { Nearest, Linear, Stepped, Cubic, Bezier }
        enum Merge { Forced, Additive, Multiplicative, Weighted, Passthrough }

        readonly struct Key
        {
            public readonly int Frame;
            public readonly float Value, Tension;

            public Key(JToken json)
            {
                Frame = (int)json["frame"];
                Value = (float)json["value"];
                Tension = (float?)json["tension"] ?? .5f;
            }
        }

        readonly struct Lane
        {
            public readonly int Slot;
            public readonly Merge Mode;
            readonly Curve _curve;
            readonly Key[] _keys;

            public Lane(JToken json, int slot, JArray keys)
            {
                Slot = slot;
                _curve = Enum.Parse<Curve>((string)json["interpolation"] ?? "Nearest");
                Mode = Enum.Parse<Merge>((string)json["merge_mode"] ?? "Forced", true);
                _keys = keys.Select(k => new Key(k)).OrderBy(k => k.Frame).ToArray();
            }

            public float Sample(float frame)
            {
                // Find the first key on or after the requested subframe. This also
                // handles seeking backwards without maintaining a playback cursor.
                int lo = 0, hi = _keys.Length;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (_keys[mid].Frame < frame) lo = mid + 1;
                    else hi = mid;
                }
                if (lo == 0) return _keys[0].Value;
                if (lo == _keys.Length) return _keys[lo - 1].Value;

                Key a = _keys[lo - 1], b = _keys[lo];
                float t = (frame - a.Frame) / ((float)b.Frame - a.Frame);
                switch (_curve)
                {
                    case Curve.Nearest: return t > .5f ? b.Value : a.Value;
                    case Curve.Stepped: return a.Value;
                    case Curve.Cubic:
                        float before = _keys[Math.Max(0, lo - 2)].Value;
                        float after = _keys[Math.Min(_keys.Length - 1, lo + 1)].Value;
                        // Catmull-Rom endpoint tangents in Hermite form.
                        float left = (b.Value - before) * .5f;
                        float right = (after - a.Value) * .5f;
                        return a.Value + (b.Value - a.Value) * t * t * (3 - 2 * t)
                            + t * (1 - t) * ((1 - t) * left - t * right);
                    case Curve.Bezier:
                        // Both tangents come from the destination key's tension.
                        float u = t * t * (3 - 2 * t) + 2 * b.Tension * t * (1 - t) * (1 - 2 * t);
                        return a.Value + (b.Value - a.Value) * Math.Clamp(u, 0f, 1f);
                    case Curve.Linear: return a.Value + (b.Value - a.Value) * t;
                    default: throw new FormatException("Unknown animation interpolation.");
                }
            }
        }

        readonly Lane[] _lanes;
        readonly float _step;
        readonly int _lastFrame;
        public string Name { get; }
        public float Duration { get; }

        public PuppetClip(string name, JObject animation, Dictionary<uint, int> parameterSlots)
        {
            Name = name;
            _step = (float?)animation["timestep"] ?? .0166f;
            int length = (int)animation["length"];
            if (!(_step > 0) || float.IsInfinity(_step) || length < 1)
                throw new FormatException($"Invalid timing in animation '{name}'.");
            _lastFrame = length - 1;
            Duration = length * _step;
            var lanes = new List<Lane>();
            if (animation["lanes"] is JArray tracks)
            {
                foreach (var track in tracks)
                {
                    if (!(track["keyframes"] is JArray keys) || keys.Count == 0) continue;
                    if (!parameterSlots.TryGetValue((uint)track["uuid"], out int slot)) continue;
                    int axis = (int?)track["target"] ?? 0;
                    if (axis != 0 && axis != 1) throw new FormatException($"Invalid axis in animation '{name}'.");
                    lanes.Add(new Lane(track, slot + axis, keys));
                }
            }
            _lanes = lanes.OrderBy(lane => lane.Slot).ToArray();
        }

        /// <summary>Apply to this frame's base values. The caller owns time, looping and clip strength.</summary>
        public void Apply(float[] values, float time)
        {
            float frame = Math.Clamp(time / _step, 0f, _lastFrame);
            for (int i = 0; i < _lanes.Length;)
            {
                int slot = _lanes[i].Slot;
                float basis = values[slot], offset = 0, factors = 0;
                int count = 0;
                do
                {
                    ref readonly var lane = ref _lanes[i++];
                    float sample = lane.Sample(frame);
                    switch (lane.Mode)
                    {
                        case Merge.Forced: basis = sample; break;
                        case Merge.Additive:
                        case Merge.Passthrough: // INP's default parameter merge mode is Additive.
                            offset += sample;
                            break;
                        case Merge.Multiplicative:
                        case Merge.Weighted:
                            factors += sample;
                            count++;
                            break;
                    }
                }
                while (i < _lanes.Length && _lanes[i].Slot == slot);
                values[slot] = (basis + offset) * (count == 0 ? 1f : factors / count);
            }
        }
    }
}
