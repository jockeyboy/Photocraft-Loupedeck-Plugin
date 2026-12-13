namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    // Loupedeck / Logi Actions plugin for ArtCraft's PhotoCraft.
    // Talks to PhotoCraft through its built-in control channel (the same one its MCP bridge uses),
    // so dials can move brush size, layer opacity or an adjustment layer's sliders live,
    // the way the Photoshop integration does.
    public class PhotocraftPlugin : Plugin
    {
        // This plugin talks to PhotoCraft through its own API, not by faking keystrokes.
        public override Boolean UsesApplicationApiOnly => true;

        // It belongs to an application (PhotoCraft), so profiles switch when PhotoCraft is in front.
        public override Boolean HasNoApplication => false;

        private Timer _probe;

        public PhotocraftPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);
            this.Client = new PhotoCraftClient();
            this.State = new PhotoCraftState(this.Client);
        }

        public PhotoCraftClient Client { get; }

        public PhotoCraftState State { get; }

        /// <summary>Raised when PhotoCraft connects or disconnects, so actions can refresh.</summary>
        public event Action<Boolean> ConnectionChanged;

        /// <summary>Raised after a button changed the document or tool, so dials re-read.</summary>
        public event Action StateChanged;

        public void NotifyStateChanged()
        {
            this.State.Invalidate();
            try
            {
                this.StateChanged?.Invoke();
            }
            catch (Exception e)
            {
                PluginLog.Error("StateChanged handler failed: " + e.Message);
            }
        }

        public override void Load()
        {
            this.Client.ConnectionChanged += this.OnConnectionChanged;
            // Quietly look for PhotoCraft every few seconds until it shows up.
            this._probe = new Timer(_ =>
            {
                if (!this.Client.IsConnected)
                {
                    _ = this.Client.EnsureConnectedAsync();
                }
            }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        }

        public override void Unload()
        {
            this._probe?.Dispose();
            this.Client.ConnectionChanged -= this.OnConnectionChanged;
            this.Client.Dispose();
        }

        private void OnConnectionChanged(Boolean up)
        {
            PluginLog.Info(up ? "Connected to PhotoCraft" : "Disconnected from PhotoCraft: " + this.Client.LastError);
            this.State.Invalidate();
            this.ConnectionChanged?.Invoke(up);
        }

        /// <summary>Runs a command and logs failures (for buttons).</summary>
        public void Run(String command, System.Text.Json.Nodes.JsonObject parameters = null)
        {
            this.Client.Fire(async () =>
            {
                await this.Client.RunMenuCommandAsync(command, parameters).ConfigureAwait(false);
                this.NotifyStateChanged();
            }, command);
        }

        public void Fire(Func<Task> work, String what) => this.Client.Fire(work, what);
    }
}
