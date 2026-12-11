namespace SecretSanta;

/// <summary>Everything the bot remembers. Saved to one JSON file after every change.</summary>
public sealed class State
{
    public long? AdminChatId { get; set; }
    public int NextFamily { get; set; }
    public List<Person> People { get; set; } = [];

    /// <summary>Null before the draw. Otherwise user ids in circle order: each one gives to the next, the last gives to the first.</summary>
    public List<long>? Circle { get; set; }

    /// <summary>Givers whose current assignment has not been sent yet. Value: true when it replaces an earlier one.</summary>
    public Dictionary<long, bool> Undelivered { get; set; } = [];

    public bool AllJoinedNotified { get; set; }
}

public sealed class Person
{
    /// <summary>Telegram username, lower case, without '@'. Admin commands refer to people by it.</summary>
    public required string Username { get; set; }

    /// <summary>People with the same family never give to each other.</summary>
    public int Family { get; set; }

    /// <summary>Set when the person presses "Участвовать".</summary>
    public long? UserId { get; set; }

    public string? Name { get; set; }
    public List<string> Wishes { get; set; } = [];

    public bool Registered => UserId is not null;
    public string Display => Name is null ? $"@{Username}" : $"{Name} (@{Username})";
}
