using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace UnderThere.UI
{
    /// <summary>A single biped object slot in <see cref="VM_SlotSelector"/>.</summary>
    public class VM_Slot : ViewModel
    {
        public VM_Slot(int number, string name, VM_SlotSelector parent)
        {
            Number = number;
            Name = name;
            _parent = parent;
        }

        private readonly VM_SlotSelector _parent;

        public int Number { get; }
        public string Name { get; }
        public string Label => Number + " - " + Name;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                this.RaiseAndSetIfChanged(ref _isSelected, value);
                _parent.NotifySelectionChanged();
            }
        }
    }

    /// <summary>
    /// Picks the biped object slots an item occupies. Backed by the plain
    /// <c>List&lt;int&gt;</c> the settings file stores, but presented as the same numbered grid
    /// xEdit and the Creation Kit show, because "slot 49" is how everyone talks about this and
    /// typing raw numbers into a list is where the old settings files went wrong.
    /// </summary>
    public class VM_SlotSelector : ViewModel
    {
        /// <summary>The slots Under There can write. <see cref="Auxil.MapIntToSlot"/> covers
        /// 30-59; 60 and 61 exist in the record format but have no mapping and are left out
        /// rather than silently throwing at patch time.</summary>
        private static readonly (int Number, string Name)[] AllSlots =
        {
            (30, "Head"), (31, "Hair"), (32, "Body"), (33, "Hands"), (34, "Forearms"),
            (35, "Amulet"), (36, "Ring"), (37, "Feet"), (38, "Calves"), (39, "Shield"),
            (40, "Tail"), (41, "Long Hair"), (42, "Circlet"), (43, "Ears"), (44, "Face / Mouth"),
            (45, "Neck"), (46, "Chest (primary)"), (47, "Back"), (48, "Misc / FX01"),
            (49, "Pelvis (primary) - usual underwear bottom"), (50, "Decapitated Head"),
            (51, "Decapitate"), (52, "Pelvis (secondary) - SOS schlong"), (53, "Leg (primary)"),
            (54, "Leg (secondary)"), (55, "Face (alternate)"),
            (56, "Chest (secondary) - usual underwear top"), (57, "Shoulder"),
            (58, "Arm (secondary)"), (59, "Arm (primary)")
        };

        private bool _suppress;

        public VM_SlotSelector()
        {
            Slots = new ObservableCollection<VM_Slot>(AllSlots.Select(x => new VM_Slot(x.Number, x.Name, this)));
        }

        public ObservableCollection<VM_Slot> Slots { get; }

        /// <summary>"Unchanged" reads better than "empty" here: leaving every box clear means the
        /// item keeps the slots its own mod gave it, which is a real and common choice.</summary>
        [Reactive]
        public string Summary { get; private set; } = "Unchanged (keeps the item's own slots)";

        /// <summary>Expander.Header is typed <c>object</c>, so a StringFormat on the binding is
        /// ignored - the prefix has to be part of the bound value.</summary>
        [Reactive]
        public string Header { get; private set; } = "Equipment slots: Unchanged (keeps the item's own slots)";

        public void Load(IEnumerable<int> selected)
        {
            _suppress = true;
            var wanted = selected.ToHashSet();
            foreach (var slot in Slots)
            {
                slot.IsSelected = wanted.Contains(slot.Number);
            }
            _suppress = false;
            NotifySelectionChanged();
        }

        public List<int> Dump() => Slots.Where(x => x.IsSelected).Select(x => x.Number).OrderBy(x => x).ToList();

        public void NotifySelectionChanged()
        {
            if (_suppress) return;
            var chosen = Dump();
            Summary = chosen.Count == 0
                ? "Unchanged (keeps the item's own slots)"
                : string.Join(", ", chosen);
            Header = "Equipment slots: " + Summary;
        }
    }
}
