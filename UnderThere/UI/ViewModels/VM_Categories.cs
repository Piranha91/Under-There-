using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI
{
    /// <summary>
    /// One wealth category ("Poor", "Medium", "Rich", or anything the user invents).
    ///
    /// <para>In the settings file a category is not an object at all - it is a string that happens
    /// to appear as a key in three separate dictionaries and again as the Category of each set.
    /// Editing those dictionaries independently is how configs end up with a faction category that
    /// no set feeds (which throws mid-patch) or a fallback category with no primary (which the
    /// validator rejects). Here a category is one object holding all three lists, and the split
    /// back into dictionaries happens on save.</para>
    /// </summary>
    public class VM_Category : ViewModel
    {
        public VM_Category(ILinkCache? linkCache, VM_Categories parent)
        {
            LinkCache = linkCache;
            Delete = ReactiveCommand.Create(() => parent.DeleteCategory(this));

            Classes.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(Summary));
            Factions.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(Summary));
            FallbackFactions.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(Summary));

            // The category name feeds the drop-downs on the Sets, Distribution and NPC pages, so
            // renaming one has to be visible there straight away.
            this.WhenAnyValue(x => x.Name).Subscribe(_ => parent.NotifyNamesChanged());
        }

        public ILinkCache? LinkCache { get; }
        public IEnumerable<Type> ClassType { get; } = new[] { typeof(IClassGetter) };
        public IEnumerable<Type> FactionType { get; } = new[] { typeof(IFactionGetter) };

        [Reactive] public string Name { get; set; } = string.Empty;

        public ObservableCollection<FormKey> Classes { get; } = new();
        public ObservableCollection<FormKey> Factions { get; } = new();
        public ObservableCollection<FormKey> FallbackFactions { get; } = new();

        public ICommand Delete { get; }

        public string Summary =>
            $"{Classes.Count} class(es), {Factions.Count} faction(s), {FallbackFactions.Count} fallback faction(s)";
    }

    /// <summary>The Categories page.</summary>
    public class VM_Categories : ViewModel
    {
        private readonly ILinkCache? _linkCache;

        public VM_Categories(ILinkCache? linkCache)
        {
            _linkCache = linkCache;

            AddCategory = ReactiveCommand.Create(() =>
            {
                var category = new VM_Category(_linkCache, this) { Name = UniqueName("New Category") };
                Categories.Add(category);
                SelectedCategory = category;
            });

            Categories.CollectionChanged += (_, _) => NotifyNamesChanged();
        }

        public void NotifyNamesChanged() => this.RaisePropertyChanged(nameof(CategoryNames));

        public ObservableCollection<VM_Category> Categories { get; } = new();
        public ObservableCollection<FormKey> IgnoredFactions { get; } = new();

        [Reactive] public VM_Category? SelectedCategory { get; set; }

        public IEnumerable<Type> FactionType { get; } = new[] { typeof(IFactionGetter) };
        public ILinkCache? LinkCache => _linkCache;

        public ICommand AddCategory { get; }

        public IEnumerable<string> CategoryNames => Categories.Select(x => x.Name).ToList();

        public void DeleteCategory(VM_Category category)
        {
            Categories.Remove(category);
            SelectedCategory = Categories.FirstOrDefault();
        }

        private string UniqueName(string seed)
        {
            var existing = Categories.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains(seed)) return seed;
            for (var i = 2; ; i++)
            {
                var candidate = seed + " " + i;
                if (!existing.Contains(candidate)) return candidate;
            }
        }

        public void Load(UTconfig model)
        {
            Categories.Clear();

            // A category exists if ANY of the three dictionaries or any set mentions it, so that
            // nothing already in a user's settings file silently disappears from the UI.
            var names = new List<string>();
            void Collect(IEnumerable<string> source)
            {
                foreach (var name in source)
                {
                    if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
                }
            }
            Collect(model.ClassDefinitions.Keys);
            Collect(model.FactionDefinitions.Keys);
            Collect(model.FallBackFactionDefinitions.Keys);
            Collect(model.Sets.Select(x => x.Category).Where(x => !string.IsNullOrWhiteSpace(x)));

            foreach (var name in names)
            {
                var category = new VM_Category(_linkCache, this) { Name = name };
                if (model.ClassDefinitions.TryGetValue(name, out var classes))
                {
                    foreach (var link in classes) category.Classes.Add(link.FormKey);
                }
                if (model.FactionDefinitions.TryGetValue(name, out var factions))
                {
                    foreach (var link in factions) category.Factions.Add(link.FormKey);
                }
                if (model.FallBackFactionDefinitions.TryGetValue(name, out var fallbacks))
                {
                    foreach (var link in fallbacks) category.FallbackFactions.Add(link.FormKey);
                }
                Categories.Add(category);
            }

            IgnoredFactions.Clear();
            foreach (var link in model.IgnoreFactionsWhenScoring) IgnoredFactions.Add(link.FormKey);

            SelectedCategory = Categories.FirstOrDefault();
        }

        public void Dump(UTconfig model)
        {
            model.ClassDefinitions = new Dictionary<string, HashSet<IFormLinkGetter<IClassGetter>>>();
            model.FactionDefinitions = new Dictionary<string, HashSet<IFormLinkGetter<IFactionGetter>>>();
            model.FallBackFactionDefinitions = new Dictionary<string, HashSet<IFormLinkGetter<IFactionGetter>>>();

            foreach (var category in Categories)
            {
                var name = category.Name.Trim();
                if (name.Length == 0) continue;

                if (category.Classes.Count > 0)
                {
                    model.ClassDefinitions[name] = category.Classes
                        .Select(x => (IFormLinkGetter<IClassGetter>)new FormLink<IClassGetter>(x)).ToHashSet();
                }

                // A fallback list is only meaningful alongside a primary entry with the same key -
                // Validator.validateSettings rejects an orphan - so the primary key is written even
                // when it holds nothing.
                if (category.Factions.Count > 0 || category.FallbackFactions.Count > 0)
                {
                    model.FactionDefinitions[name] = category.Factions
                        .Select(x => (IFormLinkGetter<IFactionGetter>)new FormLink<IFactionGetter>(x)).ToHashSet();
                }

                if (category.FallbackFactions.Count > 0)
                {
                    model.FallBackFactionDefinitions[name] = category.FallbackFactions
                        .Select(x => (IFormLinkGetter<IFactionGetter>)new FormLink<IFactionGetter>(x)).ToHashSet();
                }
            }

            model.IgnoreFactionsWhenScoring = IgnoredFactions
                .Select(x => (IFormLinkGetter<IFactionGetter>)new FormLink<IFactionGetter>(x)).ToHashSet();
        }
    }
}
