<p align="center"><img src="assets/badge-256.png" width="128" alt=""></p>

# Reel

Film and photograph A Township Tale from cameras of your own: placed where you stand, circling you, following
another player, or exactly where a console command puts them. Recordings become MP4s (with ffmpeg) and pictures are
PNGs, in `UserData/Reel`. Your own screen is never touched: each camera renders on its own.

It's made for showing off mods (effects, builds, trailers) and for filming with bots: a server can set up a whole
shot list from the console and have a player's game, or a bot's, film it unattended.

## Dependencies

| Dependency | Where | | What for |
| --- | --- | --- | --- |
| [TabletUILib](https://github.com/SmoothieBrain/TabletUILib) | client | optional | the tablet app |
| [ffmpeg](https://ffmpeg.org/download.html) | client | optional | making MP4s, cards and compiled videos (without it, recordings stay as frames) |

## Who installs what

- **Client** (`Reel.Client.dll`): needed by whoever films. Other players don't need it.
- **Server** (`Reel.Server.dll`): for the console commands below, and instant replay (it says who is an admin). Filming from the tablet works without it.

TabletUILib is optional and adds the tablet app.

## The tablet app

- **Record my view**: what you see, for the length set below.
- **Picture of my view**: one PNG, at twice the recording size.
- **Place a camera here**: where your head is, looking where you look. Then **Record from the camera**.
- **Circle me**: a camera going round you.
- **Stop**: ends a recording early and makes the video.
- Sliders for the length and the frame rate.
- **Instant replay** (admins only): when it's on, Reel keeps the last 30 seconds of your view in memory, and
  **Save last 30 s** turns them into a video. Nothing is kept until an admin turns it on.

## Instant replay

Off by default, and only players with one of the server's `Roles` (owner and moderator by default) see the switch;
the server tells each game whether its player is one. While it's on, Reel draws your view a second time at a small
size (960 by 540, 15 frames a second), keeps the frames as JPEGs in memory and drops anything older than 30 seconds.
Saving writes them out and makes an MP4 like any other recording, labelled "Replay". It has no sound, and drawing the
extra view costs some frame rate while it's on. `reel clip <player>` saves it from the server (Heimdall can run
that when asked).

## Console commands (server)

| Command | What it does |
|---|---|
| `reel shoot <player> <name> <seconds> <x> <y> <z> <tx> <ty> <tz> [fov] ["<label>"]` | Films from a camera at x y z looking at tx ty tz, on that player's game. |
| `reel follow <player> <name> <seconds> <subject> [distance] [height] [orbit] [fov] ["<label>"]` | A camera following a player, `distance` back and `height` up. `orbit` degrees a second goes round them; 0 stays behind them. |
| `reel eye <player> <name> <seconds> [fov] ["<label>"]` | Films a player's own view. |
| `reel still <player> <name> <x> <y> <z> <tx> <ty> <tz> [fov]` | One picture from a camera there. |
| `reel caption <player> "<text>" [seconds]` | Words along the bottom of the take being filmed, from now (3 s by default). |
| `reel card <player> "<title>" ["<line under it>"] [seconds]` | A title card, added to the session between takes. |
| `reel compile <player> <name> ["<title>"] ["<line under it>"]` | Joins the session (every take and card since the last compile) into one video, with an intro card, and starts a new session. |
| `reel stop <player>` | Ends that player's recording now. |
| `reel clip <player>` | Saves that player's instant replay as a video on their game (if they have it on). |
| `reel where <player>` | Where a player's feet and head are and which way they look, for placing cameras. |

The filming player only needs to be near enough for the scene to be loaded on their game. What each client
recorded, and where it saved it, shows in the server log.

## Finished videos, no editing

Every take comes out ready to post. It fades in and out, has its label (if given) along the bottom, shows its
captions at the moments they were added, and carries the watermark (if set). Title cards are made to match, in the
card colour with the title in the accent colour. `compile` joins a session's takes and cards in order, between an intro
card and an outro card (if `Outro` is set), without re-encoding. A typical bot-filmed showcase is a list of
`card`, `shoot`/`follow` with labels, a few `caption`s, and a `compile` at the end.

## Sound

Takes record sound with them, set by `Sound`:
- **Game:** the game's own mix, through Wwise. It's only the game, perfectly in time, but it misses sounds mods play
  straight to Windows (Heimdall's voice, Mjolnir's own sounds).
- **Pc:** everything the PC plays, through Windows loopback of the default output device. It catches every mod's
  sounds, and any other app's too.
- **Auto** (default): the game's mix if it can be captured here, else the PC's.
- **Off:** silent.

Bots run without sound, so takes filmed on a bot are silent.

## Settings (client)

In `UserData/MelonPreferences.cfg` under `[Reel]`, or on the tablet:

| Setting | Default | What it does |
|---|---|---|
| `Folder` | (empty) | Where recordings go; empty means `UserData/Reel`. |
| `Width`, `Height` | 1280, 720 | Recording size. Pictures are twice this. |
| `Fps` | 30 | Frames a second. When the game runs slower, frames repeat so the video keeps time. |
| `Quality` | 90 | JPEG quality of the frames. |
| `Seconds` | 10 | How long the tablet's recordings run. |
| `Ffmpeg` | (empty) | Path to `ffmpeg.exe`; empty looks on PATH. Without ffmpeg, recordings stay as numbered frames. |
| `KeepFrames` | false | Keep the frames after the MP4 is made. |
| `Sound` | Auto | `Auto`, `Game`, `Pc` or `Off`; see above. |
| `Font` | `C:\Windows\Fonts\arialbd.ttf` | The font for labels, captions and cards. |
| `Watermark` | (empty) | Text in the top corner of every take. |
| `CardColour`, `Accent` | `#2a1c12`, `#F0B060` | Card background, and the colour of card titles. |
| `Outro` | (empty) | Text for a closing card on compiled videos. |
| `Fade` | 0.3 | Seconds each take fades in and out. |
| `Replay` | false | Instant replay on (only takes effect for admins). |
| `ReplaySeconds`, `ReplayFps`, `ReplayWidth` | 30, 15, 960 | How much instant replay keeps, how often, and how wide (16:9). |

On the server, under `[Reel]`: `Roles` (`owner, moderator`), the roles in users.json that may turn on instant replay.

Frames are saved and the MP4 is made on a background thread, so the game doesn't wait on the disk. Rendering a
camera still costs a frame's worth of drawing each time it films, so expect a lower frame rate while recording.

## Building

Set `GameDir` (a server install) and `ClientGameDir` (a client install) in `Local.props`, put `TabletUILib-PC.dll`
from its releases in `lib/` as `TabletUILib.dll`, then `dotnet build Reel.slnx -c Release`.

The build runs on GitHub Actions against [att-stubs](https://github.com/ChatonIsHere/att-stubs), and each push to main is released as `YY.M.N`.

Icon: <a href="https://www.flaticon.com/free-icons/film-reel" title="film reel icons">Film reel icons created by Magnific - Flaticon</a>
