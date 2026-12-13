namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Reads of document and brush state, with a very short cache so several dials
    /// touched together don't each ask PhotoCraft for the whole layer tree.</summary>
    public sealed class PhotoCraftState
    {
        private readonly PhotoCraftClient _client;
        private readonly SemaphoreSlim _docLock = new(1, 1);
        private JsonNode _doc;
        private DateTime _docAtUtc = DateTime.MinValue;

        public PhotoCraftState(PhotoCraftClient client) => this._client = client;

        public void Invalidate() => this._docAtUtc = DateTime.MinValue;

        public async Task<JsonNode> DocumentAsync(Boolean fresh = false)
        {
            await this._docLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (fresh || this._doc == null || (DateTime.UtcNow - this._docAtUtc).TotalMilliseconds > 250)
                {
                    this._doc = await this._client.ExecuteAsync("document.inspect").ConfigureAwait(false);
                    this._docAtUtc = DateTime.UtcNow;
                }
                return this._doc;
            }
            finally
            {
                this._docLock.Release();
            }
        }

        /// <summary>The selected (active) layer: the first node in the layer tree with
        /// "selected": true. Null when no document is open or nothing is selected.</summary>
        public async Task<JsonObject> ActiveLayerAsync(Boolean fresh = false)
        {
            JsonNode doc;
            try
            {
                doc = await this.DocumentAsync(fresh).ConfigureAwait(false);
            }
            catch (PhotoCraftException)
            {
                return null; // e.g. "no document open"
            }
            return FindSelectedLayer(doc);
        }

        private static JsonObject FindSelectedLayer(JsonNode node)
        {
            switch (node)
            {
                case JsonObject o:
                    if (o["selected"] is JsonValue sel && sel.TryGetValue<Boolean>(out var isSel) && isSel
                        && o["id"] != null && o["opacity"] != null)
                    {
                        return o;
                    }
                    foreach (var kv in o)
                    {
                        var hit = FindSelectedLayer(kv.Value);
                        if (hit != null)
                        {
                            return hit;
                        }
                    }
                    return null;
                case JsonArray a:
                    foreach (var item in a)
                    {
                        var hit = FindSelectedLayer(item);
                        if (hit != null)
                        {
                            return hit;
                        }
                    }
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// The active tool's brush: {size, hardness, opacity} from ui.inspect. (brush.get also has
        /// these, but its reply carries the tip image and can exceed PhotoCraft's 8 MB reply limit.)
        /// </summary>
        public async Task<JsonNode> BrushAsync()
        {
            var ui = await this._client.CallAsync("ui.inspect", null, 8000).ConfigureAwait(false);
            return ui?["brush"];
        }

        public static Double? Num(JsonNode n)
        {
            if (n is JsonValue v)
            {
                if (v.TryGetValue<Double>(out var d))
                {
                    return d;
                }
                if (v.TryGetValue<Int64>(out var l))
                {
                    return l;
                }
                if (v.TryGetValue<Single>(out var f))
                {
                    return f;
                }
            }
            return null;
        }

        public static Int64? LayerId(JsonObject layer) =>
            layer?["id"] is JsonValue v && v.TryGetValue<Int64>(out var id) ? id : null;
    }
}
