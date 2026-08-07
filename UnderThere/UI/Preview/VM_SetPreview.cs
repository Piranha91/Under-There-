using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Windows;
using CharacterViewer.Rendering;
using Mutagen.Bethesda.Plugins;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Live 3D preview of the currently-selected underwear set, rendered on the configured male or
    /// female preview NPC via CharacterViewer.Rendering. Owns the renderer's whole object graph
    /// (Under There has no DI container) and re-renders - throttled - whenever the selected set,
    /// its items, the gender toggle, or the preview NPCs change.
    /// </summary>
    public class VM_SetPreview : ViewModel, IDisposable
    {
        private readonly IStateProvider _state;
        private readonly SetPreviewResolver _resolver;
        private readonly UtBsaProvider _bsaProvider;
        private readonly Subject<Unit> _refreshRequests = new();
        private readonly List<IDisposable> _subscriptions = new();

        private VM_Set? _hookedSet;
        private readonly List<VM_Item> _hookedItems = new();
        private FormKey _lastLoadedNpc = FormKey.Null;
        private bool _reloadRunning;
        private bool _reloadQueued;

        public VM_SetPreview(IStateProvider state, VM_Sets sets)
        {
            _state = state;
            Sets = sets;
            _resolver = new SetPreviewResolver(state);

            var logger = new UtViewerLogger();
            var logGate = new CharacterViewerLogGate();
            var viewerSettings = new UtViewerSettings();
            var dataFolder = new UtDataFolderProvider(state);
            _bsaProvider = new UtBsaProvider(state);
            var assetResolver = new GameAssetResolver(dataFolder, _bsaProvider, logGate, logger);
            var meshSource = new UtNpcMeshDataSource(_resolver, state);
            var previewCache = new CharacterPreviewCache(meshSource, assetResolver, logger, logGate, viewerSettings);
            var bsdParser = new BsdFileParser(logger, logGate);
            var triParser = new BodyTriFileParser(logger);
            var deformer = new BodySlideDeformer(logger, logGate);

            Viewer = new VM_CharacterViewer(deformer, bsdParser, triParser, assetResolver,
                viewerSettings, previewCache, logGate, logger);
            Viewer.BackgroundColor = System.Windows.Media.Color.FromRgb(0x22, 0x22, 0x22);

            // Opening + indexing every BSA takes a few seconds on a large load order; do it off
            // the UI thread now so the first render doesn't stall on it.
            Task.Run(() =>
            {
                try { _bsaProvider.EnsureAllArchivesOpened(); }
                catch (Exception ex) { logger.LogError("BSA pre-warm failed", ex); }
            });

            Viewer.GlContextReset += OnViewerNeedsReload;
            Viewer.ReloadRequested += OnViewerNeedsReload;
            Viewer.SceneCommitted += OnViewerWarningsMayHaveChanged;
            Viewer.MeshOverridesApplied += OnViewerWarningsMayHaveChanged;

            // The throttled consumer must subscribe BEFORE the triggers below: WhenAnyValue emits
            // its current value during Subscribe, and a Subject drops OnNexts nobody listens to -
            // that ordering bug is exactly how the initial preview load once failed to fire.
            // Throttle ticks on a timer thread; hop back to the UI thread by hand rather than via
            // an Rx scheduler - RxApp's surface shifts between the ReactiveUI versions Synthesis
            // may rebuild against, and the dispatcher is stable.
            _subscriptions.Add(_refreshRequests
                .Throttle(TimeSpan.FromMilliseconds(400))
                .Subscribe(_ =>
                {
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher == null) RequestReload();
                    else dispatcher.BeginInvoke(new Action(RequestReload));
                }));

            // Anything that changes what should be on screen funnels into one throttled stream.
            _subscriptions.Add(sets.WhenAnyValue(x => x.SelectedSet)
                .Subscribe(set =>
                {
                    HookSet(set ?? Sets.DefaultSet);
                    _refreshRequests.OnNext(Unit.Default);
                }));
            _subscriptions.Add(sets.WhenAnyValue(x => x.PreviewNpcMale, x => x.PreviewNpcFemale)
                .Skip(1)
                .Subscribe(_ => _refreshRequests.OnNext(Unit.Default)));
            _subscriptions.Add(this.WhenAnyValue(x => x.PreviewFemale)
                .Skip(1)
                .Subscribe(_ => _refreshRequests.OnNext(Unit.Default)));
        }

        public VM_Sets Sets { get; }

        public VM_CharacterViewer Viewer { get; }

        /// <summary>False = preview on the male model NPC, true = the female model NPC.</summary>
        [Reactive] public bool PreviewFemale { get; set; } = true;

        [Reactive] public string StatusText { get; private set; } = "Select a set to preview it.";

        [Reactive] public bool HasWarnings { get; private set; }
        [Reactive] public string WarningText { get; private set; } = string.Empty;

        /// <summary>Set when the previewed NPC changed (or nothing was framed yet); the hosting
        /// control consumes it on the next SceneCommitted to apply full-body framing, leaving the
        /// user's orbit alone on ordinary set-edit reloads.</summary>
        public bool PendingReframe { get; set; } = true;

        // ── Change tracking on the selected set ─────────────────────────────────────────

        private void HookSet(VM_Set? set)
        {
            if (_hookedSet != null)
            {
                _hookedSet.Items.CollectionChanged -= OnItemsChanged;
            }
            foreach (var item in _hookedItems)
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }
            _hookedItems.Clear();

            _hookedSet = set;
            if (set == null) return;
            set.Items.CollectionChanged += OnItemsChanged;
            foreach (var item in set.Items)
            {
                item.PropertyChanged += OnItemPropertyChanged;
                _hookedItems.Add(item);
            }
        }

        private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var added in e.NewItems?.OfType<VM_Item>() ?? Enumerable.Empty<VM_Item>())
            {
                added.PropertyChanged += OnItemPropertyChanged;
                _hookedItems.Add(added);
            }
            foreach (var removed in e.OldItems?.OfType<VM_Item>() ?? Enumerable.Empty<VM_Item>())
            {
                removed.PropertyChanged -= OnItemPropertyChanged;
                _hookedItems.Remove(removed);
            }
            _refreshRequests.OnNext(Unit.Default);
        }

        private void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(VM_Item.Record) or nameof(VM_Item.Gender))
            {
                _refreshRequests.OnNext(Unit.Default);
            }
        }

        // ── Loading ─────────────────────────────────────────────────────────────────────

        private void OnViewerNeedsReload()
        {
            _refreshRequests.OnNext(Unit.Default);
        }

        /// <summary>UI-thread-only latest-wins reload driver: a request arriving while a load is
        /// in flight runs once more afterwards instead of piling up.</summary>
        private async void RequestReload()
        {
            if (_reloadRunning)
            {
                _reloadQueued = true;
                return;
            }
            _reloadRunning = true;
            try
            {
                do
                {
                    _reloadQueued = false;
                    await ReloadAsync();
                } while (_reloadQueued);
            }
            catch (Exception ex)
            {
                StatusText = "Preview failed: " + ex.Message;
                System.Diagnostics.Debug.WriteLine("VM_SetPreview: " + ex);
            }
            finally
            {
                _reloadRunning = false;
            }
        }

        private async Task ReloadAsync()
        {
            if (_state.LinkCache == null)
            {
                StatusText = "No game environment - the preview needs a Skyrim install.";
                return;
            }

            var npcKey = PreviewFemale ? Sets.PreviewNpcFemale : Sets.PreviewNpcMale;
            if (npcKey.IsNull)
            {
                StatusText = "Pick a " + (PreviewFemale ? "female" : "male") +
                             " preview NPC under \"Preview models\".";
                return;
            }

            var set = Sets.SelectedSet ?? Sets.DefaultSet;

            StatusText = "Loading preview…";
            var paths = await Task.Run(() => _resolver.ResolveNpc(npcKey));
            if (paths == null)
            {
                StatusText = "Could not resolve NPC " + npcKey + " - is the plugin still in your load order?";
                return;
            }

            if (!npcKey.Equals(_lastLoadedNpc))
            {
                _lastLoadedNpc = npcKey;
                PendingReframe = true;
            }

            var identity = new NpcIdentity(npcKey.ToString(), npcKey.ToString());
            await Viewer.LoadAsync(identity, paths);

            var wantedGender = PreviewFemale ? GenderTarget.Female : GenderTarget.Male;
            var armorKeys = (set?.Items ?? Enumerable.Empty<VM_Item>())
                .Where(x => !x.Record.IsNull &&
                            (x.Gender == GenderTarget.Mutual || x.Gender == wantedGender))
                .Select(x => x.Record)
                .ToList();
            var overrides = await Task.Run(() => _resolver.ResolveSetOverrides(npcKey, armorKeys));
            Viewer.ApplyMeshOverrides(overrides);

            // An armor record that doesn't resolve renders as nothing; say so instead of leaving
            // a silently underdressed mannequin (typical cause: the item's source plugin isn't in
            // the load order this window was opened against).
            int unresolved = 0;
            foreach (var key in armorKeys)
            {
                if (!_state.LinkCache.TryResolve<Mutagen.Bethesda.Skyrim.IArmorGetter>(key, out _)) unresolved++;
            }
            StatusText = (set == null ? "No set selected" : "\"" + set.Name + "\"") +
                         " - " + overrides.Count + " garment mesh(es) on " + npcKey + "." +
                         (unresolved > 0
                             ? " " + unresolved + " item record(s) not found in the load order."
                             : string.Empty);
        }

        // ── Warning surface ─────────────────────────────────────────────────────────────

        private void OnViewerWarningsMayHaveChanged()
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(UpdateWarnings));
            }
            else
            {
                UpdateWarnings();
            }
        }

        private void UpdateWarnings()
        {
            var warnings = Viewer.MeshOverrideWarningDetails;
            if (warnings == null || warnings.Count == 0)
            {
                HasWarnings = false;
                WarningText = string.Empty;
                return;
            }
            WarningText = "Some set meshes could not be fully rendered:" + Environment.NewLine + " - " +
                          string.Join(Environment.NewLine + " - ", warnings.Select(x => x.Message));
            HasWarnings = true;
        }

        public void Dispose()
        {
            Viewer.GlContextReset -= OnViewerNeedsReload;
            Viewer.ReloadRequested -= OnViewerNeedsReload;
            Viewer.SceneCommitted -= OnViewerWarningsMayHaveChanged;
            Viewer.MeshOverridesApplied -= OnViewerWarningsMayHaveChanged;
            HookSet(null);
            foreach (var sub in _subscriptions) sub.Dispose();
            _subscriptions.Clear();
            _refreshRequests.Dispose();
            Viewer.Dispose();
        }
    }
}
