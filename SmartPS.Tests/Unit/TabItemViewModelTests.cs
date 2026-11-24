using SmartPS.Models.Navigation;
using SmartPS.ViewModels;
using SmartPS.ViewModels.Dashboard;

namespace SmartPS.Tests.Unit;

public class TabItemViewModelTests
{
    private sealed class DummyViewModel : ViewModelBase { }

    [Fact]
    public void Exposes_item_and_content()
    {
        var item = new NavigationMenuItem { Id = NavigationItemType.Reports };
        var content = new DummyViewModel();
        var tab = new TabItemViewModel(item, content);
        Assert.Same(item, tab.Item);
        Assert.Same(content, tab.Content);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new TabItemViewModel(null!, new DummyViewModel()));
        Assert.Throws<ArgumentNullException>(() => new TabItemViewModel(new NavigationMenuItem(), null!));
    }

    [Fact]
    public void NavigationMenuItem_raises_PropertyChanged_only_on_real_change()
    {
        var item = new NavigationMenuItem();
        var raised = new List<string?>();
        item.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        item.Title = "A";
        item.Title = "A";
        item.IsSelected = true;
        item.BadgeText = "3";
        Assert.Equal(new[] { "Title", "IsSelected", "BadgeText" }, raised);
    }

    [Theory]
    [InlineData(1, "Ctrl+1")]
    [InlineData(9, "Ctrl+9")]
    public void Shortcut_text_is_built_from_digit(int digit, string expected)
    {
        Assert.Equal(expected, new NavigationMenuItem { ShortcutDigit = digit }.ShortcutText);
    }

    [Fact]
    public void Shortcut_text_is_empty_without_digit()
    {
        Assert.Equal(string.Empty, new NavigationMenuItem().ShortcutText);
    }
}
