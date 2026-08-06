using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Mutagen.Bethesda.Plugins.Cache;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI
{
    /// <summary>
    /// The Underwear Sets page: the Default set plus the categorised sets NPCs are drawn from.
    /// </summary>
    public class VM_Sets : ViewModel
    {
        private readonly ILinkCache? _linkCache;

        public VM_Sets(ILinkCache? linkCache, VM_Main main)
        {
            _linkCache = linkCache;
            Main = main;
            DefaultSet = new VM_Set(linkCache, this, isDefaultSet: true);

            AddSet = ReactiveCommand.Create(() =>
            {
                var set = new VM_Set(_linkCache, this, isDefaultSet: false)
                {
                    Name = "New Set",
                    Category = Main.Categories.CategoryNames.FirstOrDefault() ?? string.Empty
                };
                Sets.Add(set);
                SelectedSet = set;
            });
        }

        public VM_Main Main { get; }

        public VM_Set DefaultSet { get; private set; }
        public ObservableCollection<VM_Set> Sets { get; } = new();

        [Reactive] public VM_Set? SelectedSet { get; set; }

        public ICommand AddSet { get; }

        public void DuplicateSet(VM_Set set)
        {
            var copy = VM_Set.FromModel(set.ToCategoryModel(), _linkCache, this, isDefaultSet: false);
            copy.Name = set.Name + " (copy)";
            copy.Category = set.Category;
            Sets.Insert(Sets.IndexOf(set) + 1, copy);
            SelectedSet = copy;
        }

        public void DeleteSet(VM_Set set)
        {
            if (set.IsDefaultSet) return;
            Sets.Remove(set);
            SelectedSet = Sets.FirstOrDefault();
        }

        public void Load(UTconfig model)
        {
            DefaultSet = VM_Set.FromModel(model.DefaultSet, _linkCache, this, isDefaultSet: true);
            this.RaisePropertyChanged(nameof(DefaultSet));

            Sets.Clear();
            foreach (var set in model.Sets)
            {
                Sets.Add(VM_Set.FromModel(set, _linkCache, this, isDefaultSet: false));
            }
            SelectedSet = Sets.FirstOrDefault();
        }

        public void Dump(UTconfig model)
        {
            model.DefaultSet = DefaultSet.ToModel();
            model.Sets = Sets.Select(x => x.ToCategoryModel()).ToList();
        }

        /// <summary>Categories that at least one set feeds. A category with definitions but no set
        /// makes the patch throw when an NPC is matched to it, so callers use this to warn.</summary>
        public HashSet<string> CategoriesInUse() =>
            Sets.Select(x => x.Category).Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet();
    }
}
