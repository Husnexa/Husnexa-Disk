namespace HusnexaDisk.Core;

/// <summary>The places a user has been to, with one step back and one forward, as in Explorer.</summary>
public sealed class Trail<T> where T : IEquatable<T>
{
    private const int Most = 100;
    private readonly List<T> _places = [];
    private int _at = -1;

    public bool CanGoBack => _at > 0;
    public bool CanGoForward => _at < _places.Count - 1;

    /// <summary>A new place. What lay ahead is forgotten; staying at the same place changes nothing.</summary>
    public void Visit(T place)
    {
        if (_at >= 0 && _places[_at].Equals(place)) return;
        _places.RemoveRange(_at + 1, _places.Count - _at - 1);
        _places.Add(place);
        if (_places.Count > Most) _places.RemoveAt(0);
        _at = _places.Count - 1;
    }

    public T Back() => _places[--_at];
    public T Forward() => _places[++_at];

    /// <summary>Forgets places that no longer exist, and the repetitions this leaves.</summary>
    public void Keep(Predicate<T> exists)
    {
        var kept = new List<T>();
        int at = -1;
        for (int i = 0; i < _places.Count; i++)
        {
            if (exists(_places[i]) && (kept.Count == 0 || !kept[^1].Equals(_places[i]))) kept.Add(_places[i]);
            if (i == _at) at = kept.Count - 1;
        }
        _places.Clear();
        _places.AddRange(kept);
        _at = kept.Count == 0 ? -1 : Math.Max(at, 0);
    }
}
