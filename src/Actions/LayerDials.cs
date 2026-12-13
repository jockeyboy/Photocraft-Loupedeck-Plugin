namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Text.Json.Nodes;
    using System.Threading.Tasks;

    /// <summary>Selected layer: opacity, fill and blend mode.</summary>
    public class LayerDials : ChannelAdjustment
    {
        // PhotoCraft's own blend-mode labels, in Photoshop's menu order.
        private static readonly String[] BlendModes =
        {
            "Normal", "Dissolve",
            "Darken", "Multiply", "Color Burn", "Linear Burn", "Darker Color",
            "Lighten", "Screen", "Color Dodge", "Linear Dodge (Add)", "Lighter Color",
            "Overlay", "Soft Light", "Hard Light", "Vivid Light", "Linear Light", "Pin Light", "Hard Mix",
            "Difference", "Exclusion", "Subtract", "Divide",
            "Hue", "Saturation", "Color", "Luminosity",
        };

        public LayerDials()
            : base("PhotoCraft Layer", "Opacity, fill and blend mode of the selected layer", "Layer")
        {
        }

        protected override void Build()
        {
            this.Add("opacity", "Layer Opacity", "Layer", () => new DialChannel(
                this.PcPlugin.Client, "layer.opacity",
                read: async _ => Reading(await this.PcPlugin.State.ActiveLayerAsync().ConfigureAwait(false), "opacity"),
                write: (v, layer, gesture) => this.PcPlugin.Client.ExecuteAsync("layer.setProps", WithLayer(layer, gesture, "opacity", v)),
                step: Linear(0.01), min: 0, max: 1, format: Percent01), 1.0);

            this.Add("fill", "Layer Fill", "Layer", () => new DialChannel(
                this.PcPlugin.Client, "layer.fill",
                read: async _ => Reading(await this.PcPlugin.State.ActiveLayerAsync().ConfigureAwait(false), "fill"),
                // Fill lives in Blending Options, which takes percent.
                write: (v, layer, gesture) => this.PcPlugin.Client.ExecuteAsync("layer.layerStyle.blendingOptions",
                    WithLayer(layer, gesture, "fillOpacity", Math.Round(v * 100))),
                step: Linear(0.01), min: 0, max: 1, format: Percent01), 1.0);

            this.Add("blend", "Blend Mode", "Layer", () => new DialChannel(
                this.PcPlugin.Client, "layer.blend",
                read: async _ =>
                {
                    var layer = await this.PcPlugin.State.ActiveLayerAsync().ConfigureAwait(false);
                    var name = layer?["blend"]?.GetValue<String>();
                    if (layer == null || name == null)
                    {
                        return null;
                    }
                    var i = Array.IndexOf(BlendModes, name);
                    return new DialReading(i < 0 ? 0 : i, PhotoCraftState.LayerId(layer));
                },
                write: (v, layer, gesture) => this.PcPlugin.Client.ExecuteAsync("layer.setProps",
                    WithLayer(layer, gesture, "blend", BlendModes[(Int32)v])),
                step: Linear(1), min: 0, max: BlendModes.Length - 1,
                format: v => BlendModes[(Int32)Math.Clamp(v, 0, BlendModes.Length - 1)]), 0);
        }

        protected override String IconKey(String actionParameter) => "dial.layer." + actionParameter;

        private static DialReading? Reading(JsonObject layer, String field)
        {
            var v = PhotoCraftState.Num(layer?[field]);
            return v is Double d ? new DialReading(d, PhotoCraftState.LayerId(layer)) : null;
        }

        private static JsonObject WithLayer(Int64? layer, String gesture, String key, JsonNode value)
        {
            var p = new JsonObject { [key] = value, ["coalesce"] = gesture };
            if (layer is Int64 id)
            {
                p["layer"] = id;
            }
            return p;
        }
    }
}
