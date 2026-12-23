namespace HusnexaDisk.Core.Changes;

/// <summary>The short answer after a scan: how much more is there than before, and where most of it went.</summary>
/// <param name="Place">null when the growth is spread over many places.</param>
public sealed record Growth(SnapshotInfo Since, long Difference, string? Place, long PlaceDifference)
{
    /// <summary>A scan from a moment ago explains nothing.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromHours(20);
    private const long WorthSaying = 100L << 20;

    /// <summary>The newest scan of another day; one made with the same rights if there is one, because an administrator sees more.</summary>
    public static SnapshotInfo? Choose(IEnumerable<SnapshotInfo> newestFirst, bool fast, DateTime now) =>
        newestFirst.FirstOrDefault(i => i.Fast == fast && now - i.Time >= MinimumAge);

    /// <summary>null when hardly anything changed.</summary>
    public static Growth? From(SnapshotInfo since, ChangeNode top)
    {
        if (Math.Abs(top.Difference) < WorthSaying) return null;
        var place = top;
        // Goes down as long as one part explains most of what came on top.
        while (top.Difference > 0 && place.Children.MaxBy(c => c.Difference) is { } next && next.Difference >= 0.5 * place.Difference) place = next;
        return new(since, top.Difference, place == top ? null : place.FullPath, place.Difference);
    }
}
