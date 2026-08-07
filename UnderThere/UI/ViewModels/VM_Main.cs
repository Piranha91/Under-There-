using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Mutagen.Bethesda.Plugins.Cache;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI
{
    /// <summary>The pages in the left-hand navigation.</summary>
    public enum UtPage
    {
        Distribution,
        Sets,
        Categories,
        Npcs,
        Advanced
    }

    /// <summary>
    /// Root view model for the settings window: owns the pages, the loaded settings, and saving.
    /// </summary>
    public class VM_Main : ViewModel
    {
        private readonly IStateProvider _state;
        private UTconfig _model;

        public VM_Main(IStateProvider state, UTconfig model)
        {
            _state = state;
            _model = model;

            LinkCache = state.LinkCache;
            Categories = new VM_Categories(LinkCache);
            Distribution = new VM_Distribution(this);
            Sets = new VM_Sets(LinkCache, this);
            Npcs = new VM_Npcs(LinkCache, this);
            Advanced = new VM_Advanced();

            Load(model);
            DisplayedPage = Distribution;

            // The live set preview needs a game environment for meshes and textures; without one
            // the Sets page just shows no preview panel. Never let it break the settings window.
            if (state.HasEnvironment)
            {
                try
                {
                    Sets.Preview = new Preview.VM_SetPreview(state, Sets);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Set preview unavailable: " + ex);
                }
            }

            // The nav buttons bind IsChecked (not Command) so that keyboard navigation between
            // them switches the page too, rather than only leaving the button visually selected.
            this.WhenAnyValue(x => x.SelectedPage).Subscribe(page => DisplayedPage = page switch
            {
                UtPage.Sets => Sets,
                UtPage.Categories => Categories,
                UtPage.Npcs => Npcs,
                UtPage.Advanced => Advanced,
                _ => Distribution
            });

            Save = ReactiveCommand.Create(() => SaveSettings(announce: true));

            // Closing the window without pressing Save would otherwise throw the edits away, which
            // is not what "close the settings window" means to anyone.
            if (Application.Current != null)
            {
                Application.Current.Exit += (_, _) => SaveSettings(announce: false);
            }
        }

        public ILinkCache? LinkCache { get; }

        public VM_Distribution Distribution { get; }
        public VM_Sets Sets { get; }
        public VM_Categories Categories { get; }
        public VM_Npcs Npcs { get; }
        public VM_Advanced Advanced { get; }

        [Reactive] public UtPage SelectedPage { get; set; } = UtPage.Distribution;

        [Reactive] public object DisplayedPage { get; set; }

        [Reactive] public string StatusText { get; private set; } = string.Empty;

        public string SettingsPath => SettingsIO.GetSettingsPath(_state.SettingsFolder);

        public bool HasEnvironment => _state.HasEnvironment;

        public string EnvironmentWarning =>
            _state.HasEnvironment
                ? string.Empty
                : "No Skyrim SE game environment could be loaded, so the record pickers are empty. " +
                  "Everything else can still be edited. " + (_state.EnvironmentError ?? string.Empty);

        public ICommand Save { get; }

        private void Load(UTconfig model)
        {
            Distribution.Load(model);
            Categories.Load(model);
            Sets.Load(model);
            Npcs.Load(model);
            Advanced.Load(model);
        }

        private void SaveSettings(bool announce)
        {
            try
            {
                Distribution.Dump(_model);
                Categories.Dump(_model);
                Sets.Dump(_model);
                Npcs.Dump(_model);
                Advanced.Dump(_model);

                SettingsIO.Save(_model, _state.SettingsFolder);
                StatusText = "Saved to " + SettingsPath;

                if (announce)
                {
                    var problems = Validate();
                    if (problems.Count > 0)
                    {
                        MessageBox.Show(
                            "Settings saved to " + SettingsPath + Environment.NewLine + Environment.NewLine +
                            "The following will stop the patch from running or change it in a way you may not expect:" +
                            Environment.NewLine + Environment.NewLine +
                            string.Join(Environment.NewLine, problems.Select(x => " - " + x)),
                            "Under There", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else
                    {
                        MessageBox.Show("Settings saved to " + SettingsPath, "Under There",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                StatusText = "Could not save: " + ex.Message;
                if (announce)
                {
                    MessageBox.Show("Could not save settings." + Environment.NewLine + ex, "Under There",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        /// <summary>
        /// The cross-page consistency checks the patch itself only discovers once it is running -
        /// worth catching in the editor, where they can actually be fixed.
        /// </summary>
        public List<string> Validate()
        {
            var problems = new List<string>();

            if (Distribution.PatchMales &&
                !Sets.DefaultSet.Items.Any(x => x.Gender is GenderTarget.Male or GenderTarget.Mutual))
            {
                problems.Add("Patch Males is on but the Default set has no item for males.");
            }
            if (Distribution.PatchFemales &&
                !Sets.DefaultSet.Items.Any(x => x.Gender is GenderTarget.Female or GenderTarget.Mutual))
            {
                problems.Add("Patch Females is on but the Default set has no item for females.");
            }

            var setCategories = Sets.CategoriesInUse();
            foreach (var category in Categories.Categories)
            {
                var name = category.Name.Trim();
                if (name.Length == 0)
                {
                    problems.Add("A category has no name; it will be dropped when saving.");
                    continue;
                }
                var hasDefinitions = category.Classes.Count > 0 || category.Factions.Count > 0 ||
                                     category.FallbackFactions.Count > 0;
                if (hasDefinitions && !setCategories.Contains(name))
                {
                    problems.Add($"Category \"{name}\" has class/faction definitions but no underwear set is " +
                                 "assigned to it - an NPC matched to it would abort the patch.");
                }
            }

            foreach (var set in Sets.Sets)
            {
                if (string.IsNullOrWhiteSpace(set.Category))
                {
                    problems.Add($"Set \"{set.Name}\" has no category.");
                }
                if (set.Items.Count == 0)
                {
                    problems.Add($"Set \"{set.Name}\" has no items.");
                }
            }

            var setNames = Sets.Sets.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            var categoryNames = Categories.Categories.Select(x => x.Name.Trim()).ToHashSet(StringComparer.Ordinal);
            foreach (var assignment in Npcs.Assignments)
            {
                var label = string.IsNullOrWhiteSpace(assignment.Name) ? assignment.Record.ToString() : assignment.Name;
                if (assignment.Type == NpcAssignmentType.Set && !setNames.Contains(assignment.AssignmentSet))
                {
                    problems.Add($"NPC override \"{label}\" points at set \"{assignment.AssignmentSet}\", which does not exist.");
                }
                if (assignment.Type == NpcAssignmentType.Group && !categoryNames.Contains(assignment.AssignmentGroup))
                {
                    problems.Add($"NPC override \"{label}\" points at category \"{assignment.AssignmentGroup}\", which does not exist.");
                }
            }

            var fallbackQuality = Distribution.QualityForNoAssignment?.Trim() ?? string.Empty;
            if (fallbackQuality.Length > 0 && !setCategories.Contains(fallbackQuality))
            {
                problems.Add($"\"Category for unmatched NPCs\" is \"{fallbackQuality}\", which no underwear set feeds.");
            }

            return problems;
        }
    }
}
