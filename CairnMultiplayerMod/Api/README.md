# CairnMP managed extension API

`CairnMultiplayer.Api` lets another MelonLoader mod take part in a CairnMP
session without touching Steam, peers or packets. Your mod declares typed
commands, replicated state, events and streams. CairnMP negotiates
compatibility when a player joins, routes every command to the host, and
replicates what the host commits.

> [!NOTE]
> The public API version is `MultiplayerApi.Version == 2`. It is independent of
> both the CairnMP release version and the wire protocol version. Version 2 only
> adds members: a mod built against version 1 keeps working.
>
> Check the version you need with `>=`, never `==`: a mod that requires exactly
> version 1 turns itself off on version 2. `Version` is a constant, so your code
> sees the value it was compiled against. Read the installed value with
> `MultiplayerApi.InstalledVersion`. It is new in version 2: a mod that also
> runs on version 1 reads it with
> `(int)typeof(MultiplayerApi).GetField(nameof(MultiplayerApi.Version)).GetRawConstantValue()`.

To start a new mod, clone the
[cairnmp-mod-example](https://github.com/CairnMP/cairnmp-mod-example)
repository: it builds a working integration you can rename and extend. The
[source example](../../examples/ManagedExtensionExample/) in this repository is
a shorter, single-file version.

## Contents

- [Reference CairnMP](#reference-cairnmp)
- [Register an extension](#register-an-extension)
- [Choose the right primitive](#choose-the-right-primitive)
- [Send authoritative commands](#send-authoritative-commands)
- [Replicate state](#replicate-state)
- [Let players own a value](#let-players-own-a-value)
- [Publish transient events](#publish-transient-events)
- [Stream real-time data](#stream-real-time-data)
- [Understand transactions](#understand-transactions)
- [Stay on the game thread](#stay-on-the-game-thread)
- [Serialize payloads](#serialize-payloads)
- [Observe sessions and players](#observe-sessions-and-players)
- [Talk to the local player](#talk-to-the-local-player)
- [Move players](#move-players)
- [Run an activity of your own](#run-an-activity-of-your-own)
- [Safety defaults](#safety-defaults)
- [Live alongside CairnMP](#live-alongside-cairnmp)
- [Checklist before you publish](#checklist-before-you-publish)

## Reference CairnMP

The API ships inside `CairnMultiplayerMod.dll`, in the game's `Mods` folder once
CairnMP is installed. Reference it without copying it into your build output,
next to MelonLoader:

```xml
<ItemGroup>
  <Reference Include="CairnMultiplayerMod">
    <HintPath>$(CairnDir)/Mods/CairnMultiplayerMod.dll</HintPath>
    <Private>false</Private>
  </Reference>
  <Reference Include="MelonLoader">
    <HintPath>$(CairnDir)/MelonLoader/net6/MelonLoader.dll</HintPath>
    <Private>false</Private>
  </Reference>
</ItemGroup>
```

Target `net6.0`: MelonLoader hosts mods in .NET 6. Never ship
`CairnMultiplayerMod.dll` or `CairnMultiplayerShared.dll` with your mod; players
get them from CairnMP.

### Optional or required dependency

If your mod must also run without CairnMP, keep every `CairnMultiplayer.Api`
reference in a separate class, and call it from a method that catches the
missing assembly:

```csharp
[assembly: MelonOptionalDependencies("CairnMultiplayerMod")]

public override void OnInitializeMelon()
{
    try { MultiplayerIntegration.Register(); }
    catch (FileNotFoundException) { LoggerInstance.Msg("CairnMP not installed: solo only."); }
}

internal static class MultiplayerIntegration
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Register() { /* every CairnMultiplayer.Api call lives here */ }
}
```

The runtime resolves `CairnMultiplayerMod` when it first compiles
`MultiplayerIntegration.Register`. Without CairnMP, that call throws, and your
mod keeps running solo. `NoInlining` stops the JIT from compiling the API calls
into `OnInitializeMelon`, outside the `try`. If your mod is useless without multiplayer, use
`[assembly: MelonAdditionalDependencies("CairnMultiplayerMod")]` instead, and
let MelonLoader refuse to load it when CairnMP is missing.

## Register an extension

Register once, during your mod's initialization, before the player hosts or
joins a lobby:

```csharp
using CairnMultiplayer.Api;

var extension = MultiplayerApi.RegisterExtension(new ExtensionRegistration(
    "com.example.shared-goals",
    new Version(1, 2, 0))
{
    DisplayName = "Shared Goals",
    Requirement = ExtensionRequirement.Optional,
    MinimumPeerVersion = new Version(1, 0, 0),
    MaximumPeerVersion = new Version(1, 9, 99),
});
```

`RegisterExtension` throws when:

- the ID is not 3 to 64 lowercase ASCII characters, starting with a letter or a
  digit and using only letters, digits, `.`, `-` and `_`;
- the ID is `cairnmp`, or starts with `cairnmp` and a separator (`cairnmp.core`,
  `cairnmp-chat`): those are reserved for CairnMP itself;
- `Version` is missing, or `MinimumPeerVersion` is greater than
  `MaximumPeerVersion`;
- `DisplayName` is longer than 64 characters;
- the player is already in a lobby;
- the same ID is already registered, by your mod or another one.

Use a reverse-domain ID you own, such as `com.yourname.yourmod`. If you started
from an example, rename its ID: two mods that keep `com.example.team-cheers`
cannot both load.

`DisplayName` is optional. A player who cannot join because of your mod reads
it, with the ID, instead of the ID alone.

### Compatibility

When a player joins, the host compares its manifest with the joining player's.
Each side's range must accept the other side's version: the host's
`MinimumPeerVersion`/`MaximumPeerVersion` must accept the client's `Version`,
and the client's range must accept the host's. An empty bound accepts any
version.

A bound compares only the components you write. `MaximumPeerVersion = new
Version(1, 9)` accepts every `1.9.x`, and `MinimumPeerVersion = new Version(1, 2)`
accepts `1.2.0` and later. A missing component of a peer's version counts as `0`.

| Case | `Optional` | `Required` |
| --- | --- | --- |
| Both sides compatible | Enabled for that player | Enabled for that player |
| Missing on the client | Player joins, extension off for them | Host rejects the player |
| Missing on the host | Player joins, extension off for them | Host rejects the player (when the client requires it) |
| Versions incompatible | Player joins, extension off for them | Host rejects the player |

The host then tells every admitted client which extensions are enabled for
each player. Check `extension.IsEnabledForPlayer(playerId)` before you show a
player something that depends on an optional extension.

Bump your extension `Version` when you change a contract, and narrow the peer
range when the change is incompatible: renaming a command, state or event, or
changing a payload's shape, breaks players on the old version.

## Choose the right primitive

| Primitive | Use it when… | Replayed to late joiners? |
| --- | --- | ---: |
| Command | A player asks the host to validate and apply an intention. | No |
| State | A current value must stay true, including for players who join later. | Yes |
| Owned state | Each player keeps a value of their own, such as a status, that the host checks. | Yes |
| Event | Peers need a one-off notification, sound or effect. | No |
| Stream | Every player sends a value many times a second, such as a position. | No |

Command, state, event and stream IDs follow the extension ID rules, from 1 to 64
characters, and must be unique within the extension. Registering the same ID
twice throws. Register them all at startup, right after `RegisterExtension`:
every peer must know the same contracts.

## Send authoritative commands

A command carries a player's intent. Only the host runs its handler, on the game
thread:

```csharp
var score = extension.RegisterState<int>("score");
var scored = extension.RegisterEvent<int>("scored");

var addScore = extension.RegisterCommand<int>("add-score", context =>
{
    if (context.Request is < 1 or > 10)
    {
        context.Reject("Score increment must be between 1 and 10.");
        return;
    }

    score.TryGet(out var current);
    context.Set(score, current + context.Request);
    context.Broadcast(scored, context.Request);
});
```

`context.Sender` is the player who sent the command; a client cannot claim to
be someone else. `context.Request` comes from that player's machine: treat it
as untrusted, check every value, and call `Reject` rather than throwing.
`context.Request` is never `null`: CairnMP rejects a request that does not
decode, or decodes to `null`, before your handler runs.

`Send` delivers the host's decision to a callback, on the game thread:

```csharp
addScore.Send(2, result =>
{
    if (!result.Committed)
        LoggerInstance.Warning($"Score refused: {result.Reason}");
});
```

Use `Send(request)` without a callback when you do not need the answer: CairnMP
logs a command that does not commit.

| `CommandStatus` | Meaning |
| --- | --- |
| `Committed` | The host accepted the command and published its effects. |
| `Rejected` | The handler called `Reject`, or CairnMP refused the command: unknown command, extension off for that player, payload too large, malformed request, rate limit reached, state limit reached. `Reason` says which. |
| `Failed` | The request could not be serialized, or the handler threw. |
| `TimedOut` | The host did not answer within 10 seconds. |
| `Unavailable` | Not in a session, the host has not admitted this player yet, the session ended while waiting, or the extension was disabled for the session. |

When the local player is the host, `Send` runs the handler and calls your
callback before it returns. On a client, the callback runs once the host's
answer arrives. The host answers at once, so the answer can arrive before a
large state the command set: read new values in the state's `Changed`
handler. `SendAsync` returns the same answer as a task; read
[Stay on the game thread](#stay-on-the-game-thread) before you await it.

The host can also commit an update on its own initiative, for example to reset
a value when its session starts:

```csharp
if (MultiplayerApi.IsHost)
    extension.Commit(context => context.Set(score, 0));
```

`Commit` returns a `CommandResult` right away. It returns `Unavailable` on a
client.

## Replicate state

The host keeps state and replays it automatically to players who join later:

```csharp
score.Changed += change =>
{
    if (!change.Removed)
        Log($"Score revision {change.Revision}: {change.Value}");
};
```

- `context.Set(state, value)` writes global state, and `context.Remove(state)`
  clears it.
- `context.SetForPlayer(state, playerId, value)` and `RemoveForPlayer` write
  state scoped to one CairnMP player ID. `change.ScopePlayerId` is that ID, or
  `0` for global state.
- Player-scoped state is removed automatically, with a `Changed` notification,
  when that player leaves.
- Every peer reads its latest copy with `TryGet` or `TryGetForPlayer`, or with
  `Get(fallback)` and `GetForPlayer(playerId, fallback)` when a default value
  will do. `PlayerValues` holds every player-scoped value by player ID, which
  is handy for a lobby leaderboard. Updates arrive in order; a stale revision is
  ignored.
- A value can take up to 1 MiB once serialized. Above 48 KiB, the host sends it
  in pieces, at a pace that leaves room for the climbers' own sync: a 1 MiB
  value takes about 8 seconds to reach each player. `Changed` fires once the
  whole value has arrived. If the host changes it again before then, players
  skip straight to the newer value.
- When the session ends, every copy is cleared without a `Changed`
  notification. Subscribe to `MultiplayerApi.SessionEnded` to reset your own
  view.

Only a command handler or `extension.Commit` on the host can change state.

## Let players own a value

An owned state holds one value per player, which that player sets for
themselves: a status, a loadout, the level they have loaded. The host checks
each write, then stores it under the sender's ID, so no player can write
another's value:

```csharp
var status = extension.RegisterOwnedState<GymStatus>("status",
    (sender, value) => value.Note?.Length > 80 ? "Note too long." : null);

status.SetMine(new GymStatus { Phase = "ready" });
status.Changed += change => RefreshCard(change.ScopePlayerId);
```

- The check runs on the host, on the game thread. Return `null` to accept the
  value, or the reason to refuse it: `SetMine`'s callback receives it as a
  `Rejected` result. Without a check, the host stores any value that decodes.
  A check that throws refuses the value and is logged, without counting toward
  the [circuit breaker](#the-circuit-breaker).
- `SetMine` and `RemoveMine` never throw. Without a callback, a write the host
  refuses is logged. A `null` value fails locally; clear a value with
  `RemoveMine` instead.
- Every peer reads the values with `TryGetForPlayer`, `GetForPlayer` and
  `PlayerValues`. Late joiners receive every value, and a player's value is
  removed when they leave.
- Each write is a command: it counts toward the command rate limit, and its
  value is limited to 48 KiB once serialized.
- The ID shares its namespace with `RegisterState`, not with
  `RegisterCommand`.

## Publish transient events

Events are not kept. Use them for effects that a player joining later does not
need to see:

```csharp
scored.Received += message =>
    Log($"Player {message.SourcePlayerId} scored {message.Payload}");
```

`SourcePlayerId` is the player whose command produced the event, or the host
for `Commit`. `Broadcast` reaches every peer that has the extension enabled,
including the host and the sender.

`SendTo` sends an event to one player, or to a list of players, and to nobody
else:

```csharp
context.SendTo(hint, context.Sender.Id, "The top hold is loose.");
context.SendTo(regroup, teamIds, new Regroup { Camp = "Arch" });
```

The host receives it only when it is one of those players. A player who is not
in the session, or does not have the extension, is skipped.

Use replicated state instead whenever a player joining later must know the
current value.

## Stream real-time data

A stream carries values a player sends many times a second, such as the
position of an object they hold. It skips the host's validation: any player
can send, and the host relays the payload to every other player with the
extension.

```csharp
var cursor = extension.RegisterStream<CursorPosition>("cursor");
cursor.Received += message => MoveCursor(message.SourcePlayerId, message.Payload);

// Every frame, or as often as the value changes:
cursor.Send(new CursorPosition { X = x, Y = y });
```

- Nothing is guaranteed. A payload can be lost or arrive out of order, and a
  player who joins later never sees earlier ones. Send the full value each
  time, not a change.
- `Send` never throws. It returns `false` outside a ready session, when the
  extension is off for the local player, or when the serialized value is
  larger than 900 bytes. Use a compact codec: JSON gets large fast.
- The sender never receives its own payloads.
- The host relays up to 60 payloads a second per player and stream, after a
  burst of 30, and drops the rest.
- A payload that does not decode is dropped and logged. It never counts toward
  the [circuit breaker](#the-circuit-breaker), since another player's mod may
  have sent it. Any player can send anything: check the values in `Received`.

## Understand transactions

`Set`, `Remove`, `Broadcast`, `SendTo` and `AfterCommit` stage changes. CairnMP publishes
nothing until the handler returns, then applies states, then events, then the
`AfterCommit` actions, in the order you staged them.

The whole transaction is discarded when:

- the handler calls `Reject`;
- the handler throws;
- a staged payload fails to serialize, or is larger than its
  [limit](#serialize-payloads);
- the extension would hold more than 4 MiB of state in total.

Cairn or Unity changes cannot be rolled back. Make them in `AfterCommit`, so
they only happen once the managed state is committed:

```csharp
context.AfterCommit(() => ShowBanner("Goal complete!"));
```

`AfterCommit` runs on the host only. To change the game on every peer, react to
the state change or the event in each peer's `Changed` or `Received` handler.

An exception in an `AfterCommit` action is caught and logged, but cannot undo
the committed state.

### The circuit breaker

Each exception from a handler, a `Commit` callback, an `AfterCommit` action, or
a state or event from the host that fails to deserialize counts as one failure
for your extension. A malformed request from a client, a value an owned state's
check throws on, or a commit that would go over the 4 MiB state limit, does not
count: it is rejected, so one modified client cannot switch your extension off
for the whole lobby.
A successful command resets the count. After three failures in a row, CairnMP
disables your extension on that peer for the rest of the session, and
`MultiplayerApi.ExtensionDisabled` fires there with your extension ID and a
reason. A disabled host answers further commands with `Unavailable`; a disabled
client ignores the extension's state and events. Exceptions thrown by your own
`Changed` and `Received` subscribers are logged but do not count.

Validate input and `Reject` it instead of throwing, so one bad request cannot
switch your extension off for everyone. CairnMP logs every failure with its
stack trace under `[Extensions:<your id>]` in `MelonLoader/Latest.log`.

## Stay on the game thread

CairnMP calls command handlers, `Changed`, `Received` and the
`MultiplayerApi` session events on the game thread. You may touch Cairn and
Unity objects there.

The callback of `Send` runs on the game thread too. An `await` on `SendAsync`
is different. MelonLoader does not provide a Unity `SynchronizationContext`, so
the code after `await` can resume on a worker thread. Touching a Unity object
there can crash the game natively. Prefer `Send` with a callback. If you need
the task, keep it and read it from your `OnUpdate`:

```csharp
private Task<CommandResult> _pending;

public void RequestPoint() => _pending ??= addScore.SendAsync(1);

public override void OnUpdate()
{
    if (_pending is not { IsCompleted: true }) return;
    var result = _pending.Result;
    _pending = null;
    if (!result.Committed)
        LoggerInstance.Warning($"Rejected: {result.Reason}");
}
```

Logging from a worker thread is safe. Anything that touches the game is not.

## Serialize payloads

Payloads use `PayloadCodec<T>.Json` by default, built on `System.Text.Json`
with its default options: only public properties are serialized, and names are
case-sensitive. Plain classes with public `get`/`set` properties are the
simplest payloads. Use a custom codec for a compact format or explicit schema
migration:

```csharp
var codec = new PayloadCodec<MyPayload>(Serialize, Deserialize);
var command = extension.RegisterCommand("custom", Handle, codec);
```

`Serialize` turns a value into bytes, and `Deserialize` turns bytes back into
a value, or throws when the bytes are invalid. A deserialized payload can still
hold any value: a missing JSON property becomes its default, and a modified
client can send numbers far out of range. Check values in the handler.
Public fields are not serialized by the default JSON codec: use properties.

> [!IMPORTANT]
> A serialized command or event is limited to **48 KiB**, a state to **1 MiB**,
> and a stream payload to **900 bytes**. Keep state small: it is resent in full
> on every change and to every late joiner, and every peer deserializes it on
> the game thread.

## Observe sessions and players

| Member | Purpose |
| --- | --- |
| `IsConnected`, `IsHost` | Whether the local player is in a session, and whether they host it. |
| `IsSessionReady` | The host has admitted the local player: commands now reach it. |
| `LocalPlayer`, `Players` | The local player and the current roster. |
| `TryGetPlayer(id, out player)` | One player of the roster, by ID. |
| `TryGetPresence(id, out presence)` | What that player is doing (`InMenu`, `Loading`, `InGame`, `Bivouac`, or `Unknown`) and their scene. |
| `PlayerPresenceChanged` | A player's activity or scene changed, the local player's included. |
| `TryGetPlayerPose(id, out pose)` | Where that player stands and faces, on this player's screen. |
| `TryGetLobby(out lobby)` | The lobby's room code, mode, world, size, and whether it is public. |
| `IsLobbyPanelOpen`, `TryOpenLobbyPanel()` | Whether CairnMP's lobby panel is on screen, and opening it. |
| `InstalledVersion` | The API version of the CairnMP installed with the game. |
| `SessionReady` | The local player is in a session and the API can be used. |
| `SessionEnded` | The session is over; pending commands completed as `Unavailable` and state was cleared. |
| `PlayerJoined`, `PlayerLeft` | Roster changes. |
| `ExtensionDisabled` | The circuit breaker disabled an extension on this peer. |

`MultiplayerPlayer.Id` is a CairnMP player ID, valid for the current session
only. It is not a Steam ID; CairnMP never exposes Steam IDs to extensions.

`SessionReady` fires once per session. If your mod subscribes late, check
`IsSessionReady` first.

`PlayerPresence.SceneName` is the gameplay scene CairnMP reports for that
player, such as `2_Kami`. It is the last gameplay zone that player's game
loaded, which is not always where they stand: Cairn loads the zones around the
climber, so two climbers side by side can report different ones. It also lags
behind a scene your mod loads itself. Read the pose to know where a player is,
and keep your own mode or level in an [owned state](#let-players-own-a-value).

`TryGetPlayerPose` reads any player who is in game, the local one included.
`Position` is the climber's body root, about hip height: the point CairnMP
builds each climber's animation from, the same for every player. When
`pose.FromBody` is true, it follows their body as your game draws it this
frame, smooth enough for a camera to follow. While your game does not show
them, during a load for instance, it is where their last animation frame put
it, and `FromBody` is false. Call it on the game thread: elsewhere it returns
false.

`LobbyInfo.RoomCode` is the code friends type to join. Show it to the local
player, and never send it anywhere: anyone who holds it can join.

`TryOpenLobbyPanel` opens CairnMP's lobby panel from the main menu, as
CairnMP's own shortcut does, and returns false anywhere else. While
`IsLobbyPanelOpen` is true, leave keyboard and controller input to the panel.

## Talk to the local player

Your mod can write in CairnMP's chat, add its own chat commands, and show short
lines on screen, in a session or in solo. All of it stays on the local player's
screen: send an event or replicate state to reach the others. Call these on the
game thread.

```csharp
extension.AddChatLine("Round 2 starts in 10 seconds.");

IDisposable scoreCommand = extension.RegisterChatCommand("score", "/score <player>",
    "Shows a player's score.", args => ShowScore(args.Trim()));

extension.ShowMessage("round", "Round 2: reach the arch first.", 5f);
extension.HideMessage("round");
```

- `AddChatLine` writes a line as CairnMP's own notices are. Mods cannot read
  what players type.
- `RegisterChatCommand` adds `/score` to the chat and lists it in `/help` with
  its usage and description. Tab completes each `<player>` of the usage. The
  handler receives the text after the name. A name is 1 to 32 ASCII letters,
  digits, `-` or `_`. A name CairnMP or another mod has is refused with an
  `InvalidOperationException`. Register commands once CairnMP has started, from
  `OnLateInitializeMelon` or later. Dispose the result to remove the command.
- If the handler throws, the chat shows `/score failed.` and CairnMP logs the
  exception under `[Extensions:<your id>]`.
- Outside a session, Enter opens the chat in play only while at least one mod
  has a command, so solo play without such a mod is unchanged.
- `ShowMessage` shows a line at the top left of the screen for the given
  number of seconds. Showing the same ID again replaces it. Message IDs follow
  the contract ID rules and belong to your mod: they never reach CairnMP's
  messages or another mod's. When a session ends, CairnMP clears the screen
  lines, yours included.
- Text shows as written: line breaks become spaces, and rich-text tags show
  as typed. A line stops at 200 characters in the chat and 120 on screen.

## Move players

On the host, `TeleportPlayer` moves a player who is in game, as `/bring` does:

```csharp
// In a host command handler: move the sender once the transaction commits.
context.AfterCommit(() => extension.TeleportPlayer(context.Sender.Id, StartLine, 90f));
```

- The host's own climber moves at once. Any other player gets the request
  `/bring` sends. Their game still refuses while they climb, fall or rest in a
  bivouac, and tells them in the chat.
- The climber lands on the floor under the position, within a few metres, while
  Cairn's black screen hides the move. In another zone, Cairn's loading screen
  hides it instead.
- It returns false off the host or the game thread, for a player who is not in
  game, and for a position that is outside the world or not a number. A bad
  position is refused and never thrown, so a request built from a player's
  input cannot count toward the circuit breaker.
- True means the host's climber is on the way, or the request left. It does
  not confirm the move: the climber can still start climbing before the screen
  is dark. Read the pose to check.
- A pose's `Position` is at hip height. Aimed at it, a teleport lands on the
  floor where that climber stands: aim a little beside them to keep the two
  apart.

## Run an activity of your own

A mod that runs an activity of its own, such as a training room or a
mini-game, can turn some CairnMP functions off for the local player while it
lasts:

```csharp
private IDisposable _gymContext;

private void EnterGym() => _gymContext = extension.RequestContext(new SessionContext
{
    RopeLinking = false,
    HeldDeaths = false,
    PitonSync = false,
});

private void LeaveGym()
{
    _gymContext?.Dispose();
    _gymContext = null;
}
```

| Function | On, the default | Off |
| --- | --- | --- |
| `RopeLinking` | The rope control ties the climber to a teammate, and its prompt shows. | The control no longer ties the climber in, and its prompt stays hidden. It still unties them, the cut prompt still shows, and the rope's own safety, which unties a climber who leaves or dies, stays on. A teammate can still tie in to them. |
| `HeldDeaths` | A death waits on the death screen while a teammate can still help. | The death plays out at once, as in solo, and the lobby hears the climber is out. |
| `PitonSync` | The climber's pitons reach the lobby, and the other climbers' pitons show. | CairnMP does neither. Pitons still on the wall when it turns back on reach the lobby then: take your activity's pitons off before you dispose the context. |

- A context holds until you dispose it, from one session to the next. Request
  and dispose it on the game thread.
- With several contexts held, by your mod or others, a function is off as soon
  as one of them turns it off.
- A context changes the local player's game only. If the other players' games
  must know, share it, for instance in an [owned state](#let-players-own-a-value).
- The [circuit breaker](#the-circuit-breaker) stops only your mod's traffic:
  the contexts it holds stay until you dispose them.

## Safety defaults

- All extension traffic goes through the host. Everything but streams is
  reliable and ordered.
- The host sends each player at most about 128 KiB a second of extension
  traffic, each mod in turn, so one mod's large state never holds back another
  mod. While a player is more than 8 MiB behind on a mod's traffic, that mod's
  commands and `Commit` calls answer `Unavailable` without reaching your
  handler.
- Commands time out locally after 10 seconds without an answer from the host.
- A player may send at most 120 calls to the same command every 10 seconds;
  further calls are `Rejected` until the window ends.
- Unknown commands and disabled extensions are rejected without ending the
  session.
- Exceptions in your code are isolated from CairnMP and from other extensions.
- Steam IDs, peers, packet writers and transport objects are not exposed.

## Live alongside CairnMP

CairnMP patches Cairn too. These points keep two mods from fighting over the
same game objects.

- **Harmony.** Every CairnMP patch is listed, with its uninstall path, in
  [`Internal/Game/GamePatchRegistry.cs`](../Internal/Game/GamePatchRegistry.cs).
  Some prefixes skip Cairn's method. Those a climbing, editor or menu mod is
  most likely to meet:
  - every climber's walking and reaching methods on `WalkingPawnController`
    and `ClimbingV2PawnController`, while the local climber braces to hold a
    falling Rope Team partner;
  - `PauseMenu` and the `TimeManager` pause requests, while Cairn's pause menu
    is open during a session, so the game keeps running for everyone;
  - the revive prompt of `NetplayRemotePlayerInteractionProvider`, always:
    CairnMP's remote climbers use Cairn's netplay climber.

  `MainMenuModeSelectElement.GetButtons` gets a postfix that adds the
  Multiplayer button after Story. A postfix on the same methods is the safest
  choice. If your mod must skip one of them too, test it in a session.
- **Main menu.** Add your button the way CairnMP does: a postfix on
  `MainMenuModeSelectElement.GetButtons` that appends to the result. Do not
  rely on button positions: CairnMP inserts its own. While the Multiplayer
  panel is open, CairnMP hides the mode-select container, your button included.
- **Climbers.** CairnMP's remote climbers are named `MP_Ghost_<id>_<name>`.
  Their body carries the colliders Cairn's prompts use. Skip them in your
  raycasts and object searches. The local player is always
  `PawnManager.Instance.MCGameObject`.
- **Input.** CairnMP sets `InputManager.disabledInputs` while its chat is open
  or the controller's `View/Share` modifier is held, and restores it afterwards.
  `F10` releases it outright.
- **Keys.** CairnMP's keyboard shortcuts are listed in
  [`Internal/Game/ShortcutGuide.cs`](../Internal/Game/ShortcutGuide.cs). `F5`,
  `F6` and the push-to-talk key are configurable. During a session, a left click
  in a free camera such as the eagle view places a ping. Give your own actions
  configurable keys.

## Checklist before you publish

- [ ] The extension ID is yours (not an example's), and the version range
      matches what you tested.
- [ ] Every command handler checks its request and rejects bad values.
- [ ] Game changes happen in `AfterCommit`, `Changed`, `Received` or a `Send`
      callback, never after an `await`.
- [ ] Late joiners get what they need from state, not from events.
- [ ] Your mod loads and plays solo without CairnMP, or declares it as a
      required dependency.
- [ ] You tested with two clients: host and client, a late joiner, a player
      leaving mid-action.
