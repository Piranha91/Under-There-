using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI
{
    /// <summary>
    /// The Distribution page: how a set is chosen for an NPC, and which NPCs are in scope at all.
    /// </summary>
    public class VM_Distribution : ViewModel
    {
        public VM_Distribution(VM_Main main) => Main = main;

        public VM_Main Main { get; }

        [Reactive] public AssignmentMode AssignmentMode { get; set; } = AssignmentMode.Faction;
        [Reactive] public OutfitAssignmentMode OutfitAssignmentMode { get; set; } = OutfitAssignmentMode.Record;
        [Reactive] public string QualityForNoAssignment { get; set; } = UTconfig.Medium;

        [Reactive] public bool PatchMales { get; set; } = true;
        [Reactive] public bool PatchFemales { get; set; } = true;
        [Reactive] public bool PatchNakedNpcs { get; set; } = true;
        [Reactive] public bool PatchSummonedNpcs { get; set; }
        [Reactive] public bool PatchGhosts { get; set; } = true;
        [Reactive] public bool MakeItemsEquippable { get; set; } = true;

        public void Load(UTconfig model)
        {
            AssignmentMode = model.AssignmentMode;
            OutfitAssignmentMode = model.OutfitAssignmentMode;
            QualityForNoAssignment = model.QualityForNoAssignment;
            PatchMales = model.PatchMales;
            PatchFemales = model.PatchFemales;
            PatchNakedNpcs = model.PatchNakedNpcs;
            PatchSummonedNpcs = model.PatchSummonedNpcs;
            PatchGhosts = model.PatchGhosts;
            MakeItemsEquippable = model.MakeItemsEquippable;
        }

        public void Dump(UTconfig model)
        {
            model.AssignmentMode = AssignmentMode;
            model.OutfitAssignmentMode = OutfitAssignmentMode;
            model.QualityForNoAssignment = QualityForNoAssignment ?? string.Empty;
            model.PatchMales = PatchMales;
            model.PatchFemales = PatchFemales;
            model.PatchNakedNpcs = PatchNakedNpcs;
            model.PatchSummonedNpcs = PatchSummonedNpcs;
            model.PatchGhosts = PatchGhosts;
            model.MakeItemsEquippable = MakeItemsEquippable;
        }
    }
}
