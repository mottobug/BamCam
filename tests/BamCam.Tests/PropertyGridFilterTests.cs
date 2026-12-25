using BamCam.App.Controls;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;

namespace BamCam.Tests;

[Collection(GlobalLibrariesCollection.Name)]
public class PropertyGridFilterTests
{
    private static PropertyGrid Grid(PropertyViewSettings view, object target) => new() { ViewSettings = () => view, SelectedObject = target };

    [Fact]
    public void A_group_folds_up_for_all_operations_and_opens_again()
    {
        var view = new PropertyViewSettings();
        var grid = Grid(view, new PocketOp());
        var changes = 0;
        grid.ViewSettingsChanged += (_, _) => changes++;
        var all = grid.ShownKeys.ToList();
        Assert.Contains("LeadInMove", all);
        grid.ToggleGroup("Lead Moves");
        Assert.True(grid.IsClosed("Lead Moves"));
        Assert.DoesNotContain("LeadInMove", grid.ShownKeys);
        Assert.Contains("TargetDepth", grid.ShownKeys);
        grid.SelectedObject = new ProfileOp();
        Assert.DoesNotContain("LeadInMove", grid.ShownKeys);
        grid.SelectedObject = new PocketOp();
        grid.ToggleGroup("Lead Moves");
        Assert.Equal(all, grid.ShownKeys);
        Assert.Equal(2, changes);
        Assert.Empty(view.ClosedGroups);
    }

    [Fact]
    public void Operations_and_other_objects_have_their_own_closed_groups()
    {
        var grid = Grid(new(), new PocketOp());
        grid.ToggleGroup("General");
        Assert.DoesNotContain("Name", grid.ShownKeys);
        grid.SelectedObject = new CircleEntity { Diameter = 5 };
        Assert.False(grid.IsClosed("General"));
        Assert.Contains("Diameter", grid.ShownKeys);
    }

    [Fact]
    public void A_dialog_without_settings_folds_its_groups_too()
    {
        var grid = new PropertyGrid { SelectedObject = new PocketOp() };
        grid.ToggleGroup("Lead Moves");
        Assert.DoesNotContain("LeadInMove", grid.ShownKeys);
        Assert.False(grid.SearchShown);
    }

    [Fact]
    public void The_search_finds_values_of_closed_groups_and_members_of_composite_ones()
    {
        var grid = Grid(new() { SearchAndHelp = true }, new PocketOp());
        grid.ToggleGroup("Options");
        grid.SearchText = "crossover";
        Assert.Equal(["MaxCrossoverDistance"], grid.ShownKeys);
        grid.SearchText = "feedrate cut";
        Assert.Contains("CutFeedrate", grid.ShownKeys);
        Assert.DoesNotContain("PlungeFeedrate", grid.ShownKeys);
        grid.SearchText = "spiral angle";
        Assert.Contains("LeadInMove.SpiralAngle", grid.ShownKeys);
        grid.SearchText = "no such value";
        Assert.Empty(grid.ShownKeys);
        grid.SearchText = "";
        Assert.Contains("TargetDepth", grid.ShownKeys);
        Assert.DoesNotContain("MaxCrossoverDistance", grid.ShownKeys);
    }

    [Fact]
    public void The_search_field_is_hidden_at_first_and_hiding_it_ends_a_search()
    {
        var view = new PropertyViewSettings();
        var grid = Grid(view, new PocketOp());
        Assert.False(grid.SearchShown);
        grid.ShowHelp(true);
        Assert.True(grid.SearchShown && view.SearchAndHelp);
        grid.SearchText = "crossover";
        grid.ShowHelp(false);
        Assert.False(grid.SearchShown || view.SearchAndHelp);
        Assert.Contains("TargetDepth", grid.ShownKeys);
    }

    [Fact]
    public void The_view_is_kept_in_the_settings()
    {
        var file = Path.Combine(Path.GetTempPath(), $"bamcam-view-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings();
            settings.PropertyView.SearchAndHelp = true;
            settings.PropertyView.ClosedGroups.Add("G-Code");
            settings.Save(file);
            var loaded = AppSettings.Load(file, out _);
            Assert.True(loaded.PropertyView.SearchAndHelp);
            Assert.Equal(["G-Code"], loaded.PropertyView.ClosedGroups);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
