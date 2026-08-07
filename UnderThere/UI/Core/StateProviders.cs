using System;
using System.IO;
using System.Reflection;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Synthesis;

namespace UnderThere.UI
{
    /// <summary>
    /// What the settings UI needs from whoever launched it: a link cache to resolve and pick
    /// records against, and the folder its settings.json lives in. Synthesis supplies both when it
    /// opens the patcher for settings; running the .exe on its own has to work them out itself.
    /// </summary>
    public interface IStateProvider
    {
        /// <summary>Null when no game environment could be built; the record pickers then have
        /// nothing to search, but every other setting still edits and saves.</summary>
        ILinkCache<ISkyrimMod, ISkyrimModGetter>? LinkCache { get; }
        /// <summary>The full game environment (data folder, load order, link cache). Null when no
        /// game install could be found. The live set preview needs it to find meshes and textures
        /// (loose files and BSAs); nothing else should, so prefer <see cref="LinkCache"/>.</summary>
        IGameEnvironment<ISkyrimMod, ISkyrimModGetter>? Environment { get; }
        string SettingsFolder { get; }
        /// <summary>False when no game environment could be built (no Skyrim install found), in
        /// which case the record pickers are unusable but text/number settings still edit fine.</summary>
        bool HasEnvironment { get; }
        string? EnvironmentError { get; }
    }

    /// <summary>Wraps the state Synthesis hands to <c>SetOpenForSettings</c>.</summary>
    public sealed class OpenForSettingsStateProvider : IStateProvider
    {
        private readonly IOpenForSettingsState _state;
        private readonly Lazy<IGameEnvironment<ISkyrimMod, ISkyrimModGetter>?> _environment;

        public OpenForSettingsStateProvider(IOpenForSettingsState state)
        {
            _state = state;
            _environment = new Lazy<IGameEnvironment<ISkyrimMod, ISkyrimModGetter>?>(() =>
            {
                try
                {
                    return state.GetEnvironmentState<ISkyrimMod, ISkyrimModGetter>();
                }
                catch (Exception ex)
                {
                    EnvironmentError = ex.Message;
                    return null;
                }
            });
        }

        public bool HasEnvironment => _environment.Value != null;
        public string? EnvironmentError { get; private set; }

        public ILinkCache<ISkyrimMod, ISkyrimModGetter>? LinkCache => _environment.Value?.LinkCache;

        public IGameEnvironment<ISkyrimMod, ISkyrimModGetter>? Environment => _environment.Value;

        public string SettingsFolder =>
            _state.ExtraSettingsDataPath?.Path ?? Path.Combine(AppContext.BaseDirectory, "Settings");
    }

    /// <summary>
    /// Used when the .exe is started directly (double-clicked, or run from the IDE) rather than by
    /// Synthesis. The patcher is meant to run inside Synthesis, so this exists to let the settings
    /// be edited and eyeballed outside it, not to patch anything.
    /// </summary>
    public sealed class StandaloneStateProvider : IStateProvider
    {
        private readonly Lazy<IGameEnvironment<ISkyrimMod, ISkyrimModGetter>?> _environment;

        public StandaloneStateProvider()
        {
            _environment = new Lazy<IGameEnvironment<ISkyrimMod, ISkyrimModGetter>?>(() =>
            {
                try
                {
                    return GameEnvironment.Typical.Builder<ISkyrimMod, ISkyrimModGetter>(GameRelease.SkyrimSE)
                        .TransformModListings(x => x.OnlyEnabledAndExisting())
                        .Build();
                }
                catch (Exception ex)
                {
                    EnvironmentError = ex.Message;
                    return null;
                }
            });

            var root = Path.GetDirectoryName(Assembly.GetEntryAssembly()?.Location) ?? AppContext.BaseDirectory;
            SettingsFolder = Path.Combine(root, "Settings");
        }

        public bool HasEnvironment => _environment.Value != null;
        public string? EnvironmentError { get; private set; }

        public ILinkCache<ISkyrimMod, ISkyrimModGetter>? LinkCache => _environment.Value?.LinkCache;

        public IGameEnvironment<ISkyrimMod, ISkyrimModGetter>? Environment => _environment.Value;

        public string SettingsFolder { get; }
    }
}
