using Binder.Core.Operations;

namespace Binder.Core.Tests;

public class BatchRenameTests
{
    private const string Dir = @"C:\Docs";
    private static string P(string name) => Path.Combine(Dir, name);

    private static IReadOnlyList<RenamePlanItem> Plan(RenameRule rule, string[] names, string[]? existing = null, string[]? folders = null)
    {
        var all = new HashSet<string>(names.Select(P).Concat((existing ?? []).Select(P)), StringComparer.OrdinalIgnoreCase);
        var folderSet = new HashSet<string>((folders ?? []).Select(P), StringComparer.OrdinalIgnoreCase);
        return BatchRename.Plan(names.Select(P).ToList(), rule, all.Contains, folderSet.Contains);
    }

    [Fact]
    public void ReplaceText_ignores_case_by_default_and_keeps_extension()
    {
        var plan = Plan(new ReplaceText("IMG", "Photo", MatchCase: false), ["img_001.jpg", "IMG_002.JPG"]);
        Assert.Equal(["Photo_001.jpg", "Photo_002.JPG"], plan.Select(p => p.NewName));
        Assert.All(plan, p => Assert.Null(p.Problem));
    }

    [Fact]
    public void ReplaceText_match_case_only_replaces_exact_case()
    {
        var plan = Plan(new ReplaceText("img", "x", MatchCase: true), ["img_1.jpg", "IMG_2.jpg"]);
        Assert.Equal(["x_1.jpg", "IMG_2.jpg"], plan.Select(p => p.NewName));
    }

    [Fact]
    public void ReplaceText_cannot_touch_the_extension_of_files()
    {
        var plan = Plan(new ReplaceText(".txt", "", false), ["notes.txt"]);
        Assert.Equal("notes.txt", plan[0].NewName);
        Assert.Null(plan[0].Problem);
    }

    [Fact]
    public void Rules_work_on_the_whole_name_of_folders()
    {
        var plan = Plan(new ReplaceText(".old", "", false), ["Project.old"], folders: ["Project.old"]);
        Assert.Equal("Project", plan[0].NewName);
    }

    [Fact]
    public void AddText_before_and_after_the_name()
    {
        Assert.Equal("draft-a.txt", Plan(new AddText("draft-", AtEnd: false), ["a.txt"])[0].NewName);
        Assert.Equal("a-final.txt", Plan(new AddText("-final", AtEnd: true), ["a.txt"])[0].NewName);
        Assert.Equal("Folder.v2", Plan(new AddText(".v2", AtEnd: true), ["Folder"], folders: ["Folder"])[0].NewName);
    }

    [Fact]
    public void Format_numbers_after_or_before_and_keeps_extensions()
    {
        var after = Plan(new Format("Trip", 1, NumberAfter: true), ["x.jpg", "y.png", "z"]);
        Assert.Equal(["Trip 1.jpg", "Trip 2.png", "Trip 3"], after.Select(p => p.NewName));
        var before = Plan(new Format("Trip", 5, NumberAfter: false), ["x.jpg", "y.jpg"]);
        Assert.Equal(["5 Trip.jpg", "6 Trip.jpg"], before.Select(p => p.NewName));
    }

    [Fact]
    public void Format_zero_pads_to_the_widest_number()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"f{i}.txt").ToArray();
        var plan = Plan(new Format("Pic", 1, true), names);
        Assert.Equal("Pic 01.txt", plan[0].NewName);
        Assert.Equal("Pic 09.txt", plan[8].NewName);
        Assert.Equal("Pic 12.txt", plan[11].NewName);

        var from95 = Plan(new Format("Pic", 95, true), Enumerable.Range(0, 6).Select(i => $"g{i}").ToArray());
        Assert.Equal("Pic 095", from95[0].NewName);
        Assert.Equal("Pic 100", from95[5].NewName);
    }

    [Fact]
    public void Plan_keeps_the_given_order_and_paths()
    {
        var plan = Plan(new AddText("_", false), ["b.txt", "a.txt"]);
        Assert.Equal([P("b.txt"), P("a.txt")], plan.Select(p => p.Path));
        Assert.Equal(["b.txt", "a.txt"], plan.Select(p => p.OldName));
    }

    [Fact]
    public void Unchanged_names_have_no_problem()
    {
        var plan = Plan(new ReplaceText("zzz", "y", false), ["a.txt"]);
        Assert.Equal("a.txt", plan[0].NewName);
        Assert.Null(plan[0].Problem);
    }

    [Fact]
    public void Duplicate_new_names_are_problems()
    {
        var plan = Plan(new ReplaceText("1", "", false), ["a1.txt", "A.txt", "b.txt"]);
        Assert.NotNull(plan[0].Problem);
        Assert.Equal("a1.txt", plan[0].NewName);
        // "A.txt" is unchanged, it keeps its name; b.txt is unaffected.
        Assert.Null(plan[1].Problem);
        Assert.Null(plan[2].Problem);
    }

    [Fact]
    public void Two_items_mapping_to_the_same_new_name_are_both_problems()
    {
        var plan = Plan(new ReplaceText("x", "", false), ["ax.txt", "aX.txt"]);
        Assert.All(plan, p => Assert.NotNull(p.Problem));
        Assert.Equal(["ax.txt", "aX.txt"], plan.Select(p => p.NewName));
    }

    [Fact]
    public void Collision_with_an_existing_other_item_is_a_problem()
    {
        var plan = Plan(new ReplaceText("draft", "final", false), ["draft.txt"], existing: ["final.txt"]);
        Assert.NotNull(plan[0].Problem);
        Assert.Equal("draft.txt", plan[0].NewName);
    }

    [Fact]
    public void Collision_with_an_item_that_is_also_being_renamed_is_allowed()
    {
        // a.txt -> aa.txt targets aa.txt, which exists but is itself renamed away (to aaaa.txt).
        var plan = Plan(new ReplaceText("a", "aa", false), ["a.txt", "aa.txt"]);
        Assert.Equal(["aa.txt", "aaaa.txt"], plan.Select(p => p.NewName));
        Assert.All(plan, p => Assert.Null(p.Problem));
    }

    [Fact]
    public void Case_only_rename_is_not_a_collision_with_itself()
    {
        var plan = Plan(new ReplaceText("a", "A", MatchCase: true), ["a.txt"]);
        Assert.Equal("A.txt", plan[0].NewName);
        Assert.Null(plan[0].Problem);
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("a?")]
    [InlineData("a|b")]
    [InlineData("a/b")]
    public void Invalid_characters_are_problems(string replacement)
    {
        var plan = Plan(new ReplaceText("x", replacement, false), ["x.txt"]);
        Assert.NotNull(plan[0].Problem);
        Assert.Equal("x.txt", plan[0].NewName);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    public void Reserved_device_names_are_problems(string replacement)
    {
        var plan = Plan(new ReplaceText("x", replacement, false), ["x.txt"]);
        Assert.NotNull(plan[0].Problem);
        var folder = Plan(new ReplaceText("x", replacement, false), ["x"], folders: ["x"]);
        Assert.NotNull(folder[0].Problem);
    }

    [Fact]
    public void Empty_names_and_trailing_dot_or_space_are_problems()
    {
        Assert.NotNull(Plan(new ReplaceText("x", "", false), ["x.txt"])[0].Problem);
        Assert.NotNull(Plan(new ReplaceText("x", "   ", false), ["x"], folders: ["x"])[0].Problem);
        Assert.NotNull(Plan(new AddText(".", true), ["x"], folders: ["x"])[0].Problem);
        Assert.NotNull(Plan(new AddText(" ", true), ["x"], folders: ["x"])[0].Problem);
    }

    [Fact]
    public void A_new_name_equal_to_an_unchanged_item_is_a_duplicate()
    {
        var plan = BatchRename.Plan([P("x.txt"), P("y.txt")], new ReplaceText("y", "x", false), _ => true, _ => false);
        Assert.Null(plan[0].Problem);
        Assert.NotNull(plan[1].Problem);
    }

    [Fact]
    public void Final_names_are_unique_per_folder_but_may_repeat_across_folders()
    {
        var plan = BatchRename.Plan([P("a1"), P("a"), P("b1"), @"C:\Other\a1"], new ReplaceText("1", "", false), _ => false, _ => true);
        Assert.NotNull(plan[0].Problem);   // a1 -> a duplicates the unchanged "a"
        Assert.Null(plan[1].Problem);
        Assert.Equal("b", plan[2].NewName);
        Assert.Equal("a", plan[3].NewName); // a different folder
        Assert.Null(plan[3].Problem);
    }
}
