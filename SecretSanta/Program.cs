using SecretSanta;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using Game = SecretSanta.Game;

// Telegram glue only: every rule lives in Game. Never log message texts, wishes or pairs.
var token = Environment.GetEnvironmentVariable("BOT_TOKEN") ?? throw new InvalidOperationException("BOT_TOKEN is not set");
var adminUsername = Environment.GetEnvironmentVariable("ADMIN_USERNAME") ?? throw new InvalidOperationException("ADMIN_USERNAME is not set");
var store = new Store(Environment.GetEnvironmentVariable("DATA_PATH") ?? "/data/state.json");

var game = new Game(store.Load(), adminUsername, Random.Shared);
var gate = new SemaphoreSlim(1, 1);
var bot = new TelegramBotClient(token);

using var cts = new CancellationTokenSource();
AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

await bot.DeleteWebhook(cancellationToken: cts.Token);
await bot.SetMyCommands(
[
    new BotCommand { Command = "start", Description = "Начать" },
    new BotCommand { Command = "who", Description = "Кому я дарю?" },
    new BotCommand { Command = "wish", Description = "Мои пожелания" },
    new BotCommand { Command = "clear", Description = "Стереть мои пожелания" },
    new BotCommand { Command = "help", Description = "Что умеет бот" },
], cancellationToken: cts.Token);

// Finish a draw that a restart interrupted.
await Locked(() => game.PendingDeliveries());

bot.StartReceiving(HandleUpdate, HandleError,
    new ReceiverOptions { AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery] }, cts.Token);
Console.WriteLine("Bot started");

try { await Task.Delay(Timeout.Infinite, cts.Token); }
catch (OperationCanceledException) { }

return;

async Task HandleUpdate(ITelegramBotClient _, Update update, CancellationToken ct)
{
    if (update.Message is { Chat.Type: ChatType.Private, From: { } from, Text: { } text })
    {
        await Locked(() => game.OnText(ToSender(from), text));
    }
    else if (update.CallbackQuery is { From: { } cbFrom, Data: { } data } cb)
    {
        await bot.AnswerCallbackQuery(cb.Id, cancellationToken: ct);
        if (cb.Message is { } m) // the button is single-use
            await bot.EditMessageReplyMarkup(m.Chat.Id, m.MessageId, replyMarkup: null, cancellationToken: ct);
        await Locked(() => game.OnCallback(ToSender(cbFrom), data));
    }
}

Task HandleError(ITelegramBotClient _, Exception ex, CancellationToken ct)
{
    Console.WriteLine($"Polling error: {ex.GetType().Name}: {ex.Message}");
    return Task.CompletedTask;
}

// One update at a time: change the state, save it, then send. Assignments add the pending ones after a draw.
async Task Locked(Func<List<Outgoing>> handle)
{
    await gate.WaitAsync(cts.Token);
    try
    {
        var outs = handle();
        store.Save(game.State);
        await Send(outs);
        var pending = game.PendingDeliveries();
        if (pending.Count > 0)
        {
            Console.WriteLine($"Delivering {pending.Count} assignment(s)");
            await Send(pending);
        }
    }
    finally
    {
        gate.Release();
    }
}

async Task Send(List<Outgoing> outs)
{
    foreach (var o in outs)
    {
        try
        {
            await bot.SendMessage(o.ChatId, o.Text, replyMarkup: Markup(o.Buttons), cancellationToken: cts.Token);
            if (o.Delivers is { } giver)
            {
                game.MarkDelivered(giver);
                store.Save(game.State);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Undelivered assignments stay pending and are retried on the next update or restart.
            Console.WriteLine($"Send failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

static Sender ToSender(User u) => new(u.Id, u.Username, string.Join(" ", new[] { u.FirstName, u.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))));

static ReplyMarkup? Markup(Buttons b) => b switch
{
    Buttons.Join => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("🎅 Участвовать", "join")),
    Buttons.StartDraw => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("🎲 Начать жеребьёвку", "draw")),
    Buttons.DrawWithoutMissing => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("🎲 Начать без них", "draw_force")),
    Buttons.ConfirmRedraw => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("🔁 Да, переиграть всё", "redraw")),
    Buttons.Menu => new ReplyKeyboardMarkup(new[] { new KeyboardButton[] { Game.WhoButton, Game.WishesButton } }) { ResizeKeyboard = true },
    _ => null,
};
