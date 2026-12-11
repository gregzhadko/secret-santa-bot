namespace SecretSanta;

public sealed record Sender(long UserId, string? Username, string Name);

public enum Buttons { None, Join, Menu, StartDraw, DrawWithoutMissing, ConfirmRedraw }

/// <summary>A message to send. <see cref="Delivers"/> is set when it carries someone's assignment.</summary>
public sealed record Outgoing(long ChatId, string Text, Buttons Buttons = Buttons.None, long? Delivers = null);

/// <summary>
/// All bot rules, without Telegram. Each handler changes <see cref="State"/> and returns the messages to send.
/// Privacy rule: the admin sees who joined and who has wishes, never wish texts or who gives to whom.
/// </summary>
public sealed class Game(State state, string adminUsername, Random rng)
{
    public const string WhoButton = "🎁 Кому я дарю?";
    public const string WishesButton = "📝 Мои пожелания";

    public State State => state;
    private readonly string _admin = Normalize(adminUsername);

    public List<Outgoing> OnText(Sender s, string text)
    {
        var outs = new List<Outgoing>();
        text = text.Trim();
        var isAdmin = Normalize(s.Username ?? "") == _admin && _admin != "";
        if (isAdmin) state.AdminChatId = s.UserId;

        var (command, args) = ParseCommand(text);
        if (isAdmin && command is not null && AdminCommand(command, args, s, outs)) return outs;

        var me = Registered(s.UserId);
        if (command == "/start" || me is null)
        {
            Start(s, me, isAdmin, outs);
            return outs;
        }

        switch (command)
        {
            case "/help":
                outs.Add(new(s.UserId, UserHelp + (isAdmin ? "\n\n" + AdminHelp : ""), Buttons.Menu));
                break;
            case "/wish":
                outs.Add(new(s.UserId, MyWishes(me), Buttons.Menu));
                break;
            case "/clear":
                me.Wishes.Clear();
                outs.Add(new(s.UserId, "Пожелания очищены. Можешь написать новые.", Buttons.Menu));
                ForwardToGiver(me, "🎁 Твой получатель стёр свои пожелания. Если напишет новые, я перешлю.", outs);
                break;
            case "/who":
                Who(me, outs);
                break;
            case null when text == WhoButton:
                Who(me, outs);
                break;
            case null when text == WishesButton:
                outs.Add(new(s.UserId, MyWishes(me), Buttons.Menu));
                break;
            case null when text != "":
                me.Wishes.Add(text);
                outs.Add(new(s.UserId, "Записал ✍️ Можно дописать ещё. /wish — посмотреть, /clear — стереть.", Buttons.Menu));
                ForwardToGiver(me, $"🎁 Твой получатель дополнил пожелания:\n\n{text}", outs);
                break;
            default:
                outs.Add(new(s.UserId, "Не знаю такой команды. /help — что я умею.", Buttons.Menu));
                break;
        }

        return outs;
    }

    public List<Outgoing> OnCallback(Sender s, string data)
    {
        var outs = new List<Outgoing>();
        var isAdmin = Normalize(s.Username ?? "") == _admin && _admin != "";
        if (isAdmin) state.AdminChatId = s.UserId;
        switch (data)
        {
            case "join":
                Join(s, outs);
                break;
            case "draw" when isAdmin:
                if (state.Circle is null && Missing().Count > 0) AskDraw(outs);
                else Draw(outs);
                break;
            case "draw_force" when isAdmin:
                Draw(outs);
                break;
            case "redraw" when isAdmin && state.Circle is not null:
                Redraw(outs);
                break;
        }

        return outs;
    }

    /// <summary>Assignments not sent yet: after a draw, a change, or a restart in the middle of sending.</summary>
    public List<Outgoing> PendingDeliveries()
    {
        var outs = new List<Outgoing>();
        if (state.Circle is null) return outs;
        foreach (var (giverId, isUpdate) in state.Undelivered)
        {
            var recipient = RecipientOf(giverId);
            if (recipient is null) continue;
            var head = isUpdate
                ? "🔄 Планы изменились!\n\nТеперь ты даришь подарок:"
                : "🎅 Жеребьёвка состоялась!\n\nТы даришь подарок:";
            outs.Add(new(giverId, $"{head} {recipient.Display}\n\n{WishesOf(recipient)}", Buttons.Menu, giverId));
        }

        return outs;
    }

    public void MarkDelivered(long giverId) => state.Undelivered.Remove(giverId);

    // ---------- participants ----------

    private void Start(Sender s, Person? me, bool isAdmin, List<Outgoing> outs)
    {
        if (me is not null)
        {
            outs.Add(new(s.UserId, "Ты уже участвуешь 🎄\n\n" + UserHelp, Buttons.Menu));
            return;
        }

        if (Invited(s) is null)
        {
            outs.Add(new(s.UserId, isAdmin
                ? "Привет, организатор! Тебя самого нет в списке участников. Добавь себя: /add @" + _admin + "\n\n" + AdminHelp
                : "Привет! Тебя нет в списке участников. Напиши организатору."));
            if (!isAdmin) NotifyAdmin($"⚠️ В бота пытался войти не из списка: {s.Name}" +
                                      (s.Username is null ? $" (без ника, id {s.UserId}). Добавить: /add {s.UserId}" : $" (@{s.Username})"), outs);
            return;
        }

        outs.Add(new(s.UserId,
            "🎅 Привет! Это Тайный Санта нашей компании.\n\n" +
            "Нажми «Участвовать», потом напиши, что хотел бы получить в подарок (или чего точно не надо). " +
            "Когда все соберутся, я пришлю, кому даришь ты. Кто дарит тебе, не узнает никто, даже организатор.",
            Buttons.Join));
    }

    private void Join(Sender s, List<Outgoing> outs)
    {
        if (Registered(s.UserId) is not null)
        {
            outs.Add(new(s.UserId, "Ты уже участвуешь 🎄", Buttons.Menu));
            return;
        }

        var p = Invited(s);
        if (p is null)
        {
            outs.Add(new(s.UserId, "Тебя нет в списке участников. Напиши организатору."));
            return;
        }

        p.UserId = s.UserId;
        p.Name = s.Name;
        outs.Add(new(s.UserId,
            "Ты в игре! 🎉\n\nТеперь напиши, что хотел бы получить в подарок или чего точно не надо. " +
            "Можно в несколько сообщений: я всё сложу и покажу твоему Санте. Дописывать можно и после жеребьёвки.",
            Buttons.Menu));

        if (state.Circle is null)
        {
            NotifyAdmin($"✅ Присоединился: {p.Display}. В сборе {state.People.Count(x => x.Registered)} из {state.People.Count}.", outs);
            CheckAllJoined(outs);
            return;
        }

        var giver = Circle.Insert(state.Circle, s.UserId, FamilyOf, rng);
        if (giver is null)
        {
            outs.Add(new(s.UserId, "Жеребьёвка уже прошла, организатор скоро добавит тебя в круг."));
            NotifyAdmin($"⚠️ {p.Display} присоединился после жеребьёвки, но вставить в круг без нарушения пар не вышло. Нужен /redraw.", outs);
            return;
        }

        state.Undelivered[s.UserId] = false;
        state.Undelivered[giver.Value] = true;
        NotifyAdmin($"✅ {p.Display} присоединился после жеребьёвки и добавлен в круг. Задание изменилось у одного человека.", outs);
    }

    private void Who(Person me, List<Outgoing> outs)
    {
        var recipient = state.Circle is null ? null : RecipientOf(me.UserId!.Value);
        outs.Add(recipient is null
            ? new(me.UserId!.Value, state.Circle is null
                ? "Жеребьёвки ещё не было. Как только организатор её запустит, я сразу напишу."
                : "Тебя пока нет в круге. Организатор скоро всё поправит.", Buttons.Menu)
            : new(me.UserId!.Value, $"Ты даришь подарок: {recipient.Display}\n\n{WishesOf(recipient)}", Buttons.Menu));
    }

    private void ForwardToGiver(Person me, string text, List<Outgoing> outs)
    {
        if (state.Circle is null) return;
        var giver = GiverOf(me.UserId!.Value);
        // A giver still waiting for the assignment will see the wishes in it.
        if (giver is not null && !state.Undelivered.ContainsKey(giver.Value))
            outs.Add(new(giver.Value, text, Buttons.Menu));
    }

    // ---------- admin ----------

    private bool AdminCommand(string command, string[] args, Sender s, List<Outgoing> outs)
    {
        var admin = s.UserId;
        switch (command)
        {
            case "/add":
                Add(args, admin, outs);
                return true;
            case "/remove" or "/drop":
                Remove(args, admin, outs);
                return true;
            case "/list":
                outs.Add(new(admin, List()));
                return true;
            case "/status":
                outs.Add(new(admin, Status()));
                return true;
            case "/draw":
                if (state.Circle is not null)
                    outs.Add(new(admin, "Жеребьёвка уже проведена. Полностью переиграть: /redraw"));
                else if (Missing().Count > 0) AskDraw(outs);
                else outs.Add(new(admin, $"Все {state.People.Count} в сборе. Начинаем?", Buttons.StartDraw));
                return true;
            case "/redraw":
                if (state.Circle is null)
                    outs.Add(new(admin, "Жеребьёвки ещё не было. Запустить: /draw"));
                else
                    outs.Add(new(admin, "Переиграть всё? Каждый зарегистрированный получит НОВОЕ задание, старые пары пропадут.", Buttons.ConfirmRedraw));
                return true;
            case "/help" when Registered(s.UserId) is null:
                outs.Add(new(admin, AdminHelp));
                return true;
            default:
                return false;
        }
    }

    private void Add(string[] args, long admin, List<Outgoing> outs)
    {
        var names = args.Select(Normalize).Where(n => n != "").Distinct().ToList();
        if (names.Count == 0)
        {
            outs.Add(new(admin, "Формат: /add @nick — одиночка, /add @wife @husband — семья (не дарят друг другу). Без ника — по числовому id: /add 123456789."));
            return;
        }

        var existing = names.Select(Find).OfType<Person>().ToList();
        if (existing.Count == names.Count && existing.Select(p => p.Family).Distinct().Count() == 1)
        {
            outs.Add(new(admin, "Уже в списке" + (names.Count > 1 ? " и уже одна семья" : "") + ": " +
                                string.Join(" ", existing.Select(p => p.Handle)) + ". Ничего не изменил."));
            return;
        }

        // Anyone already listed keeps their registration and wishes: their families merge into one.
        var merged = existing.Select(p => p.Family).Distinct().ToList();
        var family = merged.Count > 0 ? merged[0] : state.NextFamily++;
        if (state.Circle is not null && merged.Count > 1)
        {
            int After(long id) { var f = FamilyOf(id); return merged.Contains(f) ? family : f; }
            if (!Circle.IsValid(state.Circle.Select(After).ToList()))
            {
                outs.Add(new(admin, "Не могу: после жеребьёвки эти люди уже дарят друг другу. Сначала объедини, потом /redraw."));
                return;
            }
        }

        foreach (var p in state.People.Where(p => merged.Contains(p.Family))) p.Family = family;
        state.People.AddRange(names.Where(n => Find(n) is null).Select(n => long.TryParse(n, out var id)
            ? new Person { InvitedId = id, Family = family }
            : new Person { Username = n, Family = family }));
        state.AllJoinedNotified = false;

        var members = state.People.Where(p => p.Family == family).Select(p => p.Handle).ToList();
        var what = members.Count == 1 ? "Добавил" : existing.Count > 0 ? "Теперь одна семья (не дарят друг другу)" : "Добавил семью";
        outs.Add(new(admin, $"{what}: {string.Join(" ", members)}. Всего в списке: {state.People.Count}." +
                            (state.Circle is null || existing.Count == names.Count ? "" : "\nЖеребьёвка уже была: когда новые нажмут «Участвовать», я добавлю их в круг.")));
    }

    private void Remove(string[] args, long admin, List<Outgoing> outs)
    {
        var p = args.Length == 1 ? Find(Normalize(args[0])) : null;
        if (p is null)
        {
            outs.Add(new(admin, "Формат: /remove @nick или /remove 123456789 (должен быть в списке)."));
            return;
        }

        if (state.Circle is not null && p.UserId is { } id && state.Circle.Contains(id))
        {
            var giver = Circle.Remove(state.Circle, id, FamilyOf);
            if (giver is null)
            {
                outs.Add(new(admin, $"Не могу убрать {p.Display} аккуратно: соседи по кругу из одной семьи или людей слишком мало. " +
                                    "Сначала /redraw, потом /remove."));
                return;
            }

            state.Undelivered.Remove(id);
            state.Undelivered[giver.Value] = true;
            state.People.Remove(p);
            outs.Add(new(admin, $"Убрал {p.Display} из круга. Задание изменилось у одного человека, ему уже пишу."));
            outs.Add(new(id, "Организатор убрал тебя из Тайного Санты. Если это ошибка, напиши ему."));
            return;
        }

        state.People.Remove(p);
        outs.Add(new(admin, $"Убрал {p.Display}. В списке: {state.People.Count}."));
        if (p.UserId is { } uid) outs.Add(new(uid, "Организатор убрал тебя из Тайного Санты. Если это ошибка, напиши ему."));
        if (state.Circle is null) CheckAllJoined(outs);
    }

    private void AskDraw(List<Outgoing> outs)
    {
        var missing = Missing();
        if (state.AdminChatId is not { } admin) return;
        outs.Add(new(admin,
            $"Ещё не присоединились: {string.Join(", ", missing.Select(p => p.Handle))}.\n" +
            $"Провести жеребьёвку без них ({state.People.Count(p => p.Registered)} человек)? Если они придут позже, я добавлю их в круг.",
            Buttons.DrawWithoutMissing));
    }

    private void Draw(List<Outgoing> outs)
    {
        var admin = state.AdminChatId!.Value;
        if (state.Circle is not null)
        {
            outs.Add(new(admin, "Жеребьёвка уже проведена."));
            return;
        }

        var circle = Build();
        if (circle is null)
        {
            outs.Add(new(admin, "Не получается: нужно хотя бы 2 человека, и ни одна семья не может быть больше половины участников."));
            return;
        }

        state.Circle = circle;
        state.Undelivered = circle.ToDictionary(id => id, _ => false);
        outs.Add(new(admin, $"🎲 Жеребьёвка проведена! Рассылаю задания {circle.Count} участникам."));
    }

    private void Redraw(List<Outgoing> outs)
    {
        var admin = state.AdminChatId!.Value;
        var circle = Build();
        if (circle is null)
        {
            outs.Add(new(admin, "Не получается: нужно хотя бы 2 человека, и ни одна семья не может быть больше половины участников."));
            return;
        }

        state.Circle = circle;
        state.Undelivered = circle.ToDictionary(id => id, _ => true);
        outs.Add(new(admin, $"🔁 Переиграл. Рассылаю новые задания {circle.Count} участникам."));
    }

    private List<long>? Build() =>
        Circle.Build(state.People.Where(p => p.Registered).Select(p => (p.UserId!.Value, p.Family)).ToList(), rng);

    private void CheckAllJoined(List<Outgoing> outs)
    {
        if (state.AllJoinedNotified || state.People.Count == 0 || Missing().Count > 0 || state.AdminChatId is not { } admin) return;
        state.AllJoinedNotified = true;
        var noWishes = state.People.Where(p => p.Wishes.Count == 0).Select(p => p.Handle).ToList();
        outs.Add(new(admin,
            $"🎉 Все {state.People.Count} в сборе!" +
            (noWishes.Count > 0 ? $"\nПока без пожеланий: {string.Join(", ", noWishes)}." : "") +
            "\nМожно начинать, когда решишь, что все успели написать пожелания.",
            Buttons.StartDraw));
    }

    private string List()
    {
        if (state.People.Count == 0) return "Список пуст. Добавь: /add @nick или /add @wife @husband";
        var lines = state.People.GroupBy(p => p.Family).Select(g =>
            string.Join("  +  ", g.Select(p => $"{(p.Registered ? "✅" : "⏳")} {p.Handle}{(p.Wishes.Count > 0 ? " 📝" : "")}")));
        return $"Участники ({state.People.Count}), по строке на семью:\n\n{string.Join("\n", lines)}\n\n✅ присоединился · ⏳ ещё нет · 📝 есть пожелания";
    }

    private string Status()
    {
        var registered = state.People.Count(p => p.Registered);
        if (state.Circle is null)
        {
            var missing = Missing();
            var noWishes = state.People.Where(p => p.Registered && p.Wishes.Count == 0).ToList();
            return $"Жеребьёвки ещё не было. В сборе {registered} из {state.People.Count}." +
                   (missing.Count > 0 ? $"\nЖдём: {string.Join(", ", missing.Select(p => p.Handle))}" : "\nВсе в сборе, запуск: /draw") +
                   (noWishes.Count > 0 ? $"\nБез пожеланий: {string.Join(", ", noWishes.Select(p => p.Handle))}" : "");
        }

        var outside = state.People.Where(p => p.UserId is not { } id || !state.Circle.Contains(id)).ToList();
        return $"Жеребьёвка проведена, в круге {state.Circle.Count}." +
               (state.Undelivered.Count > 0 ? $"\nЕщё не доставлено заданий: {state.Undelivered.Count}." : "\nВсе задания доставлены.") +
               (outside.Count > 0 ? $"\nНе в круге: {string.Join(", ", outside.Select(p => p.Handle))}" : "");
    }

    private void NotifyAdmin(string text, List<Outgoing> outs)
    {
        if (state.AdminChatId is { } admin) outs.Add(new(admin, text));
    }

    // ---------- lookups ----------

    private Person? Registered(long userId) => state.People.FirstOrDefault(p => p.UserId == userId);

    private Person? Invited(Sender s) => state.People.FirstOrDefault(p => !p.Registered &&
        (p.InvitedId == s.UserId || (s.Username is not null && p.Username == Normalize(s.Username))));

    /// <summary>By a normalized /add or /remove argument: a username or a numeric user id.</summary>
    private Person? Find(string token) => long.TryParse(token, out var id)
        ? state.People.FirstOrDefault(p => p.InvitedId == id || p.UserId == id)
        : state.People.FirstOrDefault(p => p.Username == token);
    private List<Person> Missing() => state.People.Where(p => !p.Registered).ToList();
    private int FamilyOf(long userId) => state.People.First(p => p.UserId == userId).Family;

    private Person? RecipientOf(long giverId)
    {
        var c = state.Circle!;
        var i = c.IndexOf(giverId);
        return i < 0 ? null : Registered(c[(i + 1) % c.Count]);
    }

    private long? GiverOf(long recipientId)
    {
        var c = state.Circle!;
        var i = c.IndexOf(recipientId);
        return i < 0 ? null : c[(i - 1 + c.Count) % c.Count];
    }

    private static string WishesOf(Person p) => p.Wishes.Count == 0
        ? "Пожеланий пока нет. Если появятся, я перешлю."
        : "Пожелания:\n" + string.Join("\n", p.Wishes.Select(w => "• " + w));

    private static string MyWishes(Person me) => me.Wishes.Count == 0
        ? "Пожеланий пока нет. Просто напиши мне, что хотел бы получить."
        : "Твои пожелания:\n" + string.Join("\n", me.Wishes.Select(w => "• " + w)) + "\n\nДописать — просто напиши. Стереть всё — /clear.";

    private static string Normalize(string username) => username.Trim().TrimStart('@').ToLowerInvariant();

    private static (string? Command, string[] Args) ParseCommand(string text)
    {
        if (!text.StartsWith('/')) return (null, []);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var command = parts[0].Split('@')[0].ToLowerInvariant(); // "/add@santa_bot" in groups
        return (command, parts[1..]);
    }

    private const string UserHelp =
        "Что я умею:\n" +
        "• Просто напиши текст — он добавится к твоим пожеланиям\n" +
        "• «🎁 Кому я дарю?» — твой получатель и его пожелания\n" +
        "• «📝 Мои пожелания» или /wish — что ты уже написал\n" +
        "• /clear — стереть свои пожелания";

    private const string AdminHelp =
        "Команды организатора:\n" +
        "/add @nick — добавить одиночку\n" +
        "/add @wife @husband — добавить семью (не дарят друг другу); можно и тех, кто уже в списке\n" +
        "/add 123456789 — человек без ника, по id (id пришлю, когда он нажмёт /start)\n" +
        "/remove @nick — убрать (после жеребьёвки задание поменяется только у его Санты)\n" +
        "/list — список и кто присоединился\n" +
        "/status — кого ждём, кто без пожеланий\n" +
        "/draw — начать жеребьёвку\n" +
        "/redraw — полностью переиграть";
}
