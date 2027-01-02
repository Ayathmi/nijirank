using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Nijirank.Rendering;
using static Nijirank.Features.Tracking.CliArgs;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        JObject CliParameters(string command, JObject args, int layer, PuppetModel model)
        {
            var axes = model.Axes;
            var indices = new List<int>();
            bool changed = false;
            switch (command)
            {
                case "param.list":
                    Only(args, "layer", "search");
                    string search = Str(args, "search", "");
                    for (int i = 0; i < axes.Count; ++i)
                        if (axes[i].Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) indices.Add(i);
                    break;
                case "param.get":
                    Only(args, "layer", "name", "slot", "index");
                    indices.Add(CliResolveAxis(axes, args, false));
                    break;
                case "param.set":
                    var edits = new Dictionary<int, float>();
                    void Prepare(JObject entry)
                    {
                        int index = CliResolveAxis(axes, entry, true);
                        var a = axes[index];
                        if (edits.ContainsKey(index)) throw new ArgumentException("Duplicate axis " + a.Name);
                        edits.Add(index, Num(entry, "value", min: a.Min, max: a.Max));
                        indices.Add(index);
                    }
                    if (Has(args, "values"))
                    {
                        Only(args, "layer", "values");
                        if (args["values"] is JObject named)
                        {
                            foreach (var field in named)
                                Prepare(new JObject { ["name"] = field.Key, ["value"] = field.Value });
                        }
                        else if (args["values"] is JArray entries)
                        {
                            foreach (var item in entries)
                            {
                                if (item is not JObject entry) throw new ArgumentException("Expected an axis object.");
                                Only(entry, "index", "slot", "name", "value");
                                Prepare(entry);
                            }
                        }
                        if (edits.Count == 0) throw new ArgumentException("Expected a nonempty values object or array.");
                    }
                    else
                    {
                        Only(args, "layer", "index", "slot", "name", "value");
                        Prepare(args);
                    }
                    // Resolve all targets and limits before changing any part of the pose.
                    foreach (var edit in edits)
                    {
                        var a = axes[edit.Key];
                        a.Manual = edit.Value;
                        a.Override = true;
                    }
                    changed = true;
                    break;
                case "param.map":
                    Only(args, "layer", "name", "slot", "index", "source", "invert", "damping",
                        "inputLow", "inputHigh", "outputLow", "outputHigh");
                    int target = CliResolveAxis(axes, args, true);
                    CliMapAxis(axes[target], args);
                    indices.Add(target);
                    changed = true;
                    break;
                case "param.auto":
                case "param.reset":
                    if (Bool(args, "all", false))
                    {
                        Only(args, "layer", "all");
                        for (int i = 0; i < axes.Count; ++i)
                            if (!axes[i].Physical) indices.Add(i);
                    }
                    else
                    {
                        Only(args, "layer", "name", "slot", "index", "all");
                        indices.Add(CliResolveAxis(axes, args, true));
                    }
                    foreach (int i in indices)
                        if (command == "param.auto") axes[i].Override = false;
                        else axes[i].RestoreMapping();
                    changed = true;
                    break;
                default:
                    throw new ArgumentException("Unknown parameter command: " + command);
            }
            if (changed)
            {
                model.Apply(_session.Frame, 0);
                SaveStage();
                if (_page == Page.Parameters && model == SelectedModel)
                {
                    if (_editingAxis != null && command is "param.reset" or "param.map") Redraw();
                    else TickParameters();
                }
            }
            var result = new JArray();
            foreach (int i in indices)
            {
                var a = axes[i];
                result.Add(new JObject
                {
                    ["index"] = i, ["slot"] = a.Slot, ["name"] = a.Name, ["uuid"] = a.ParameterId,
                    ["physical"] = a.Physical, ["min"] = a.Min, ["max"] = a.Max, ["default"] = a.Default,
                    ["current"] = a.Current, ["override"] = a.Override, ["manual"] = a.Manual,
                    ["source"] = a.Source >= 0 ? AxisSources[a.Source] : "default", ["input"] = a.LastInput,
                    ["inputLow"] = a.InputLow, ["inputHigh"] = a.InputHigh,
                    ["outputLow"] = a.OutputLow, ["outputHigh"] = a.OutputHigh,
                    ["invert"] = a.Invert, ["damping"] = a.Damping, ["issue"] = a.Issue
                });
            }
            return new JObject { ["layer"] = layer, ["axes"] = result };
        }

        static int CliResolveAxis(List<ModelAxis> axes, JObject args, bool writing)
        {
            int index = Int(args, "index", -1, 0, axes.Count - 1);
            int slot = Int(args, "slot", -1, 0);
            string name = Str(args, "name", "");
            if (index < 0 && slot < 0 && name.Length == 0)
                throw new ArgumentException("Specify an axis by index, name or slot.");
            int match = -1;
            for (int i = 0; i < axes.Count; ++i)
            {
                if (index >= 0 && i != index || slot >= 0 && axes[i].Slot != slot ||
                    name.Length > 0 && axes[i].Name != name) continue;
                if (match >= 0) throw new ArgumentException("Ambiguous axis name. Add an index or slot.");
                match = i;
            }
            if (match < 0) throw new ArgumentException("No matching axis. Use param list to inspect the model.");
            if (writing && axes[match].Physical) throw new InvalidOperationException("Physics outputs are read-only.");
            return match;
        }

        static void CliMapAxis(ModelAxis axis, JObject args)
        {
            int source = axis.Source;
            if (Has(args, "source"))
            {
                string name = Str(args, "source");
                source = Array.FindIndex(AxisSources, s => s.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (source < 0 && name != "default")
                    throw new ArgumentException("Unknown input source. Use param sources.");
            }
            bool invert = Bool(args, "invert", axis.Invert);
            int damping = Int(args, "damping", axis.Damping, 0, 10);
            bool input = Has(args, "inputLow") || Has(args, "inputHigh");
            bool output = Has(args, "outputLow") || Has(args, "outputHigh");
            float low = input ? Num(args, "inputLow", min: -1e6f, max: 1e6f) : 0;
            float high = input ? Num(args, "inputHigh", min: -1e6f, max: 1e6f) : 0;
            if (input && low == high) throw new ArgumentException("Input endpoints must differ.");
            float from = output ? Num(args, "outputLow", min: axis.Min, max: axis.Max) : 0;
            float to = output ? Num(args, "outputHigh", min: axis.Min, max: axis.Max) : 0;
            if (source != axis.Source)
            {
                axis.Source = source;
                axis.ResetRange();
            }
            if (input) { axis.InputLow = low; axis.InputHigh = high; }
            if (output) { axis.OutputLow = from; axis.OutputHigh = to; }
            axis.Invert = invert;
            axis.Damping = damping;
            axis.Override = false;
        }
    }
}
