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
    /// <summary>One entry in the "specific NPCs" list: this NPC gets this set, or this category.</summary>
    public class VM_NpcAssignment : ViewModel
    {
        public VM_NpcAssignment(ILinkCache? linkCache, VM_Npcs parent)
        {
            LinkCache = linkCache;
            Parent = parent;
            Delete = ReactiveCommand.Create(() => parent.Assignments.Remove(this));
        }

        public ILinkCache? LinkCache { get; }
        public VM_Npcs Parent { get; }
        public IEnumerable<Type> NpcType { get; } = new[] { typeof(INpcGetter) };

        [Reactive] public string Name { get; set; } = string.Empty;
        [Reactive] public FormKey Record { get; set; }
        [Reactive] public NpcAssignmentType Type { get; set; } = NpcAssignmentType.Set;
        [Reactive] public string AssignmentSet { get; set; } = string.Empty;
        [Reactive] public string AssignmentGroup { get; set; } = string.Empty;

        public ICommand Delete { get; }

        public static VM_NpcAssignment FromModel(NPCassignment model, ILinkCache? linkCache, VM_Npcs parent) => new(linkCache, parent)
        {
            Name = model.Name,
            Record = model.Record.FormKey,
            Type = model.Type,
            AssignmentSet = model.AssignmentSet,
            AssignmentGroup = model.AssignmentGroup
        };

        public NPCassignment ToModel() => new()
        {
            Name = Name,
            Record = new FormLink<INpcGetter>(Record),
            Type = Type,
            AssignmentSet = AssignmentSet,
            AssignmentGroup = AssignmentGroup
        };
    }

    /// <summary>
    /// The NPCs page: which races the patcher touches, per-NPC overrides, and the block lists.
    /// </summary>
    public class VM_Npcs : ViewModel
    {
        private readonly ILinkCache? _linkCache;

        public VM_Npcs(ILinkCache? linkCache, VM_Main main)
        {
            _linkCache = linkCache;
            Main = main;
            AddAssignment = ReactiveCommand.Create(() => Assignments.Add(new VM_NpcAssignment(_linkCache, this)));
        }

        public VM_Main Main { get; }
        public ILinkCache? LinkCache => _linkCache;

        public IEnumerable<Type> RaceType { get; } = new[] { typeof(IRaceGetter) };
        public IEnumerable<Type> NpcType { get; } = new[] { typeof(INpcGetter) };
        public IEnumerable<Type> FactionType { get; } = new[] { typeof(IFactionGetter) };
        public IEnumerable<Type> ArmorAddonType { get; } = new[] { typeof(IArmorAddonGetter) };

        public ObservableCollection<FormKey> PatchableRaces { get; } = new();
        public ObservableCollection<FormKey> NonPatchableRaces { get; } = new();
        public ObservableCollection<FormKey> BlockedNpcs { get; } = new();
        public ObservableCollection<FormKey> BlockedFactions { get; } = new();
        public ObservableCollection<FormKey> BlockedArmature { get; } = new();
        public ObservableCollection<VM_NpcAssignment> Assignments { get; } = new();

        public ICommand AddAssignment { get; }

        public void Load(UTconfig model)
        {
            Fill(PatchableRaces, model.PatchableRaces.Select(x => x.FormKey));
            Fill(NonPatchableRaces, model.NonPatchableRaces.Select(x => x.FormKey));
            Fill(BlockedNpcs, model.BlockedNpcs.Select(x => x.FormKey));
            Fill(BlockedFactions, model.BlockedFactions.Select(x => x.FormKey));
            Fill(BlockedArmature, model.BlockedArmature.Select(x => x.FormKey));

            Assignments.Clear();
            foreach (var assignment in model.SpecificNpcs)
            {
                Assignments.Add(VM_NpcAssignment.FromModel(assignment, _linkCache, this));
            }
        }

        public void Dump(UTconfig model)
        {
            model.PatchableRaces = PatchableRaces.Select(x => new FormLink<IRaceGetter>(x)).ToHashSet();
            model.NonPatchableRaces = NonPatchableRaces.Select(x => new FormLink<IRaceGetter>(x)).ToHashSet();
            model.BlockedNpcs = BlockedNpcs.Select(x => (IFormLinkGetter<INpcGetter>)new FormLink<INpcGetter>(x)).ToHashSet();
            model.BlockedFactions = BlockedFactions.Select(x => (IFormLinkGetter<IFactionGetter>)new FormLink<IFactionGetter>(x)).ToHashSet();
            model.BlockedArmature = BlockedArmature.Select(x => (IFormLinkGetter<IArmorAddonGetter>)new FormLink<IArmorAddonGetter>(x)).ToHashSet();
            model.SpecificNpcs = Assignments.Select(x => x.ToModel()).ToList();
        }

        private static void Fill(ObservableCollection<FormKey> target, IEnumerable<FormKey> source)
        {
            target.Clear();
            foreach (var key in source) target.Add(key);
        }
    }
}
