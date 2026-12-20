# Discord integration

A design draft, not built yet. Phase 1 below is what ships today on the Experimental channel; the rest is the proposal.

## Where it stands (phase 1)

Quick access has four Discord tiles (`GameMenuSurface.DiscordTiles.cs`, `DiscordClient`, `DiscordRules`). Discord brings
Discord's window up. Discord mute, Discord deafen and Discord overlay press F18, F19 and F20, which the player has to
set in Discord's keybinds first. Scarlett never talks to Discord.

What is wrong with it:

- **Blind.** Scarlett can't see whether Discord is muted, deafened or in a call, so the tiles say "Mute or unmute" and
  can only toggle. Nothing can show who is talking.
- **Set up by hand.** Three keybinds to record in Discord, on a device with no keyboard. Scarlett can't tell whether
  they are set, so a press that does nothing looks the same as one Discord ignored.
- **Fragile.** Keys don't reach a game that runs as administrator, and the card has to close before each press.

## The proper route: Discord's local RPC server

Every Discord client runs an RPC server for local programs, on the named pipe `\\?\pipe\discord-ipc-{0..9}`. It is
the documented way to read and set the client's voice state
([RPC](https://docs.discord.com/developers/topics/rpc)). What it gives, against the list above:

| Need | RPC |
|---|---|
| Is the player muted or deafened | `GET_VOICE_SETTINGS`, and `VOICE_SETTINGS_UPDATE` as it changes |
| Mute or deafen (set, not toggle) | `SET_VOICE_SETTINGS` with `mute` / `deaf` |
| Which call the player is in | `GET_SELECTED_VOICE_CHANNEL`, `VOICE_CHANNEL_SELECT` |
| Who is in it, who is talking | `VOICE_STATE_CREATE/UPDATE/DELETE`, `SPEAKING_START/STOP` |
| Leave the call | `SELECT_VOICE_CHANNEL` with a null channel |
| Microphone and speaker volume | `SET_VOICE_SETTINGS` `input.volume` / `output.volume` |

No keys are pressed, so there are no keybinds to set and a game running as administrator is no obstacle. There is no
RPC command for Discord's overlay: that tile keeps its key.

### The catch: who may use it

The scopes this needs (`rpc`, `rpc.voice.read`, `rpc.voice.write`) are "only available to approved partners"
([OAuth2 scopes](https://docs.discord.com/developers/topics/oauth2)). An app Discord hasn't approved can be authorized
only by its testers, at most 50 people. Discord's docs point new projects at the Social SDK instead, but its voice only
covers calls in lobbies the app itself creates: it can't see or mute the player's ordinary Discord call, so it doesn't
do this job.

Three ways to get access:

1. **Scarlett's own Discord app, approved by Discord.** One "Authorize" press in Discord and it works for everyone.
   Needs Discord to say yes, and they may not be taking new apps. Until then the same app serves up to 50 testers.
2. **The player's own Discord app.** A player makes an app at discord.com/developers (two minutes, on a phone is fine)
   and types its client ID, digits only, into Scarlett. They are that app's owner, so they may authorize it for
   themselves. This is how community controller tools do it. Works for anyone today, but it is a set-up step only keen
   players will take.
3. **Borrowing another app's client ID** (Discord's own StreamKit ID, as some overlays do). Works for everyone with no
   approval. Rejected: it passes Scarlett off as another app, and Discord can end it any day.

**Decided:** build on RPC and ask Discord for approval (1). Whether (2) ships alongside it, so that the feature doesn't
wait on the answer, is still open. Scarlett's client ID is the default; with (2), Settings takes the player's own
instead. The key tiles stay as the fallback for everyone who hasn't connected. If Discord says no, the proper route
stays an opt-in for testers and for players who make their own app; that is the honest ceiling of this design.

### Getting approval

Discord's docs describe no application form for these scopes, so the request goes to Developer Support
(support-dev.discord.com), and the answer may be slow or no. What the request needs:

1. **Scarlett's Discord app**, made at discord.com/developers/applications: named Scarlett, with the icon, a short
   description, and the website's privacy and terms pages. Owned by a team rather than one account, so that it
   doesn't hang on one login. Public Client turned on (OAuth2 page). Its client ID goes in `DiscordAuth.ClientId`;
   client IDs aren't secret. While that is empty, Connect shows as "Coming soon", as Xbox sign-in does.
2. **Testers.** Up to 50 Discord accounts added to the app's tester list. They are who can use phase 1 before
   approval, and a working build in their hands is the best argument for it.
3. **The ask**, kept narrow: `rpc.voice.read` and `rpc.voice.write` only, to show and set the player's own mute and
   deafen and to show their current call. No messages, no notifications. Open source, so Discord can read exactly
   what is done with them.

Also rejected: reading Discord's local storage (the account's token is there) and loading code into Discord's client.

## Design

Same split as the rest of the code: rules with no Windows calls, linked into the tests, and thin services around them.
New files under `Scarlett/Services/Discord/`; the existing two move there.

- **`DiscordIpc`**: the pipe. Finds the first pipe that answers, sends the handshake, frames messages (opcode and
  length as two 32-bit integers, then JSON), answers pings, matches replies to commands by nonce and hands events on.
  Reconnects with a growing wait, and at once when a Discord tile comes on screen.
- **`DiscordAuth`**: `AUTHORIZE` over the pipe with a PKCE challenge, then the code is exchanged at
  `discord.com/api/oauth2/token` with no client secret (Discord allows that for any app with an S256 verifier), so
  there is no secret to ship and no server of ours in the way: the same shape as Xbox sign-in. The access and refresh
  tokens go in `SecretStore`. `AUTHENTICATE` on every connect; disconnecting revokes and deletes them.
- **`DiscordSession`**: the only thing surfaces talk to.
  - `State`: not installed, not running, not connected (and why), or connected with `Muted`, `Deafened`, `Channel`,
    `Members` and who is `Speaking`. A `Changed` event, raised on the UI thread.
  - `SetMute(bool)`, `SetDeafen(bool)`, `LeaveCall()`, `SetInputVolume`, `SetOutputVolume`.
  - Not connected: mute and deafen fall back to today's key press (`DiscordKeys`, cut out of `DiscordClient`).
- **`DiscordRpcRules`** (tested): framing, building commands, reading replies and errors, folding events into the state
  above, the PKCE challenge, when a token needs refreshing, the reconnect wait.
- **`DiscordClient`** keeps what is about the program itself: installed, running, its window, starting it.
  `RefusesKeys` isn't about Discord and moves next to `CommandCenterBridge.Keys`.

One connection is held for as long as Discord runs, not only while Quick access is open. Discord's docs say voice
settings an app changed go back to what they were when that app disconnects, so a mute set from a tile must not be
dropped by closing the card. An idle pipe costs nothing.

### What the player sees

- **Discord mute, Discord deafen**: show Muted / Unmuted and Deafened / Undeafened, lit while on, and flip in place
  when Discord changes them. A sets the state; the card stays open, as the Microphone tile's does.
- **Discord call** (new): the call's name and how many are in it; "Not in a call" otherwise. A opens a list of who is
  there, with who is talking marked, and Leave call.
- **Discord** and **Discord overlay**: as today.
- **Settings → In game → Discord**: Connect (brings Discord up for its Authorize prompt), then "Connected as …" and
  Disconnect. Under it, Use my own Discord app (the client ID) and the keys row for the fallback.
- When connecting fails because the player isn't on the app's list, Scarlett says so and offers the own-app route,
  instead of a bare error.

### Privacy

- Asks for the narrowest scopes that work: voice read and write, and `identify` for the name shown in Settings. Never
  messages, never notifications in these phases.
- Tokens only in `SecretStore`, never in the log. `ReportScrubber` gets a rule for them. Call and member names aren't
  logged or put in a report.
- Nothing leaves the device except the token exchange with Discord itself.

## Phases

1. **Connect, and tiles that know.** `DiscordIpc`, `DiscordAuth`, `DiscordSession`, the Settings rows, mute and deafen
   with real state. Experimental channel, under the existing `DiscordTiles` flag. Write to Discord for approval.
2. **The call.** The Discord call tile, its member list, Leave call, the two volumes.
3. **Beyond Quick access**, each its own decision: who is talking as an item of Scarlett's overlay; the call in the
   Game Bar widget's state; Rich Presence for games Discord doesn't detect itself (emulated ones), which needs no
   sign-in at all.

Stable when Discord approves the app, or when the own-app route has proved easy enough to stand alone.

## Not verified yet

- Whether Discord still approves apps for the `rpc` scopes, and where to ask.
- That an app's owner can authorize their own unapproved app without adding themselves as a tester.
- That `rpc.voice.read` and `rpc.voice.write` are enough without the broad `rpc` scope.
- The token exchange after a pipe `AUTHORIZE` with PKCE and no secret: whether it wants a redirect URI, and whether
  refreshing needs the app's Public Client switch (the docs say it does; the own-app steps would then include it).
- Whether a mute set over RPC really goes back when Scarlett disconnects, and how Scarlett and another RPC app (a
  Stream Deck) share voice settings, which Discord lets only one app change at a time.
- The pipe from Scarlett's packaged process, and against a Discord that runs as administrator.
- Pressing Discord's Authorize prompt with a controller alone.
