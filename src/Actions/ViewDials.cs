namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Step dials: zoom, rotate view and history scrubbing. Each tick runs one PhotoCraft
    /// command, in order; a fast spin is capped so it doesn't run away.
    /// </summary>
    public class ViewDials : PluginDynamicAdjustment
    {
        private sealed record Dial(String Name, String Minus, String Plus, String Press, String PressLabel);

        private static readonly Dictionary<String, Dial> Dials = new()
        {
            ["zoom"] = new Dial("Zoom", "view.zoomOut", "view.zoomIn", "view.fitOnScreen", "Fit"),
            ["rotate"] = new Dial("Rotate View", "view.rotateLeft", "view.rotateRight", "view.resetView", "Reset"),
            ["history"] = new Dial("History", "history.stepBackward", "history.stepForward", null, null),
            ["undo"] = new Dial("Undo / Redo", "edit.undo", "edit.redo", null, null),
        };

        private readonly Dictionary<String, TickStepper> _steppers = new();

        public ViewDials()
            : base("PhotoCraft View & History", "Zoom, rotate view and history scrubbing", "View", true)
        {
            foreach (var kv in Dials)
            {
                this.AddParameter(kv.Key, kv.Value.Name, "View");
            }
            this.MakeProfileAction("list;Choose what this dial controls:");
        }

        private PhotocraftPlugin PcPlugin => (PhotocraftPlugin)this.Plugin;

        protected override Boolean OnLoad()
        {
            this.ParametersChanged();
            return true;
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            if (actionParameter == null || !Dials.TryGetValue(actionParameter, out var dial))
            {
                return;
            }
            if (!this._steppers.TryGetValue(actionParameter, out var stepper))
            {
                var plugin = this.PcPlugin;
                stepper = new TickStepper(async dir =>
                {
                    await plugin.Client.RunMenuCommandAsync(dir > 0 ? dial.Plus : dial.Minus).ConfigureAwait(false);
                    plugin.NotifyStateChanged();
                });
                this._steppers[actionParameter] = stepper;
            }
            stepper.Turn(diff);
        }

        protected override void RunCommand(String actionParameter)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            if (actionParameter != null && Dials.TryGetValue(actionParameter, out var dial) && dial.Press != null)
            {
                this.PcPlugin.Run(dial.Press);
            }
        }

        protected override BitmapImage GetAdjustmentImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return PcIcons.Get("dial." + actionParameter);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return PcIcons.Get("dial." + actionParameter);
        }

        protected override String GetAdjustmentValue(String actionParameter)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return actionParameter != null && Dials.TryGetValue(actionParameter, out var d) && d.PressLabel != null ? "Press: " + d.PressLabel : null;
        }

        protected override String GetAdjustmentDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return actionParameter != null && Dials.TryGetValue(actionParameter, out var d) ? d.Name : null;
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return actionParameter != null && Dials.TryGetValue(actionParameter, out var d) && d.PressLabel != null ? d.PressLabel : null;
        }
    }
}
