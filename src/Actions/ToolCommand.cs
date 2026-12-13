namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Text.Json.Nodes;

    /// <summary>One button per PhotoCraft tool (ids from PhotoCraft's tool rail).</summary>
    public class ToolCommand : PluginDynamicCommand
    {
        private static readonly (String Id, String Name, String Group)[] Tools =
        {
            ("move", "Move", "Move & Select"),
            ("artboard", "Artboard", "Move & Select"),
            ("rectMarquee", "Rectangular Marquee", "Move & Select"),
            ("ellipseMarquee", "Elliptical Marquee", "Move & Select"),
            ("lasso", "Lasso", "Move & Select"),
            ("polygonLasso", "Polygonal Lasso", "Move & Select"),
            ("magneticLasso", "Magnetic Lasso", "Move & Select"),
            ("selectionBrush", "Selection Brush", "Move & Select"),
            ("objectSelection", "Object Selection", "Move & Select"),
            ("quickSelection", "Quick Selection", "Move & Select"),
            ("magicWand", "Magic Wand", "Move & Select"),
            ("crop", "Crop", "Crop & Measure"),
            ("perspectiveCrop", "Perspective Crop", "Crop & Measure"),
            ("frame", "Frame", "Crop & Measure"),
            ("slice", "Slice", "Crop & Measure"),
            ("eyedropper", "Eyedropper", "Crop & Measure"),
            ("colorSampler", "Color Sampler", "Crop & Measure"),
            ("ruler", "Ruler", "Crop & Measure"),
            ("brush", "Brush", "Paint"),
            ("pencil", "Pencil", "Paint"),
            ("mixerBrush", "Mixer Brush", "Paint"),
            ("colorReplacement", "Color Replacement", "Paint"),
            ("eraser", "Eraser", "Paint"),
            ("backgroundEraser", "Background Eraser", "Paint"),
            ("magicEraser", "Magic Eraser", "Paint"),
            ("gradient", "Gradient", "Paint"),
            ("paintBucket", "Paint Bucket", "Paint"),
            ("historyBrush", "History Brush", "Paint"),
            ("remove", "Remove", "Retouch"),
            ("spotHealing", "Spot Healing Brush", "Retouch"),
            ("healing", "Healing Brush", "Retouch"),
            ("patch", "Patch", "Retouch"),
            ("contentAwareMove", "Content-Aware Move", "Retouch"),
            ("redEye", "Red Eye", "Retouch"),
            ("cloneStamp", "Clone Stamp", "Retouch"),
            ("patternStamp", "Pattern Stamp", "Retouch"),
            ("blur", "Blur", "Retouch"),
            ("sharpen", "Sharpen", "Retouch"),
            ("smudge", "Smudge", "Retouch"),
            ("dodge", "Dodge", "Retouch"),
            ("burn", "Burn", "Retouch"),
            ("sponge", "Sponge", "Retouch"),
            ("adjustmentBrush", "Adjustment Brush", "Retouch"),
            ("pen", "Pen", "Type & Vector"),
            ("freeformPen", "Freeform Pen", "Type & Vector"),
            ("curvaturePen", "Curvature Pen", "Type & Vector"),
            ("pathSelection", "Path Selection", "Type & Vector"),
            ("directSelection", "Direct Selection", "Type & Vector"),
            ("type", "Horizontal Type", "Type & Vector"),
            ("verticalType", "Vertical Type", "Type & Vector"),
            ("rectangle", "Rectangle", "Type & Vector"),
            ("ellipseShape", "Ellipse", "Type & Vector"),
            ("triangle", "Triangle", "Type & Vector"),
            ("polygon", "Polygon", "Type & Vector"),
            ("line", "Line", "Type & Vector"),
            ("customShape", "Custom Shape", "Type & Vector"),
            ("hand", "Hand", "Navigate"),
            ("rotateView", "Rotate View", "Navigate"),
            ("zoom", "Zoom", "Navigate"),
        };

        public ToolCommand()
            : base("PhotoCraft Tool", "Selects a PhotoCraft tool", "Tools")
        {
            foreach (var t in Tools)
            {
                this.AddParameter(t.Id, t.Name, "Tools - " + t.Group);
            }
            this.MakeProfileAction("list;Choose a tool:");
        }

        private PhotocraftPlugin PcPlugin => (PhotocraftPlugin)this.Plugin;

        protected override Boolean OnLoad()
        {
            this.ParametersChanged();
            return true;
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            foreach (var t in Tools)
            {
                if (t.Id == actionParameter)
                {
                    return t.Name;
                }
            }
            return null;
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return PcIcons.Get(actionParameter);
        }

        protected override void RunCommand(String actionParameter)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            var plugin = this.PcPlugin;
            plugin.Fire(async () =>
            {
                try
                {
                    // Documented route: ui.set {tool}
                    await plugin.Client.CallAsync("ui.set", new JsonObject { ["tool"] = actionParameter }).ConfigureAwait(false);
                }
                catch (PhotoCraftException)
                {
                    // Fallback: the tool rail's own command (tools.select.<id>).
                    await plugin.Client.RunMenuCommandAsync("tools.select." + actionParameter).ConfigureAwait(false);
                }
                plugin.NotifyStateChanged(); // each tool has its own brush
            }, "Select tool " + actionParameter);
        }
    }
}
