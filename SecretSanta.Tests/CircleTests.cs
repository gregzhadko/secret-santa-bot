namespace SecretSanta.Tests;

public class CircleTests
{
    // 4 couples and a single: families 0..3 have two people, family 4 one.
    private static readonly (long Id, int Family)[] Group =
        [(1, 0), (2, 0), (3, 1), (4, 1), (5, 2), (6, 2), (7, 3), (8, 3), (9, 4)];

    private static int FamilyOf(long id) => Group.First(m => m.Id == id).Family;

    [Test]
    public void Build_PutsEveryoneOnce_AndNoFamilyNeighbours([Range(0, 199)] int seed)
    {
        var circle = Circle.Build(Group, new Random(seed));

        Assert.That(circle, Is.Not.Null);
        Assert.That(circle, Is.EquivalentTo(Group.Select(m => m.Id)));
        Assert.That(Circle.IsValid(circle!.Select(FamilyOf).ToList()), Is.True);
    }

    [Test]
    public void Build_IsRandom()
    {
        var circles = Enumerable.Range(0, 50).Select(s => string.Join(",", Circle.Build(Group, new Random(s))!)).ToHashSet();
        Assert.That(circles.Count, Is.GreaterThan(40));
    }

    [Test]
    public void Build_ReturnsNull_WhenImpossible()
    {
        Assert.That(Circle.Build([(1, 0)], new Random(1)), Is.Null);
        Assert.That(Circle.Build([(1, 0), (2, 0)], new Random(1)), Is.Null);
        Assert.That(Circle.Build([(1, 0), (2, 0), (3, 0), (4, 1)], new Random(1)), Is.Null);
    }

    [Test]
    public void Remove_GiverTakesTheRecipient()
    {
        var circle = new List<long> { 1, 3, 5, 2, 4 };
        var giver = Circle.Remove(circle, 5, FamilyOf);

        Assert.That(giver, Is.EqualTo(3));
        Assert.That(circle, Is.EqualTo(new long[] { 1, 3, 2, 4 }));
    }

    [Test]
    public void Remove_Refuses_WhenGiverAndRecipientAreOneFamily()
    {
        var circle = new List<long> { 1, 3, 2, 4 };
        Assert.That(Circle.Remove(circle, 3, FamilyOf), Is.Null);
        Assert.That(circle, Is.EqualTo(new long[] { 1, 3, 2, 4 }));
    }

    [Test]
    public void Insert_KeepsFamiliesApart([Range(0, 49)] int seed)
    {
        var circle = new List<long> { 1, 3, 5, 2, 4, 6 };
        var giver = Circle.Insert(circle, 7, FamilyOf, new Random(seed));
        Assert.That(giver, Is.Not.Null);
        Assert.That(circle[(circle.IndexOf(7) - 1 + circle.Count) % circle.Count], Is.EqualTo(giver));

        Assert.That(Circle.Insert(circle, 8, FamilyOf, new Random(seed + 1000)), Is.Not.Null);
        Assert.That(circle, Has.Count.EqualTo(8));
        Assert.That(Circle.IsValid(circle.Select(FamilyOf).ToList()), Is.True);
    }
}
