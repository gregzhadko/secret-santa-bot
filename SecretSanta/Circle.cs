namespace SecretSanta;

/// <summary>
/// The draw is one circle: each person gives to the next one. Neighbours in the circle never share a family,
/// so spouses never give to each other in either direction.
/// </summary>
public static class Circle
{
    /// <summary>Random circle over all members, or null if no valid circle exists.</summary>
    public static List<long>? Build(IReadOnlyList<(long Id, int Family)> members, Random rng)
    {
        if (members.Count < 2) return null;
        var largestFamily = members.GroupBy(m => m.Family).Max(g => g.Count());
        if (largestFamily * 2 > members.Count) return null;

        var order = members.ToArray();
        // Rejection sampling: a uniformly random valid circle. For couples-only groups about a third of shuffles pass.
        for (var attempt = 0; attempt < 100_000; attempt++)
        {
            rng.Shuffle(order);
            if (IsValid(order.Select(m => m.Family).ToArray()))
                return order.Select(m => m.Id).ToList();
        }

        return null;
    }

    /// <summary>
    /// Cuts <paramref name="id"/> out: its giver now gives to its recipient. Returns that giver,
    /// or null (circle unchanged) when the giver and the recipient are one family or too few people are left.
    /// </summary>
    public static long? Remove(List<long> circle, long id, Func<long, int> familyOf)
    {
        var i = circle.IndexOf(id);
        if (i < 0 || circle.Count < 3) return null;
        var giver = circle[(i - 1 + circle.Count) % circle.Count];
        var recipient = circle[(i + 1) % circle.Count];
        if (familyOf(giver) == familyOf(recipient)) return null;
        circle.RemoveAt(i);
        return giver;
    }

    /// <summary>
    /// Puts <paramref name="id"/> between a random giver and its recipient, neither of them from its family.
    /// Returns that giver (now giving to <paramref name="id"/>), or null when there is no such place.
    /// </summary>
    public static long? Insert(List<long> circle, long id, Func<long, int> familyOf, Random rng)
    {
        var family = familyOf(id);
        var places = Enumerable.Range(0, circle.Count)
            .Where(i => familyOf(circle[i]) != family && familyOf(circle[(i + 1) % circle.Count]) != family)
            .ToArray();
        if (places.Length == 0) return null;
        var at = places[rng.Next(places.Length)];
        circle.Insert(at + 1, id);
        return circle[at];
    }

    public static bool IsValid(IReadOnlyList<int> families)
    {
        if (families.Count < 2) return false;
        for (var i = 0; i < families.Count; i++)
            if (families[i] == families[(i + 1) % families.Count])
                return false;
        return true;
    }
}
