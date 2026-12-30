using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class TrailTests
{
    private static Trail<string> Create(params string[] items)
    {
        var trail = new Trail<string>();
        foreach (var item in items) trail.Visit(item);
        return trail;
    }

    [Fact]
    public void Starts_empty()
    {
        var trail = Create();
        Assert.Null(trail.Current);
        Assert.False(trail.CanGoBack || trail.CanGoForward);
        Assert.Null(trail.GoBack());
        Assert.Null(trail.GoForward());
    }

    [Fact]
    public void Goes_back_and_forward()
    {
        var trail = Create("a", "b", "c");
        Assert.Equal("b", trail.GoBack());
        Assert.Equal("a", trail.GoBack());
        Assert.False(trail.CanGoBack);
        Assert.Equal("b", trail.GoForward());
        Assert.Equal("c", trail.GoForward());
        Assert.False(trail.CanGoForward);
    }

    [Fact]
    public void A_new_visit_drops_what_was_forward()
    {
        var trail = Create("a", "b", "c");
        trail.GoBack();
        trail.Visit("d");
        Assert.False(trail.CanGoForward);
        Assert.Equal("b", trail.GoBack());
    }

    [Fact]
    public void Replacing_keeps_what_is_around_it()
    {
        var trail = Create("a", "b", "c");
        trail.GoBack();
        trail.Replace("B");
        Assert.Equal("B", trail.Current);
        Assert.Equal("c", trail.GoForward());
    }
}
