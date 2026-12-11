namespace SecretSanta.Tests;

public class GameTests
{
    private static readonly Sender Admin = new(100, "GregZhadko", "Гриша");
    private static readonly Sender Lena = new(6, "lena", "Лена");
    private static readonly Sender Masha = new(1, "masha", "Маша");
    private static readonly Sender Petya = new(2, "petya", "Петя");
    private static readonly Sender Anya = new(3, "anya", "Аня");
    private static readonly Sender Kolya = new(4, "kolya", "Коля");
    private static readonly Sender Solo = new(5, "solo", "Соло");
    private static readonly Sender[] Everyone = [Admin, Lena, Masha, Petya, Anya, Kolya, Solo];

    private static readonly Dictionary<long, long> Spouse = new() { [100] = 6, [6] = 100, [1] = 2, [2] = 1, [3] = 4, [4] = 3 };

    private Game _game = null!;
    private List<Outgoing> _sent = null!;

    [SetUp]
    public void SetUp()
    {
        _game = new Game(new State(), "@gregzhadko", new Random(42));
        _sent = [];
        Text(Admin, "/start");
        Text(Admin, "/add @gregzhadko @lena");
        Text(Admin, "/add @Masha @petya");
        Text(Admin, "/add anya @kolya");
        Text(Admin, "/add @solo");
    }

    private List<Outgoing> Text(Sender s, string text) => Deliver(_game.OnText(s, text));
    private List<Outgoing> Click(Sender s, string data) => Deliver(_game.OnCallback(s, data));

    // Same as Program: send the replies, then pending assignments, marking each delivered.
    private List<Outgoing> Deliver(List<Outgoing> outs)
    {
        var pending = _game.PendingDeliveries();
        foreach (var p in pending) _game.MarkDelivered(p.Delivers!.Value);
        var all = outs.Concat(pending).ToList();
        _sent.AddRange(all);
        return all;
    }

    private void JoinAll(params Sender[] people)
    {
        foreach (var p in people)
        {
            Text(p, "/start");
            Click(p, "join");
        }
    }

    private Dictionary<long, Person> Assignments() =>
        Everyone.Select(s => s.UserId)
            .Where(id => _game.State.Circle!.Contains(id))
            .ToDictionary(id => id, id =>
            {
                var c = _game.State.Circle!;
                var recipientId = c[(c.IndexOf(id) + 1) % c.Count];
                return _game.State.People.Single(p => p.UserId == recipientId);
            });

    [Test]
    public void Stranger_IsRejected_AndAdminIsTold()
    {
        var outs = Text(new Sender(999, "stranger", "Чужой"), "/start");

        Assert.That(outs.Single(o => o.ChatId == 999).Text, Does.Contain("нет в списке"));
        Assert.That(outs.Single(o => o.ChatId == Admin.UserId).Text, Does.Contain("@stranger"));
        Assert.That(Click(new Sender(999, "stranger", "Чужой"), "join").Single().Text, Does.Contain("нет в списке"));
    }

    [Test]
    public void ListedPerson_GetsJoinButton_AndCanJoinOnce()
    {
        Assert.That(Text(Masha, "/start").Single().Buttons, Is.EqualTo(Buttons.Join));
        Click(Masha, "join");
        Assert.That(Click(Masha, "join").Single().Text, Does.Contain("уже участвуешь"));
        Assert.That(_game.State.People.Single(p => p.Username == "masha").UserId, Is.EqualTo(1));
    }

    [Test]
    public void AllJoined_AdminGetsStartButton_OnlyOnce()
    {
        JoinAll(Admin, Lena, Masha, Petya, Anya, Kolya);
        Assert.That(_sent.Where(o => o.Buttons == Buttons.StartDraw), Is.Empty);

        JoinAll(Solo);
        Assert.That(_sent.Count(o => o.Buttons == Buttons.StartDraw && o.ChatId == Admin.UserId), Is.EqualTo(1));
        Assert.That(_game.State.Circle, Is.Null, "the draw waits for the admin");
    }

    [Test]
    public void Draw_EveryoneGetsOneRecipient_NeverTheirSpouse_AdminSeesNoPairs()
    {
        JoinAll(Everyone);
        Text(Masha, "Хочу книгу");
        _sent.Clear();

        Click(Admin, "draw");

        var assignments = Assignments();
        Assert.That(assignments, Has.Count.EqualTo(Everyone.Length));
        Assert.That(assignments.Values.Select(p => p.UserId).Distinct().Count(), Is.EqualTo(Everyone.Length));
        foreach (var (giver, recipient) in assignments)
        {
            Assert.That(recipient.UserId, Is.Not.EqualTo(giver));
            Assert.That(recipient.UserId, Is.Not.EqualTo(Spouse.GetValueOrDefault(giver)));
            var msg = _sent.Single(o => o.Delivers == giver);
            Assert.That(msg.ChatId, Is.EqualTo(giver));
            Assert.That(msg.Text, Does.Contain($"@{recipient.Username}"));
            if (recipient.Username == "masha") Assert.That(msg.Text, Does.Contain("Хочу книгу"));
        }

        // The admin's only message naming someone else's recipient is the admin's own assignment.
        var adminRecipient = assignments[Admin.UserId].Username;
        foreach (var o in _sent.Where(o => o.ChatId == Admin.UserId && o.Delivers is null))
            Assert.That(o.Text, Does.Not.Contain("даришь"));
        Assert.That(_sent.Single(o => o.Delivers == Admin.UserId).Text, Does.Contain("@" + adminRecipient));
    }

    [Test]
    public void DrawWithoutMissing_AsksFirst_ThenLaterJoinerIsInserted()
    {
        JoinAll(Admin, Lena, Masha, Petya, Anya, Kolya);

        var ask = Text(Admin, "/draw").Single();
        Assert.That(ask.Buttons, Is.EqualTo(Buttons.DrawWithoutMissing));
        Assert.That(ask.Text, Does.Contain("@solo"));

        Click(Admin, "draw_force");
        Assert.That(_game.State.Circle, Has.Count.EqualTo(6));
        _sent.Clear();

        JoinAll(Solo);
        Assert.That(_game.State.Circle, Has.Count.EqualTo(7));
        var updates = _sent.Where(o => o.Delivers is not null).ToList();
        Assert.That(updates, Has.Count.EqualTo(2), "the newcomer and the one giver who now gives to them");
        Assert.That(updates.Single(o => o.ChatId == Solo.UserId).Text, Does.StartWith("🎅"));
        Assert.That(updates.Single(o => o.ChatId != Solo.UserId).Text, Does.Contain("@solo").And.StartWith("🔄"));
    }

    [Test]
    public void WishAfterDraw_GoesOnlyToGiver()
    {
        JoinAll(Everyone);
        Click(Admin, "draw");
        var giver = Assignments().Single(a => a.Value.Username == "kolya").Key;
        _sent.Clear();

        Text(Kolya, "Размер M");

        Assert.That(_sent.Where(o => o.ChatId != Kolya.UserId).Select(o => o.ChatId), Is.EqualTo(new[] { giver }));
        Assert.That(_sent.Single(o => o.ChatId == giver).Text, Does.Contain("Размер M").And.Not.Contain("kolya"));
    }

    [Test]
    public void WhoButton_ShowsRecipientAndWishes()
    {
        JoinAll(Everyone);
        Text(Anya, "Чай");
        Text(Anya, "Носки");
        Assert.That(Text(Petya, Game.WhoButton).Single().Text, Does.Contain("Жеребьёвки ещё не было"));

        Click(Admin, "draw");
        var giver = Everyone.Single(s => s.UserId == Assignments().Single(a => a.Value.Username == "anya").Key);
        var reply = Text(giver, Game.WhoButton).Single().Text;
        Assert.That(reply, Does.Contain("@anya").And.Contain("• Чай").And.Contain("• Носки"));
    }

    [Test]
    public void RemoveAfterDraw_ChangesOnlyOneAssignment()
    {
        JoinAll(Everyone);
        Click(Admin, "draw");
        // A known circle: Маша → Соло → Аня, so removing Соло gives Аня to Маша.
        _game.State.Circle = [100, 1, 5, 3, 6, 2, 4];
        var before = Assignments();
        _sent.Clear();

        Text(Admin, "/remove @solo");

        var after = Assignments();
        Assert.That(after.Keys, Is.EquivalentTo(before.Keys.Where(k => k != Solo.UserId)));
        Assert.That(after[Masha.UserId].Username, Is.EqualTo("anya"));
        Assert.That(after.Where(a => a.Key != Masha.UserId).All(a => before[a.Key] == a.Value), Is.True);
        var update = _sent.Single(o => o.Delivers is not null);
        Assert.That(update.ChatId, Is.EqualTo(Masha.UserId));
        Assert.That(update.Text, Does.StartWith("🔄").And.Contain("@anya"));
        Assert.That(_game.State.People.Any(p => p.Username == "solo"), Is.False);
    }

    [Test]
    public void RemoveAfterDraw_RefusesToPairSpouses()
    {
        JoinAll(Everyone);
        Click(Admin, "draw");
        _game.State.Circle = [100, 1, 5, 2, 3, 6, 4]; // removing Соло would make Маша give to her husband
        _sent.Clear();

        var reply = Text(Admin, "/remove @solo").Single();

        Assert.That(reply.Text, Does.Contain("/redraw"));
        Assert.That(_game.State.Circle, Has.Count.EqualTo(7));
    }

    [Test]
    public void Redraw_SendsEveryoneANewAssignment()
    {
        JoinAll(Everyone);
        Click(Admin, "draw");
        Assert.That(Text(Admin, "/redraw").Single().Buttons, Is.EqualTo(Buttons.ConfirmRedraw));
        _sent.Clear();

        Click(Admin, "redraw");

        Assert.That(_sent.Where(o => o.Delivers is not null).Select(o => o.ChatId), Is.EquivalentTo(Everyone.Select(e => e.UserId)));
        Assert.That(_sent.Where(o => o.Delivers is not null).All(o => o.Text.StartsWith("🔄")), Is.True);
    }

    [Test]
    public void OnlyAdminCanDraw()
    {
        JoinAll(Everyone);
        Click(Masha, "draw");
        Text(Masha, "/draw");
        Assert.That(_game.State.Circle, Is.Null);
        Assert.That(_game.State.People.Single(p => p.Username == "masha").Wishes, Is.Empty);
    }

    [Test]
    public void State_SurvivesSaveAndLoad()
    {
        JoinAll(Everyone);
        Text(Lena, "Свечи");
        Click(Admin, "draw");
        var path = Path.Combine(Path.GetTempPath(), $"santa-{Guid.NewGuid()}.json");
        try
        {
            new Store(path).Save(_game.State);
            var loaded = new Store(path).Load();
            Assert.That(loaded.Circle, Is.EqualTo(_game.State.Circle));
            Assert.That(loaded.People.Single(p => p.Username == "lena").Wishes, Is.EqualTo(new[] { "Свечи" }));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void PersonWithoutUsername_CanBeAddedById()
    {
        var vasya = new Sender(777, null, "Вася");
        var first = Text(vasya, "/start");
        Assert.That(first.Single(o => o.ChatId == Admin.UserId).Text, Does.Contain("/add 777"));

        Assert.That(Text(Admin, "/add @olga 777").Single().Text, Does.Contain("@olga id 777"));
        Assert.That(Text(vasya, "/start").Single().Buttons, Is.EqualTo(Buttons.Join));
        Click(vasya, "join");
        JoinAll(Everyone);
        JoinAll(new Sender(8, "olga", "Оля"));
        Text(vasya, "Шарф");
        Click(Admin, "draw");

        var c = _game.State.Circle!;
        var giverOfVasya = c[(c.IndexOf(777) - 1 + c.Count) % c.Count];
        Assert.That(giverOfVasya, Is.Not.EqualTo(8L), "Оля is his family");
        var msg = _sent.Single(o => o.Delivers == giverOfVasya).Text;
        Assert.That(msg, Does.Contain("Ты даришь подарок: Вася\n").And.Contain("Шарф"));
        Assert.That(Text(Admin, "/list").Single().Text, Does.Contain("✅ Вася").And.Not.Contain("777"));
    }

    [Test]
    public void Add_PairsSomeoneAlreadyListed_KeepingTheirRegistrationAndWishes()
    {
        JoinAll(Solo);
        Text(Solo, "Книга");
        _sent.Clear();

        var reply = Text(Admin, "/add @solo @newwife").Single();

        Assert.That(reply.ChatId, Is.EqualTo(Admin.UserId), "nobody else is told");
        Assert.That(reply.Text, Does.Contain("одна семья").And.Contain("@solo @newwife"));
        var solo = _game.State.People.Single(p => p.Username == "solo");
        var wife = _game.State.People.Single(p => p.Username == "newwife");
        Assert.That(wife.Family, Is.EqualTo(solo.Family));
        Assert.That(solo.UserId, Is.EqualTo(Solo.UserId));
        Assert.That(solo.Wishes, Is.EqualTo(new[] { "Книга" }));
    }

    [Test]
    public void Add_MergesTwoListedSingles_AndRepeatIsANoOp()
    {
        Text(Admin, "/add @single2");
        Text(Admin, "/add @solo @single2");
        Assert.That(_game.State.People.Single(p => p.Username == "single2").Family,
            Is.EqualTo(_game.State.People.Single(p => p.Username == "solo").Family));

        var count = _game.State.People.Count;
        Assert.That(Text(Admin, "/add @single2 @solo").Single().Text, Does.Contain("Ничего не изменил"));
        Assert.That(_game.State.People, Has.Count.EqualTo(count));
    }

    [Test]
    public void Add_AfterDraw_RefusesToPairNeighbours()
    {
        JoinAll(Everyone);
        Click(Admin, "draw");
        _game.State.Circle = [100, 1, 5, 3, 6, 2, 4]; // Маша gives to Соло

        Assert.That(Text(Admin, "/add @masha @solo").Single().Text, Does.Contain("/redraw"));
        Assert.That(_game.State.People.Single(p => p.Username == "solo").Family,
            Is.Not.EqualTo(_game.State.People.Single(p => p.Username == "masha").Family));
    }
}
