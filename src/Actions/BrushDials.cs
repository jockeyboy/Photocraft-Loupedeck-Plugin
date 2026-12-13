namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Text.Json.Nodes;
    using System.Threading.Tasks;

    /// <summary>
    /// Brush size, hardness, opacity and flow for whichever painting tool is active
    /// (PhotoCraft keeps a brush per tool, like Photoshop). Reads brush.get, writes tools.setBrush.
    /// </summary>
    public class BrushDials : ChannelAdjustment
    {
        private Double _flow = 1.0;

        public BrushDials()
            : base("PhotoCraft Brush", "Brush size, hardness, opacity and flow of the active tool", "Brush")
        {
        }

        protected override void Build()
        {
            this.Add("size", "Brush Size", "Brush", () => this.Make("size", 1, 5000, Proportional(0.04, 1), v => $"{v:0} px"), null);
            this.Add("hardness", "Hardness", "Brush", () => this.Make("hardness", 0, 1, Linear(0.02), Percent01), 1.0);
            this.Add("opacity", "Brush Opacity", "Brush", () => this.Make("opacity", 0.01, 1, Linear(0.01), Percent01), 1.0);
            this.Add("flow", "Brush Flow", "Brush", () => this.Make("flow", 0.01, 1, Linear(0.01), Percent01), 1.0);
        }

        protected override String IconKey(String actionParameter) => "dial." + actionParameter;

        private DialChannel Make(String field, Double min, Double max, Func<Double, Int32, Double> step, Func<Double, String> fmt)
        {
            var plugin = this.PcPlugin;
            return new DialChannel(
                plugin.Client,
                "brush." + field,
                read: async _ =>
                {
                    if (field == "flow")
                    {
                        // PhotoCraft doesn't report flow cheaply; continue from the last value we set.
                        return new DialReading(this._flow, null);
                    }
                    var brush = await plugin.State.BrushAsync().ConfigureAwait(false);
                    var v = PhotoCraftState.Num(brush?[field]);
                    return v is Double d ? new DialReading(d, null) : null;
                },
                write: (value, _, gesture) =>
                {
                    if (field == "size")
                    {
                        return plugin.Client.CallAsync("ui.set", new JsonObject { ["brushSize"] = Math.Round(value) });
                    }
                    if (field == "flow")
                    {
                        this._flow = value;
                    }
                    return plugin.Client.ExecuteAsync("tools.setBrush", new JsonObject
                    {
                        ["brush"] = new JsonObject { [field] = value },
                        ["coalesce"] = gesture,
                    });
                },
                step: step,
                min: min,
                max: max,
                format: fmt);
        }
    }
}
