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
    /// <summary>One "From" -&gt; "To" mesh partition override on an item.</summary>
    public class VM_PartitionRemap : ViewModel
    {
        [Reactive] public int From { get; set; }
        [Reactive] public int To { get; set; }
    }

    /// <summary>One armor record imported as an underwear item.</summary>
    public class VM_Item : ViewModel
    {
        public VM_Item(ILinkCache? linkCache)
        {
            LinkCache = linkCache;
            AddPartitionOverride = ReactiveCommand.Create(() => PartitionOverrides.Add(new VM_PartitionRemap()));
            RemovePartitionOverride = ReactiveCommand.Create<VM_PartitionRemap>(x => PartitionOverrides.Remove(x));
        }

        public ILinkCache? LinkCache { get; }
        public IEnumerable<Type> ArmorType { get; } = new[] { typeof(IArmorGetter) };

        [Reactive] public FormKey Record { get; set; }
        [Reactive] public string DispName { get; set; } = string.Empty;
        [Reactive] public GenderTarget Gender { get; set; } = GenderTarget.Mutual;
        [Reactive] public bool IsBottom { get; set; }
        [Reactive] public string Weight { get; set; } = string.Empty;
        [Reactive] public string Value { get; set; } = string.Empty;

        public VM_SlotSelector Slots { get; } = new();
        public ObservableCollection<VM_PartitionRemap> PartitionOverrides { get; } = new();

        public ICommand AddPartitionOverride { get; }
        public ICommand RemovePartitionOverride { get; }

        public static VM_Item FromModel(UTitem model, ILinkCache? linkCache)
        {
            var vm = new VM_Item(linkCache)
            {
                Record = model.Record.FormKey,
                DispName = model.DispName,
                Gender = model.Gender,
                IsBottom = model.IsBottom,
                Weight = model.Weight,
                Value = model.Value
            };
            vm.Slots.Load(model.Slots);
            foreach (var over in model.PartitionOverrides)
            {
                vm.PartitionOverrides.Add(new VM_PartitionRemap { From = over.From, To = over.To });
            }
            return vm;
        }

        public UTitem ToModel() => new()
        {
            Record = new FormLink<IArmorGetter>(Record),
            DispName = DispName,
            Gender = Gender,
            IsBottom = IsBottom,
            Weight = Weight,
            Value = Value,
            Slots = Slots.Dump(),
            PartitionOverrides = PartitionOverrides
                .Where(x => x.From > 0)
                .Select(x => new UTPartitionRemap { From = x.From, To = x.To })
                .ToList()
        };
    }
}
