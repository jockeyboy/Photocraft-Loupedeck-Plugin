namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Base for dials backed by DialChannels: one Loupedeck action, one parameter per value.
    /// Press = reset (when the value has one).
    /// </summary>
    public abstract class ChannelAdjustment : PluginDynamicAdjustment
    {
        private readonly Dictionary<String, DialChannel> _channels = new();

        // Loupedeck addresses a dial placed from the dropdown by its instance id, not by the value
        // name; remember every id seen for each value so change notices reach the right dial.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, System.Collections.Concurrent.ConcurrentDictionary<String, Byte>> _aliases = new();
        private readonly Dictionary<String, Func<DialChannel>> _factories = new();
        private readonly Dictionary<String, Double?> _resets = new();
        private readonly Dictionary<String, String> _names = new();

        private readonly String _group;

        protected ChannelAdjustment(String displayName, String description, String groupName)
            : base(displayName, description, groupName, true)
        {
            this._group = groupName;
            // Parameters must exist when the action is created, so Loupedeck lists them.
            this.Build();
            // One action in the list; the value is picked from a dropdown when it's assigned.
            this.MakeProfileAction("list;Choose what this dial controls:");
        }

        protected PhotocraftPlugin PcPlugin => (PhotocraftPlugin)this.Plugin;

        protected IReadOnlyDictionary<String, DialChannel> Channels => this._channels;

        /// <summary>
        /// Subclasses declare their values here. Called from the constructor: the factories run
        /// later, in OnLoad, once Plugin is set.
        /// </summary>
        protected abstract void Build();

        protected void Add(String param, String name, String subgroup, Func<DialChannel> factory, Double? reset)
        {
            this._factories[param] = factory;
            this._resets[param] = reset;
            this._names[param] = name;
            var group = String.IsNullOrEmpty(subgroup) || subgroup == this._group ? this._group : $"{this._group} - {subgroup}";
            this.AddParameter(param, name, group);
        }

        protected override Boolean OnLoad()
        {
            foreach (var kv in this._factories)
            {
                var param = kv.Key;
                var channel = kv.Value();
                channel.Changed = () =>
                {
                    this.AdjustmentValueChanged(param);
                    this.ActionImageChanged(param); // label can change (context dials)
                    if (this._aliases.TryGetValue(param, out var ids))
                    {
                        foreach (var id in ids.Keys)
                        {
                            this.AdjustmentValueChanged(id);
                            this.ActionImageChanged(id);
                        }
                    }
                };
                this._channels[param] = channel;
            }
            this.ParametersChanged();
            this.PcPlugin.ConnectionChanged += _ => this.ForgetAll();
            this.PcPlugin.StateChanged += this.ForgetAll;
            return true;
        }

        private void ForgetAll()
        {
            foreach (var c in this._channels.Values)
            {
                c.Forget();
            }
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            actionParameter = this.Resolve(actionParameter);
            if (actionParameter != null && this._channels.TryGetValue(actionParameter, out var c))
            {
                c.Turn(diff);
            }
        }

        protected override void RunCommand(String actionParameter)
        {
            actionParameter = this.Resolve(actionParameter);
            if (actionParameter != null && this._channels.TryGetValue(actionParameter, out var c) && this._resets.TryGetValue(actionParameter, out var r) && r is Double v)
            {
                c.Set(v);
            }
        }

        protected override String GetAdjustmentValue(String actionParameter)
        {
            actionParameter = this.Resolve(actionParameter);
            if (actionParameter == null || !this._channels.TryGetValue(actionParameter, out var c))
            {
                return null;
            }
            c.RefreshIfStale();
            return c.Display;
        }

        protected override String GetAdjustmentDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = this.Resolve(actionParameter);
            return actionParameter != null && this._names.TryGetValue(actionParameter, out var n) ? n : null;
        }

        /// <summary>Instance id to value name (see ProfileParams), remembering the id for notices.</summary>
        protected String Resolve(String actionParameter)
        {
            var resolved = ProfileParams.Resolve(actionParameter);
            if (resolved != null && actionParameter != null && !String.Equals(resolved, actionParameter, StringComparison.Ordinal))
            {
                this._aliases.GetOrAdd(resolved, _ => new()).TryAdd(actionParameter, 0);
            }
            return resolved;
        }

        /// <summary>Icon key for a value; subclasses map their parameters to PcIcons keys.</summary>
        protected virtual String IconKey(String actionParameter) => null;

        protected override BitmapImage GetAdjustmentImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = this.Resolve(actionParameter);
            return PcIcons.Get(this.IconKey(actionParameter));
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = this.Resolve(actionParameter);
            return PcIcons.Get(this.IconKey(actionParameter));
        }

        // The press / reset command of the same dial.
        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = this.Resolve(actionParameter);
            return actionParameter != null && this._names.TryGetValue(actionParameter, out var n) ? "Reset " + n : null;
        }

        // Step helpers --------------------------------------------------------------

        /// <summary>Linear: each tick moves by <paramref name="perTick"/>.</summary>
        protected static Func<Double, Int32, Double> Linear(Double perTick) => (v, d) => v + d * perTick;

        /// <summary>Proportional (brush size, zoom): ~4% per tick, at least 1 unit.</summary>
        protected static Func<Double, Int32, Double> Proportional(Double ratio, Double minStep) =>
            (v, d) =>
            {
                var next = v * Math.Pow(1 + ratio, d);
                if (Math.Abs(next - v) < minStep * Math.Abs(d))
                {
                    next = v + minStep * d;
                }
                return Math.Round(next);
            };

        protected static String Percent01(Double v) => $"{Math.Round(v * 100)}%";
    }
}
