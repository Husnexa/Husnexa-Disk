using HusnexaDisk.Core;

namespace HusnexaDisk.Tests;

public class TrailTests
{
    private static Trail<string> Been(params string[] places)
    {
        var t = new Trail<string>();
        foreach (string p in places) t.Visit(p);
        return t;
    }

    [Fact]
    public void Goes_back_and_forward()
    {
        var t = Been("map", "large", "clean");
        Assert.False(t.CanGoForward);
        Assert.Equal("large", t.Back());
        Assert.Equal("map", t.Back());
        Assert.False(t.CanGoBack);
        Assert.Equal("large", t.Forward());
        Assert.True(t.CanGoForward);
    }

    [Fact]
    public void A_new_place_forgets_what_lay_ahead_and_the_same_place_does_not()
    {
        var t = Been("map", "large", "clean");
        t.Back();
        t.Visit("large");
        Assert.True(t.CanGoForward);
        t.Visit("undo");
        Assert.False(t.CanGoForward);
        Assert.Equal("large", t.Back());
    }

    [Fact]
    public void Places_that_are_gone_are_skipped_without_repetitions()
    {
        var t = Been("map", "gone", "map", "large");
        t.Keep(p => p != "gone");
        Assert.Equal("map", t.Back());
        Assert.False(t.CanGoBack);
        t.Keep(_ => false);
        Assert.False(t.CanGoBack || t.CanGoForward);
        t.Visit("large");
        Assert.False(t.CanGoBack);
    }

    [Fact]
    public void Remembers_a_limited_number()
    {
        var t = Been([.. Enumerable.Range(0, 500).Select(i => i.ToString())]);
        int steps = 0;
        while (t.CanGoBack) { t.Back(); steps++; }
        Assert.Equal(99, steps);
    }
}
