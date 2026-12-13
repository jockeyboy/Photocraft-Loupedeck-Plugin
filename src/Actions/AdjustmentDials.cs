namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json.Nodes;
    using System.Threading.Tasks;

    /// <summary>
    /// Live adjustment-layer dials, the Photoshop-integration party trick.
    ///
    /// * Fixed dials (e.g. "Exposure › Exposure") act on the selected adjustment layer of that kind.
    ///   If the selected layer isn't one, the first turn adds a new adjustment layer and
    ///   carries on turning it.
    /// * "Selected Adjustment 1–4" dials follow whatever adjustment layer is selected:
    ///   select a Hue/Saturation layer and they become Hue, Saturation, Lightness.
    ///
    /// Values go through layer.setAdjustment with a coalesce key, so one turn = one undo step.
    /// </summary>
    public class AdjustmentDials : ChannelAdjustment
    {
        private sealed record Param(String Kind, String KindName, String Key, String Name, Double Min, Double Max, Double Step, Double Reset, String Unit);

        // Parameter names and ranges are PhotoCraft's own (crates/engine-core/src/adjust_params.rs).
        private static readonly Param[] Params =
        {
            new("brightnessContrast", "Brightness/Contrast", "brightness", "Brightness", -150, 150, 1, 0, ""),
            new("brightnessContrast", "Brightness/Contrast", "contrast", "Contrast", -50, 100, 1, 0, ""),
            new("exposure", "Exposure", "exposure", "Exposure", -20, 20, 0.05, 0, " EV"),
            new("exposure", "Exposure", "offset", "Offset", -0.5, 0.5, 0.005, 0, ""),
            new("exposure", "Exposure", "gamma", "Gamma", 0.01, 9.99, 0.01, 1, ""),
            new("vibrance", "Vibrance", "vibrance", "Vibrance", -100, 100, 1, 0, ""),
            new("vibrance", "Vibrance", "saturation", "Saturation", -100, 100, 1, 0, ""),
            new("vibrance", "Vibrance", "temperature", "Temperature", -100, 100, 1, 0, ""),
            new("vibrance", "Vibrance", "tint", "Tint", -100, 100, 1, 0, ""),
            new("hueSaturation", "Hue/Saturation", "hue", "Hue", -180, 180, 1, 0, "°"),
            new("hueSaturation", "Hue/Saturation", "saturation", "Saturation", -100, 100, 1, 0, ""),
            new("hueSaturation", "Hue/Saturation", "lightness", "Lightness", -100, 100, 1, 0, ""),
            new("photoFilter", "Photo Filter", "density", "Density", 0, 100, 1, 25, "%"),
            new("threshold", "Threshold", "level", "Threshold Level", 1, 255, 1, 128, ""),
            new("posterize", "Posterize", "levels", "Posterize Levels", 2, 255, 1, 4, ""),
        };

        private const Int32 ContextDials = 4;
        private readonly Param[] _contextMap = new Param[ContextDials];

        public AdjustmentDials()
            : base("PhotoCraft Adjustments", "Live adjustment-layer sliders", "Adjustments")
        {
        }

        protected override void Build()
        {
            for (var i = 0; i < ContextDials; i++)
            {
                var slot = i;
                this.Add($"context.{slot + 1}", $"Selected Adjustment {slot + 1}", "Selected Layer",
                    () => this.MakeContext(slot), null);
            }
            foreach (var p in Params)
            {
                var def = p;
                this.Add($"{def.Kind}.{def.Key}", def.Name, def.KindName.Replace("/", " & "), () => this.MakeFixed(def), def.Reset);
            }
        }

        protected override void RunCommand(String actionParameter)
        {
            actionParameter = this.Resolve(actionParameter);
            // Context dials reset to the default of whatever they currently control.
            if (actionParameter != null && actionParameter.StartsWith("context.", StringComparison.Ordinal)
                && Int32.TryParse(actionParameter.AsSpan(8), out var n) && n is >= 1 and <= ContextDials
                && this._contextMap[n - 1] is Param p)
            {
                this.ChannelFor(actionParameter)?.Set(p.Reset);
                return;
            }
            base.RunCommand(actionParameter);
        }

        protected override String GetAdjustmentDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = this.Resolve(actionParameter);
            if (actionParameter != null && actionParameter.StartsWith("context.", StringComparison.Ordinal)
                && Int32.TryParse(actionParameter.AsSpan(8), out var n) && n is >= 1 and <= ContextDials)
            {
                return this._contextMap[n - 1]?.Name ?? $"Adjust {n}";
            }
            return base.GetAdjustmentDisplayName(actionParameter, imageSize);
        }

        protected override String IconKey(String actionParameter)
        {
            if (actionParameter == null)
            {
                return null;
            }
            if (actionParameter.StartsWith("context.", StringComparison.Ordinal))
            {
                return "image.adjustments.curves";
            }
            var dot = actionParameter.IndexOf('.');
            return dot > 0 ? "layer.newAdjustmentLayer." + actionParameter.Substring(0, dot) : null;
        }

        private DialChannel ChannelFor(String param) => this.Channels.TryGetValue(param, out var c) ? c : null;

        private DialChannel MakeFixed(Param p)
        {
            var plugin = this.PcPlugin;
            return new DialChannel(
                plugin.Client,
                $"adj.{p.Kind}.{p.Key}",
                read: async userInitiated =>
                {
                    var layer = await plugin.State.ActiveLayerAsync(fresh: true).ConfigureAwait(false);
                    if (KindOf(layer) != p.Kind)
                    {
                        if (!userInitiated || layer == null)
                        {
                            return null;
                        }
                        // Like Photoshop: turning the dial with no matching layer selected adds one.
                        await plugin.Client.ExecuteAsync("layer.newAdjustmentLayer." + p.Kind).ConfigureAwait(false);
                        plugin.State.Invalidate();
                        layer = await plugin.State.ActiveLayerAsync(fresh: true).ConfigureAwait(false);
                        if (KindOf(layer) != p.Kind)
                        {
                            return null;
                        }
                    }
                    var v = PhotoCraftState.Num(layer["adjustment"]?["params"]?[p.Key]);
                    return v is Double d ? new DialReading(d, PhotoCraftState.LayerId(layer)) : null;
                },
                write: (v, layer, gesture) => SetAdjustment(plugin, layer, p.Key, v, gesture),
                step: Linear(p.Step),
                min: p.Min,
                max: p.Max,
                format: v => Format(p, v));
        }

        private DialChannel MakeContext(Int32 slot)
        {
            var plugin = this.PcPlugin;
            return new DialChannel(
                plugin.Client,
                $"adj.context.{slot}",
                read: async _ =>
                {
                    var layer = await plugin.State.ActiveLayerAsync(fresh: true).ConfigureAwait(false);
                    var kind = KindOf(layer);
                    var ps = Params.Where(x => x.Kind == kind).ToArray();
                    var p = slot < ps.Length ? ps[slot] : null;
                    this._contextMap[slot] = p;
                    if (p == null)
                    {
                        return null;
                    }
                    var v = PhotoCraftState.Num(layer["adjustment"]?["params"]?[p.Key]);
                    return v is Double d ? new DialReading(d, PhotoCraftState.LayerId(layer)) : null;
                },
                write: (v, layer, gesture) =>
                {
                    var p = this._contextMap[slot];
                    return p == null ? Task.CompletedTask : SetAdjustment(plugin, layer, p.Key, Math.Clamp(v, p.Min, p.Max), gesture);
                },
                // Range and step depend on what the dial is mapped to right now.
                step: (v, d) => this._contextMap[slot] is Param p ? Math.Clamp(v + d * p.Step, p.Min, p.Max) : v,
                min: -1000,
                max: 1000,
                format: v => this._contextMap[slot] is Param p ? Format(p, v) : "–");
        }

        private static String KindOf(JsonObject layer) => layer?["adjustment"]?["kind"]?.GetValue<String>();

        private static Task SetAdjustment(PhotocraftPlugin plugin, Int64? layer, String key, Double value, String gesture)
        {
            var p = new JsonObject { [key] = value, ["coalesce"] = gesture };
            if (layer is Int64 id)
            {
                p["layer"] = id;
            }
            return plugin.Client.ExecuteAsync("layer.setAdjustment", p);
        }

        private static String Format(Param p, Double v)
        {
            var text = p.Step < 0.01 ? v.ToString("0.000") : p.Step < 1 ? v.ToString("0.00") : v.ToString("0");
            if (p.Min < 0 && v > 0 && p.Key != "gamma")
            {
                text = "+" + text;
            }
            return text + p.Unit;
        }
    }
}
