# secret-santa-bot

A one-time Telegram bot for Secret Santa among friends. The organizer adds people by Telegram username, everyone presses «Участвовать» and writes their wishes, the organizer starts the draw, and each person gets their recipient in a private message. Nobody, the organizer included, is shown who gives to whom.

## How it works

- **The draw is one circle.** Each person gives to the next one. People added in one `/add` command (a family) are never neighbours, so spouses never give to each other.
- **Wishes.** Every text message to the bot is appended to the sender's wishes. After the draw, new wishes are copied to that person's Santa (as text, not forwarded, so the sender stays hidden).
- **Changes after the draw** touch one assignment only: `/remove @x` hands X's recipient to X's Santa; someone joining late is inserted between two people, and only the one now giving to them gets a new assignment.
- **State** is one JSON file (`/data/state.json`), saved after every update. Assignments are saved before sending and marked as delivered one by one, so a restart (watchtower) mid-draw resumes the sending.
- The organizer sees who joined and who has wishes, never wish texts or pairs. The JSON file does hold the pairs: the organizer has promised not to open it.

## Commands

Participants: «🎁 Кому я дарю?», «📝 Мои пожелания» (`/wish`), `/clear`, `/help`.

Organizer (`ADMIN_USERNAME`): `/add @nick`, `/add @wife @husband`, `/add` also takes people already listed and joins them into one family, keeping their registration and wishes; `/add 123456789` (someone without a username, by Telegram user id; the bot sends the organizer that id when such a person presses /start), `/remove @nick`, `/list`, `/status`, `/draw`, `/redraw`. When everyone has joined, the bot sends the organizer a «Начать жеребьёвку» button.

## Run

```bash
dotnet test
BOT_TOKEN=... ADMIN_USERNAME=gregzhadko DATA_PATH=./state.json dotnet run --project SecretSanta
```

## Deploy

GitHub Actions → Docker Hub (`gregzhadko/secret-santa-bot:latest`, only from `main`) → the server-wide watchtower recreates the `secret-santa` container. The server runs [`deploy/docker-compose.yml`](deploy/docker-compose.yml) from `/var/lib/docker/compose/secret-santa/` with its own `.env` (see [`deploy/.env.example`](deploy/.env.example)).

Repository secrets: `DOCKER_HUB_USERNAME`, `DOCKER_HUB_ACCESS_TOKEN`.
