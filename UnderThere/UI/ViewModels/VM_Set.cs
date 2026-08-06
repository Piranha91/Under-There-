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
    /// One underwear set: the group of items an NPC receives together. Every set needs at least one
    /// item wearable by each gender the patch covers, which is what <see cref="Summary"/> surfaces.
    /// </summary>
    public class VM_Set : ViewModel
    {
        private readonly ILinkCache? _linkCache;

        public VM_Set(ILinkCache? linkCache, VM_Sets parent, bool isDefaultSet)
        {
            _linkCache = linkCache;
            Parent = parent;
            IsDefaultSet = isDefaultSet;

            AddItem = ReactiveCommand.Create(() => Items.Add(new VM_Item(_linkCache)));
            RemoveItem = ReactiveCommand.Create<VM_Item>(x => Items.Remove(x));
            Duplicate = ReactiveCommand.Create(() => Parent.DuplicateSet(this));
            Delete = ReactiveCommand.Create(() => Parent.DeleteSet(this));

            // Summary counts items by gender, so it has to follow both the collection and each
            // item's Gender - the "no item for females" mistake is exactly what it exists to catch.
            Items.CollectionChanged += (_, e) =>
            {
                foreach (var added in e.NewItems?.OfType<VM_Item>() ?? Enumerable.Empty<VM_Item>())
                {
                    added.PropertyChanged += OnItemChanged;
                }
                foreach (var removed in e.OldItems?.OfType<VM_Item>() ?? Enumerable.Empty<VM_Item>())
                {
                    removed.PropertyChanged -= OnItemChanged;
                }
                this.RaisePropertyChanged(nameof(Summary));
            };
        }

        private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(VM_Item.Gender)) this.RaisePropertyChanged(nameof(Summary));
        }

        public VM_Sets Parent { get; }

        /// <summary>The Default set is a single fixed entry rather than one of the list, so it
        /// cannot be deleted or given a category.</summary>
        public bool IsDefaultSet { get; }

        [Reactive] public string Name { get; set; } = string.Empty;
        [Reactive] public string Category { get; set; } = string.Empty;

        public ObservableCollection<VM_Item> Items { get; } = new();

        public ICommand AddItem { get; }
        public ICommand RemoveItem { get; }
        public ICommand Duplicate { get; }
        public ICommand Delete { get; }

        public string Summary
        {
            get
            {
                var male = Items.Count(x => x.Gender is GenderTarget.Male or GenderTarget.Mutual);
                var female = Items.Count(x => x.Gender is GenderTarget.Female or GenderTarget.Mutual);
                return $"{Items.Count} item(s) - {male} for males, {female} for females";
            }
        }

        public static VM_Set FromModel(UTSet model, ILinkCache? linkCache, VM_Sets parent, bool isDefaultSet)
        {
            var vm = new VM_Set(linkCache, parent, isDefaultSet)
            {
                Name = model.Name,
                Category = model is UTCategorySet categorySet ? categorySet.Category : string.Empty
            };
            foreach (var item in model.Items)
            {
                vm.Items.Add(VM_Item.FromModel(item, linkCache));
            }
            return vm;
        }

        public UTSet ToModel() => new()
        {
            Name = Name,
            Items = Items.Select(x => x.ToModel()).ToList()
        };

        public UTCategorySet ToCategoryModel() => new()
        {
            Name = Name,
            Category = Category,
            Items = Items.Select(x => x.ToModel()).ToList()
        };
    }
}
