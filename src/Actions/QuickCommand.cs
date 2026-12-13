namespace Loupedeck.PhotocraftPlugin
{
    using System;

    /// <summary>
    /// The everyday buttons, grouped like the Photoshop integration's. Every id here is a real
    /// PhotoCraft command; anything missing is in "All PhotoCraft Commands".
    /// </summary>
    public class QuickCommand : PluginDynamicCommand
    {
        private static readonly (String Id, String Name, String Group)[] Commands =
        {
            // Edit / history
            ("edit.undo", "Undo", "Edit"),
            ("edit.redo", "Redo", "Edit"),
            ("history.stepBackward", "Step Backward", "Edit"),
            ("history.stepForward", "Step Forward", "Edit"),
            ("edit.freeTransform", "Free Transform", "Edit"),
            ("edit.fill", "Fill…", "Edit"),
            ("edit.fillForeground", "Fill with Foreground", "Edit"),
            ("edit.fillBackground", "Fill with Background", "Edit"),

            // Layers
            ("layer.new.layer", "New Layer", "Layers"),
            ("layer.new.layerViaCopy", "Layer via Copy", "Layers"),
            ("layer.new.layerViaCut", "Layer via Cut", "Layers"),
            ("layer.duplicate", "Duplicate Layer", "Layers"),
            ("layer.delete", "Delete Layer", "Layers"),
            ("layer.mergeDown", "Merge Down", "Layers"),
            ("layer.flattenImage", "Flatten Image", "Layers"),
            ("layer.new.groupFromLayers", "Group Layers", "Layers"),
            ("layer.selectAbove", "Select Layer Above", "Layers"),
            ("layer.selectBelow", "Select Layer Below", "Layers"),
            ("layer.arrange.bringForward", "Bring Forward", "Layers"),
            ("layer.arrange.sendBackward", "Send Backward", "Layers"),
            ("layer.layerMask.revealAll", "Add Layer Mask", "Layers"),
            ("layer.hideLayers", "Hide Layers", "Layers"),
            ("layer.showLayers", "Show Layers", "Layers"),
            ("tools.swapColors", "Swap Colors", "Edit"),
            ("tools.defaultColors", "Default Colors", "Edit"),

            // Selections
            ("select.all", "Select All", "Select"),
            ("select.deselect", "Deselect", "Select"),
            ("select.reselect", "Reselect", "Select"),
            ("select.inverse", "Inverse", "Select"),

            // New adjustment layers
            ("layer.newAdjustmentLayer.brightnessContrast", "Brightness/Contrast", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.levels", "Levels", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.curves", "Curves", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.exposure", "Exposure", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.vibrance", "Vibrance", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.hueSaturation", "Hue/Saturation", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.colorBalance", "Color Balance", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.blackWhite", "Black & White", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.photoFilter", "Photo Filter", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.channelMixer", "Channel Mixer", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.colorLookup", "Color Lookup", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.invert", "Invert", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.posterize", "Posterize", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.threshold", "Threshold", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.gradientMap", "Gradient Map", "Adjustment Layers"),
            ("layer.newAdjustmentLayer.selectiveColor", "Selective Color", "Adjustment Layers"),

            // Destructive adjustments + filters
            ("image.adjustments.levels", "Levels…", "Image"),
            ("image.adjustments.curves", "Curves…", "Image"),
            ("image.adjustments.hueSaturation", "Hue/Saturation…", "Image"),
            ("image.adjustments.desaturate", "Desaturate", "Image"),
            ("image.adjustments.invert", "Invert", "Image"),
            ("filter.cameraRaw", "Camera Raw Filter…", "Image"),
            ("filter.sharpen.smartSharpen", "Smart Sharpen…", "Image"),

            // View
            ("view.zoomIn", "Zoom In", "View"),
            ("view.zoomOut", "Zoom Out", "View"),
            ("view.fitOnScreen", "Fit on Screen", "View"),
            ("view.actualPixels", "100%", "View"),
            ("view.rotateLeft", "Rotate View Left", "View"),
            ("view.rotateRight", "Rotate View Right", "View"),
            ("view.resetView", "Reset View", "View"),
        };

        public QuickCommand()
            : base("PhotoCraft Command", "Common PhotoCraft commands", "Commands")
        {
            foreach (var c in Commands)
            {
                this.AddParameter(c.Id, c.Name, "Commands - " + c.Group);
            }
            this.MakeProfileAction("list;Choose a command:");
        }

        protected override Boolean OnLoad()
        {
            this.ParametersChanged();
            return true;
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            foreach (var c in Commands)
            {
                if (c.Id == actionParameter)
                {
                    return c.Name;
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
            ((PhotocraftPlugin)this.Plugin).Run(actionParameter);
        }
    }
}
