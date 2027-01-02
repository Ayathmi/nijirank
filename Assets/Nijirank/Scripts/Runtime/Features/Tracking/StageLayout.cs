using System;
using System.Collections.Generic;
using Nijirank.Rendering;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    [Serializable]
    internal sealed class StageLayout
    {
        public const string Key = "Nijirank.Stage.v1";
        public string directory, color = "2B303B";
        public bool english, vSync;
        public int language;
        public int windowWidth = 1024, windowHeight = 768;
        public List<string> library = new();
        public float backgroundAlpha = 1;
        public string backdrop;
        public List<Swatch> favorites = new();

        [Serializable]
        internal sealed class Swatch
        {
            public string color, path;
            public float alpha;
        }

        [Serializable]
        sealed class Legacy
        {
            public float light = 1;
            public bool transparentStream = false;
        }

        public static StageLayout Read()
        {
            var layout = new StageLayout();
            if (!CliPreferences.HasKey(Key)) return layout;
            string json = CliPreferences.GetString(Key);
            JsonUtility.FromJsonOverwrite(json, layout);
            if (!json.Contains("\"language\"") && layout.english) layout.language = 1;
            if (!json.Contains("\"library\""))
            {
                foreach (var layer in layout.layers)
                    if (!string.IsNullOrEmpty(layer.path) &&
                        (layer.path.EndsWith(".inp", StringComparison.OrdinalIgnoreCase) ||
                         layer.path.EndsWith(".inx", StringComparison.OrdinalIgnoreCase)) &&
                        !layout.library.Contains(layer.path)) layout.library.Add(layer.path);
            }
            if (!json.Contains("\"backgroundAlpha\""))
            {
                var old = new Legacy();
                JsonUtility.FromJsonOverwrite(json, old);
                layout.backgroundAlpha = old.transparentStream ? 0 : 1;
                foreach (var layer in layout.layers)
                {
                    layer.light = old.light;
                    layer.opacity = 1;
                }
            }
            return layout;
        }

        // Guest layers may be interleaved with persistent local layers.
        public string Serialize()
        {
            var saved = (StageLayout)MemberwiseClone();
            saved.layers = new List<StageLayer>();
            var indices = new int[layers.Count];
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (layer.Remote) { indices[i] = -1; continue; }
                indices[i] = saved.layers.Count;
                layer.Record();
                saved.layers.Add(layer.Copy());
            }
            int Local(int index) => (uint)index < indices.Length ? indices[index] : -1;
            foreach (var layer in saved.layers) layer.parent = Local(layer.parent);
            saved.selected = Local(selected);
            if (saved.selected < 0 && saved.layers.Count > 0) saved.selected = saved.layers.Count - 1;
            return JsonUtility.ToJson(saved);
        }
        public int fps = 60, selected = -1;
        public List<StageLayer> layers = new();
    }

    [Serializable]
    internal sealed class StageLayer
    {
        [Serializable]
        sealed class Mapping
        {
            public string name;
            public int slot, source, damping;
            public bool manual, invert;
            public float value, low, high, from, to;
            public bool limited;
        }

        public string path;
        public float light = 1, opacity = 1;
        [NonSerialized] public bool Remote;
        public StageLayer Copy() => (StageLayer)MemberwiseClone();
        public Vector2 center = Vector2.one * .5f;
        public float zoom = 1, speed = 1;
        public bool mirror, hidden, physics = true, playing = true, loop = true;
        public int parent = -1, clip = -1;
        public bool playClip;
        [SerializeField] List<Mapping> mappings = new();
        [NonSerialized] public PuppetModel Model;

        public void Record()
        {
            if (Model == null) return;
            speed = Model.Speed;
            physics = Model.Physics;
            playing = Model.Playing;
            loop = Model.Loop;
            clip = Model.ClipIndex;
            playClip = Model.ClipPlaying;
            mappings.Clear();
            foreach (var a in Model.Axes)
            {
                if (a.Physical || !a.HasChanges) continue;
                mappings.Add(new Mapping { name = a.Name, slot = a.Slot, source = a.Source, damping = a.Damping,
                    limited = a.CustomRange, low = a.InputLow, high = a.InputHigh, from = a.OutputLow, to = a.OutputHigh,
                    invert = a.Invert, manual = a.Override, value = a.Manual });
            }
        }

        public void Restore(PuppetModel model)
        {
            model.Speed = speed;
            model.Physics = physics;
            model.Playing = playing;
            model.Loop = loop;
            model.ClipIndex = clip >= 0 && clip < model.Clips.Count ? clip : -1;
            if (Model != null)
            {
                model.PhysicsPaused = Model.PhysicsPaused;
                model.TimeSeconds = Model.TimeSeconds;
                if (Model.ClipIndex >= 0)
                {
                    string name = Model.Clips[Model.ClipIndex].Name;
                    model.ClipIndex = model.Clips.FindIndex(c => c.Name == name);
                    if (model.ClipIndex >= 0)
                        model.ClipTime = Mathf.Min(Model.ClipTime, model.Clips[model.ClipIndex].Duration);
                }
            }
            model.ClipPlaying = model.ClipIndex >= 0 && playClip;
            foreach (var m in mappings)
            {
                var axis = ResolveMapping(model, m);
                if (axis == null || axis.Physical) continue;
                axis.Manual = Mathf.Clamp(m.value, axis.Min, axis.Max);
                axis.Override = m.manual;
                axis.Source = m.source < ModelAxis.Sources.Length ? m.source : -1;
                if (m.limited && m.low != m.high)
                {
                    axis.InputLow = m.low;
                    axis.InputHigh = m.high;
                    axis.OutputLow = Mathf.Clamp(m.from, axis.Min, axis.Max);
                    axis.OutputHigh = Mathf.Clamp(m.to, axis.Min, axis.Max);
                }
                axis.Invert = m.invert;
                axis.Damping = m.damping;
            }
            Model = model;
        }

        ModelAxis ResolveMapping(PuppetModel model, Mapping mapping)
        {
            if (Model == null)
                return model.Axes.Find(a => a.Slot == mapping.slot && a.Name == mapping.name);
            // Re-exporting can reorder slots. Prefer a stable parameter UUID and X/Y component.
            var old = Model.Axes.Find(a => a.Slot == mapping.slot);
            if (old == null) return null;
            var axis = model.Axes.Find(a => a.ParameterId == old.ParameterId && (a.Slot & 1) == (old.Slot & 1));
            if (axis != null) return axis;
            // If a new export regenerated IDs, only transfer unambiguous names.
            if (Model.Axes.Exists(a => a != old && a.Name == old.Name)) return null;
            axis = model.Axes.Find(a => a.Name == old.Name);
            return model.Axes.Exists(a => a != axis && a.Name == old.Name) ? null : axis;
        }
    }
}
