# Changelog

All notable CairnMP changes are documented here. Releases follow
[Semantic Versioning](https://semver.org/) and use the categories **Added**,
**Changed**, **Fixed**, and **Removed** where applicable.

> [!IMPORTANT]
> Beta releases may require every lobby member to run the exact same mod version,
> even when the wire-protocol number is unchanged. Read the compatibility note
> for the release you install.

## Releases

| Version | Date | Channel | Highlights |
| --- | --- | --- | --- |
| [3.0.0](#300--2026-12-21-stable) | 2026-12-21 | Stable | Rope Team for up to eight climbers, mod API version 2 and smoother `/tp` and `/bring` |
| [2.9.2](#292--2026-12-18-beta) | 2026-12-18 | Beta | No more crash at the waterfall cutscene, and `/tp` and `/bring` work again |
| [2.9.1](#291--2026-12-16-beta) | 2026-12-16 | Beta | Rope Team tents open once every climber is at the camp |
| [2.9.0](#290--2026-12-14-beta) | 2026-12-14 | Beta | Rope Team for up to eight climbers on Cairn's own rope |
| [2.8.0](#280--2026-12-11-stable) | 2026-12-11 | Stable | Rope Team rebuild, controller radial menu and a redrawn multiplayer panel |
| [2.7.1](#271--2026-12-07-beta) | 2026-12-07 | Beta | Higher frame rate in multiplayer sessions |
| [2.7.0](#270--2026-11-22-beta) | 2026-11-22 | Beta | Rope Team saves wherever Cairn allows |
| [2.6.0](#260--2026-11-21-beta) | 2026-11-21 | Beta | Rope Team pitons work again after a staff unclip |
| [2.5.0](#250--2026-11-10-beta) | 2026-11-10 | Beta | Rope Team piton chain and a controller radial menu |
| [2.4.4](#244--2026-11-07-stable) | 2026-11-07 | Stable | The 2.4.2 and 2.4.3 fixes on the stable channel |
| [2.4.3](#243--2026-11-05-beta) | 2026-11-05 | Beta | New Story saves keep their difficulty instead of turning into Summit |
| [2.4.2](#242--2026-11-04-beta) | 2026-11-04 | Beta | Main menu label and partner rope line fixes |
| [2.4.1](#241--2026-10-30-stable) | 2026-10-30 | Stable | First stable build for Cairn 1.1.593 |
| [2.4.0](#240--2026-10-30-beta) | 2026-10-30 | Beta | Lobbies that climb the Deep Water DLC worlds |
| [2.3.2](#232--2026-10-29-beta) | 2026-10-29 | Beta | Cairn 1.1.593 support and a rope that no longer reads 0 m |
| [2.3.1](#231--2026-10-15-beta) | 2026-10-15 | Beta | Game modes, races and rescues that keep their word |
| [2.3.0](#230--2026-09-18-beta) | 2026-09-18 | Beta | Game modes, downed climbers and a rebuilt panel |
| [2.2.17](#2217--2026-09-18-stable) | 2026-09-18 | Stable | Streaming crash mitigation and realistic voice occlusion |
| [2.2.16](#2216--2026-09-17-stable) | 2026-09-17 | Stable | Controller support and conflict-free player ropes |
| [2.2.15](#2215--2026-09-17-beta) | 2026-09-17 | Beta | Stable harness ropes and cross-platform spatial voice |
| [2.2.14](#2214--2026-09-16-beta) | 2026-09-16 | Beta | Free Roam button initialization fix |
| [2.2.13](#2213--2026-09-16-beta) | 2026-09-16 | Beta | Free Roam multiplayer launch fix |
| [2.2.12](#2212--2026-09-16-beta) | 2026-09-16 | Beta | RE-verified native integration |
| [2.2.11](#2211--2026-09-16-beta) | 2026-09-16 | Beta | Native cooperative-rope lifecycle fixes |
| [2.2.10](#2210--2026-09-15-beta) | 2026-09-15 | Beta | Profiler-guided performance and rope fixes |
| [2.2.9](#229--2026-09-13-beta) | 2026-09-13 | Beta | Smooth voice distance and direct harness ropes |
| [2.2.8](#228--2026-09-13-beta) | 2026-09-13 | Beta | Louder, clearer proximity voice |
| [2.2.7](#227--2026-09-13-beta) | 2026-09-13 | Beta | Steam lobby-result retrieval regression |
| [2.2.6](#226--2026-09-13-beta) | 2026-09-13 | Beta | Lobby browser, voice and rope fixes |
| [2.2.5](#225--2026-09-12-beta) | 2026-09-12 | Beta | Website lobby joins |
| [2.2.4](#224--2026-09-12-beta) | 2026-09-12 | Beta | Vanilla Story-mode isolation |
| [2.2.3](#223--2026-09-11-beta) | 2026-09-11 | Beta | Pause-menu audio fix |
| [2.2.2](#222--2026-09-11-beta) | 2026-09-11 | Beta | Proximity voice settings |
| [2.2.1](#221--2026-09-08-beta) | 2026-09-08 | Beta | Remote pose reliability |
| [2.2.0](#220--2026-09-07-beta) | 2026-09-07 | Beta | Item sharing and chat completion |
| [2.1.0](#210--2026-09-06-beta) | 2026-09-06 | Beta | Voice chat and feature framework |
| [1.1.0](#110--2026-08-02) | 2026-08-02 | Stable | Managed extension API and diagnostics |
| [1.0.0](#100--2026-07-11) | 2026-07-11 | Stable | First stable release |
| [0.1.37](#0137--2026-07-09-beta) | 2026-07-09 | Beta | Multiplayer save and piton fixes |

---

## [3.0.0] — 2026-12-21 (stable)

> Brings the stable channel everything from the 2.9.0 to 2.9.2 betas, plus version 2
> of the mod API and smoother `/tp` and `/bring`. The lobby protocol goes from 18 to
> **20**: every lobby member must update, and a 2.8.0 or 2.9.x player cannot join.

### Highlights since 2.8.0

- Rope Team: up to eight climbers on one rope, which is Cairn's own belay rope. Its
  pitons catch a fall for every climber on it; the highest climber places them and
  the lowest takes them back.
- Rope Team: Climbot is put away while you are tied and comes back when you untie,
  and a climber who is not tied places and takes pitons freely.
- Rope Team: the tent opens once every climber stands at the camp.
- The game no longer crashes to the desktop when the waterfall cutscene starts.
- `/tp` and `/bring` fade the screen to black and set the climber down a step beside
  the other player.
- Mod API version 2: mods can share large values with the lobby, stream positions,
  add chat commands and on-screen messages, and run activities of their own. Mods
  built for version 1 keep working.

### Added

- Mod API: version 2 adds `Send` with a callback that runs on the game thread,
  `IsSessionReady`, player lookup by ID, each player's activity and scene, and
  `Get`, `GetForPlayer` and `PlayerValues` on replicated state. Mods built for
  version 1 keep working.
- Mod API: a mod can share a value of up to 1 MiB with the lobby, such as a
  whole level layout. It reaches each player, late joiners included, in pieces
  that leave room for the climbers' own sync.
- Mod API: mods can stream values many times a second, such as a position, to
  the other players.
- Mod API: a mod can give itself a display name, which players read when they
  cannot join because of it.
- Mod API: the host can send an event to one player or a few, and nobody else
  receives it.
- Mod API: each player can keep a value of their own, such as a status, that
  the host checks and the whole lobby sees, late joiners included.
- Mod API: mods can read where each player stands, hear when a player's
  activity or zone changes, read the lobby's code, mode and world, and open
  CairnMP's lobby panel from the main menu.
- Mod API: mods can write in the chat, add their own chat commands, show short
  messages on screen, in a session or in solo, and, on the host, move a player
  as `/bring` does.
- Mod API: a mod running an activity of its own, such as a training room, can
  stop the local player tying in, and turn off held deaths and piton sharing
  for them, while it lasts. Untying and cutting the rope keep working.

### Changed

- The lobby protocol goes from 19 to **20**. Every lobby member must update.
- A player who cannot join because of a mod now reads which mod is missing or
  does not match, and which versions each side has.
- Mod API: a version bound compares only the components it spells out, so a
  maximum of `1.9` accepts every `1.9.x`.
- Mod API: a command whose request does not decode, or decodes to `null`, is
  refused before the handler runs.
- `/tp` and `/bring` fade the screen to black and back while the climber moves,
  and set them down on the ground a step beside the other player, facing the
  same way, instead of inside them.
- Other players see a teleported climber appear where they arrive instead of
  sliding there.

### Fixed

- Another mod can no longer stop CairnMP from starting by registering one of its
  reserved `cairnmp` IDs.
- A player sending malformed requests, values a mod's check cannot read, or
  filling a mod's shared state, can no longer switch off that mod's
  multiplayer features for the whole lobby.
- Mod API: a command sent before the host admits the player now answers at once
  instead of timing out after 10 seconds.
- Another climber no longer leaves an invisible obstacle where they first
  appeared.
- The spectator camera and the Rope Team role marks follow the climber, not
  the spot where they first appeared, and no longer stay under the world once
  either climber has loaded a zone.
- Rope Team: the tent no longer says "Wait for your partner." to climbers who
  stand together at the camp but reached it from different parts of the
  mountain.
- Race and ascent standings show player names as typed: a name with formatting
  tags no longer resizes or recolours the table.
- A climber teleported with `/tp` no longer floats at the height of the other
  player's hips until they walk.

## [2.9.2] — 2026-12-18 (beta)

### Fixed

- `/tp` and `/bring` move the player again, or say why they could not.
- The game no longer crashes to the desktop when the waterfall cutscene starts.

## [2.9.1] — 2026-12-16 (beta)

### Fixed

- Rope Team: resting at a bivouac no longer keeps showing "Wait for your
  partner." while every climber stands at the camp. With three or more climbers
  the tent almost never opened.

## [2.9.0] — 2026-12-14 (beta)

> The lobby protocol goes from 18 to **19**: every lobby member must update.

### Added

- Rope Team: up to eight climbers on one rope. `L` ties you to the free end of a
  climber within 1 m, and the rope runs from one climber to the next.
- Rope Team: a climber in the middle of the rope passes a piton from one side of
  the rope to the other with the take key (`P`, or a tap on `D-pad ↑`), so the
  climbers behind them stay on it.

### Changed

- Rope Team: the rope between two climbers is Cairn's own belay rope. Its pitons
  catch a fall the way they do on Climbot's rope, for every climber on the rope.
- Rope Team: the highest climber places the pitons and the lowest takes them
  back. The roles follow the climbers when they pass each other.
- Rope Team: a climber who is not tied places and takes pitons freely, so untying
  on the wall no longer leaves anyone without pitons.
- Rope Team: Climbot is put away while you are tied and comes back when you
  untie, once you hold the wall or stand on the ground. Untied, it collects
  pitons and refills your bag as it does in solo, and a partner's piton it
  collects leaves their wall too.
- Rope Team: two climbers further apart than the rope allows, after a teleport
  or a story scene, are untied and can tie again.
- Rope Team: the small cairn marks the highest climber and the flat stone the
  lowest. Climbers in the middle wear neither.
- Rope Team: with no piton on the rope between you, a partner who falls off the
  wall knocks you down if you stand on the ground. You get back up a moment
  later.
- Multiplayer panel: Rope Team lobbies hold two to eight climbers.

### Fixed

- Rope Team: recalling Climbot, or leaving the tent, no longer leaves it stuck
  halfway through collecting, with the game slowing down and its rope stretched
  across the wall.
- Rope Team: after untying, even while hanging on the rope, Climbot brings back
  the pitons left on the rope when you recall it. It used to ignore the recall
  or stop short of you, and the game slowed down once it had collected them.

### Removed

- Rope Team: the staff planted when a story scene moved the leader. The climbers
  are untied instead.
- Rope Team: tying no longer pools the carried pitons into the leader's bag.
  Every climber places from their own bag.

## [2.8.0] — 2026-12-11 (stable)

> Brings the stable channel everything from the 2.5.0 to 2.7.1 betas, plus a redrawn
> multiplayer panel. The lobby protocol goes from 16 to **18**: every lobby member must
> update, and a 2.4.x player cannot join.

### Highlights since 2.4.4

- Rope Team: rebuilt around a shared piton chain. The leader places the pitons, the
  partner takes them back, and the rope between the two climbers stops at its coil.
  (#47, @fakedude2)
- Rope Team: a dead climber stays in the session and watches until their partner
  revives them at a bivouac.
- Rope Team: saves and loads wherever Cairn itself allows. Pitons left on the wall are
  not kept in the save.
- A radial menu for the multiplayer actions on a controller: hold View/Share, aim with
  the right stick, release to choose. (#38, @Tippy-Tipster)
- Dropped items gather into a loot bag that every player can open. (#38, @Tippy-Tipster)

### Changed

- Multiplayer panel: redrawn to sit closer to Cairn's own menus. The short
  screens dock on the left and leave the scene in view; creating a climb, the
  lobby browser and the lobby use a wide panel.
- Multiplayer panel: the game mode and the lobby settings are now chosen on one
  screen instead of two.
- Multiplayer panel: the row under the cursor is lit by Cairn's cursor bar, for
  the mouse and the controller alike.
- Multiplayer panel: the lobby shows the open places, and the connection status
  and the way back stay at the bottom of the screen on every page.
- Controller radial menu: redrawn as a ring of sectors in the panel's style, one
  pictogram each. The aimed sector lights up and its name shows in the centre.

### Fixed

- Multiplayer panel: the slot arrows are greyed out while Rope Team is chosen,
  since that mode always holds two climbers.
- Multiplayer panel: creating a Rope Team lobby no longer resets the lobby size
  you had chosen for the other modes to 2.

## [2.7.1] — 2026-12-07 (beta)

### Fixed

- Multiplayer: the mod no longer looks for a nearby bivouac on every frame while
  nobody is down. This ran for every player in a session since 2.5.0 and could
  lower the frame rate.

## [2.7.0] — 2026-11-22 (beta)

### Fixed

- Rope Team: partner pitons on the wall are marked like player-placed hardware
  so Cairn can save them as normal placements instead of an invalid type.

### Changed

- Rope Team: saves and loads wherever Cairn itself allows (wall quick rest,
  autosave, pause menu, death segments). The tent-only notice is gone. Camp no
  longer rests the rope team or hands Climbot back for the write. Both climbers
  must still reach the tent together. Save files stay vanilla Cairn saves with
  no mod payload. Wall pitons placed during the climb are not kept in the save;
  Save & Quit warns first and tells the follower to collect them so they are not
  lost.

## [2.6.0] — 2026-11-21 (beta)

> A Rope Team piton fix. The lobby protocol goes from 17 to **18**: every lobby
> member must run 2.6.0, and a 2.5.0 player cannot join.

### Fixed

- Rope Team: the leader can place pitons again after a staff unclip or after
  stepping back down to the ground. Climbot no longer stays stuck belaying the
  previous pitch, and no longer whistles for nothing. (#66, @fakedude2)

### Changed

- The lobby protocol goes from 17 to **18**. Every lobby member must update
  together, and a 2.5.0 player cannot join. (#52, @andremarchetti95)

## [2.5.0] — 2026-11-10 (beta)

> A Rope Team rebuild and a controller radial menu. The lobby protocol goes from 16
> to **17**: every lobby member must run 2.5.0, and a 2.4.x player cannot join.

### Highlights

- Rope Team: a shared piton chain, bivouac-only saves, a partner-fall penalty, and a
  rope that stops at its coil. (#47, @fakedude2)
- A radial menu for the multiplayer actions on a controller, and a loot bag for
  dropped items that every player can open. (#38, @Tippy-Tipster)


### Fixed
- Rope Team: opening the save menu no longer crashes. The tent-only line is
  drawn while the main menu is loaded, including after a background scene
  becomes the current scene. Patching the slot setup faulted that screen.
- Rope Team: "Cut rope" shows again in the last second of the leader's critical
  grip. It had stopped appearing for that whole hang.

### Added (Rope Team, #47 by @fakedude2)
- Rope Team: a save the climb would refuse shows "Only saves in tent allowed"
  on its card in the save selection menu. An empty slot stays blank. Solo,
  Free Solo, and Race do not show it.
- Rope Team: when a partner dies, the prompt row shows Cairn's death skull
  and the words "Reach a bivouac". It stays until the survivor reaches that
  camp, where "Revive partner" takes over. The short corner line for that
  walk is gone.
- Rope Team: a small cairn sits above the leader, and one flat stone above the
  follower. They are the rope's brown, and they hide with the player names.
- Rope Team: when a story scene moves the leader, or would have ended the tie, a
  staff is left where she was. It sticks out of the rock and holds the rope for
  the follower until that follower starts the same scene. A scene that leaves
  her where she stands does not plant one. Standing beside it does not pull it.
- Rope Team: while the follower hangs, the control tip says "Cut rope" in the
  last second before Cairn drops the leader. The keys stay L and a right-stick
  click. Cutting the rope drops the hanging climber and fills the leader's grip.
- Rope Team: Cairn's control tip for clipping in appears when a partner is close
  enough to tie. A lobby still skips Cairn's own tutorials, and the tip shows
  anyway. The keys stay L and a right-stick click.
- Rope Team: resting at a bivouac waits until the other climber is at that same
  camp. A partner who has already gone in, or who has left, does not hold the
  door. Free Solo and Race are unchanged.
- Rope Team: the rope between the two climbers stops at the coil. Cairn's own
  rope check refuses a step that would stretch it. The rope does not catch a
  fall, and pitons stay on each climber's own rope.
- Temporary: F9 spawns a practice climber beside the host. H switches places
  with him, so the same pitch can be climbed as the leader and as the follower.
  The body you leave stays where it is. Leaving the wall stands you on the
  other body's ground. A wall spot with nothing under it hovers, so the switch
  does not drop the grip. Tie him with the rope control. He takes a chain piton
  when he is next to it. He is not sent to other players. Off unless
  `Debug.PracticeClimber` is set to true in MelonPreferences.
- Rope Team: when the rope between the two climbers is almost out, Cairn's own
  rope warning shows the metres left. It stays hidden while that rope still has
  slack. Pushing on after it is used up shakes the rope picture.
- Rope Team: when the other climber falls, dangles on the rope, or sits off belay,
  the follower braces in place until the leader is climbing again, and the leader's
  grip is empty after 3 seconds. Untying drops whoever is hanging. A rappel, an
  abseil, and a rope hang count. Hanging on a hold does not. The leader's untie,
  while the follower is hanging, fills the leader's grip. With no piton on the rope,
  a fall still drops both climbers.

### Fixed
- Rope Team: tying on calls a climb bot that is still out back home, so the
  leader can place pitons without untying first.
- Rope Team: the pair shares one rack of six pitons. The leader places them.
  The follower brings back the ones they took off the rock, and those rejoin
  the rack at the next rope-up. Pitons left in the rock stay there. A full rack
  does not throw away what the follower is still holding. A take still pockets
  the one piton in reach.
- Rope Team practice: switching back onto a climb returns to the holds that
  body left with. A fresh climb at the same point was dropping into a walk
  and then a fall.
- Rope Team practice: switching places no longer tells Cairn the rope is maxed
  out. The length check waits until both bodies have moved.
- Rope Team: topping out beside a planted staff no longer offers to take it.
  The staff still catches the follower once the pitons below it are gone, and
  it still comes out when the follower is standing.
- Rope Team: the follower stays clipped to the rope, including after switching
  into that body, so a piton on it catches a fall. The rope between the two
  climbers still does not catch a fall. A planted staff is clipped on, so it
  can catch the follower once the pitons below it are gone.
- Rope Team practice: switching into the follower leaves every piton on the
  rope. The ones above the anchor can be taken. A real follower still has the
  pitons above their anchor unclipped on their own copy of the rope.
- Rope Team: after a bivouac, Cairn's own rope no longer stops the leader while the
  rope between the two climbers still has slack. That coil is the length limit for
  both. The leader stays clipped to Climbot so a piton can attach.
- Rope Team: a paid-out rope stops a further step. Cairn's remaining-length answer
  is the metres left on the coil between the two climbers, and a place in the
  world is no longer read as a direction. At 47 m of a 40 m coil the answer is 0.
  A step back toward the other climber still works.
- Rope Team: a paid-out rope stops a walk. Cairn only places its stop wall when a
  piton gives it a rope direction, so a paid-out walk with no piton kept going. For
  that one walk check, a paid-out team rope supplies the direction and is treated as
  held. A step back still works. A pair stacked one above the other has no flat
  direction, so that walk is unchanged. Falls still see real pitons only.
- Rope Team: untying while dangling on the rope drops that climber. The fall is
  Cairn's own unsecured fall, with a real position. Switching straight to the falling
  module was an invalid fall and left the climber standing on the piton.
- Rope Team: a save made in a bivouac can be loaded. Cairn writes that file on
  the way out, after the bivouac flag is already clear. That write is the
  bivouac save: its last-bivouac age is still the exit itself.
- Rope Team: quitting from the pause menu away from a bivouac no longer waits
  on a save. The wall save is still refused, and the quit continues.
- Rope Team: after the leader unclips at a planted staff, the coil comes off
  their harness. They can walk the ledge. The follower keeps the rope to the staff.
- Rope Team: taking a nearby piton is P on the keyboard. E remains off-belay.
- Rope Team: on a controller, a tap of D-pad up takes a nearby piton. Holding
  D-pad up still places one.

### Changed
- The lobby protocol is 17. A player on an older build cannot join.
- Control tips for taking a piton and reviving a partner use Cairn's row, the same
  one as clip in and cut rope. Take piton says Tap to the left of the button.
  Revive partner says Hold, and the call goes out after R or Square is held.
  After a death the camera stays free. A pad flies it with the sticks and triggers.
- Rope Team: a dead climber stays in the session and watches. The partner brings
  them back from the approach to a bivouac, and that rest stays shut until they
  are back on their feet or they leave. There is no rescue on the face. A death
  while tied unties the rope. If both die, the game over menu plays as usual.
- Rope Team: the climbot rope, leader-only placement, Climbot collection, and the
  other climber's pitons start when the pair links, and they start again on the
  link after a bivouac. A wall untie leaves them in place. Until the first link,
  and after camp, the climber is on Cairn's own rope.
- Rope Team saves and loads only at a bivouac. Entering camp ends the tie, drops
  the staff and the other climber's pitons, and hands the rope back to Cairn.
  The save Cairn writes then loads in a solo game, and a solo bivouac save loads
  in Rope Team. A save from the wall does not.
- Rope Team: press the right stick to tie or untie the rope. L still does it
  on a keyboard.
- Rope Team: L ties the rope only when the two climbers are within 1 m.
- Rope Team: tying the rope pools the carried pitons into the leader's bag, up
  to that bag's limit. Pitons the leader gains are new. The follower's piton
  bag is emptied.
- The rope drawn between a climber and Climbot stays off. Climbot does not
  belay a climber who is not the tied leader. While that leader is tied, the
  securing rope is clipped to the harness so a piton can attach. The rope
  between two climbers is unchanged.
- Rope Team: Climbot no longer collects pitons off the wall. A climber standing
  next to a placed piton takes it with P, or a tap of D-pad up. The prompt shows
  that tap. The piton they are hanging on stays put. Repairing pitons with
  Climbot in the bivouac is unchanged.
- Rope Team holds two climbers. Only the leader places pitons, and a climber
  who is not tied cannot place one. The leader's own placement is not refused
  by Cairn's rope-head check. The partner takes them. The first piton
  protects both. Each later piton protects the leader, and the partner stays on
  the earlier one. Taking a piton splices it out of that chain. Untying takes
  every piton off that rope. They stay in the rock and can be picked up, and
  they no longer catch a fall. With no piton left on the rope, a fall drops
  both climbers through Cairn's own unsecured fall. The rope line runs from
  harness to harness through the carabiner on each quickdraw.

### Removed

- Using an item no longer feeds the rest of the rope. Chalk, food, and drink stay with the climber who used them.
- Rope shake. A partner coming off the wall no longer knocks loose holds off.
- Dead weight. A downed climber on the rope no longer spends endurance.

### Added (radial menu and loot bag, #38 by @Tippy-Tipster)

- Hold View/Share to open a radial menu: multiplayer panel, rope, ping, names and
  pickup. Aim with the right stick, release to choose. A **Shortcut style** setting
  on the CairnMP settings page switches back to button combos and lists the keys.
- Items dropped on the ground gather into a real loot bag that every player can
  open and take from. The host still owns the items.
- Ground-item prompts follow the last-used device (controller or keyboard).
- Clients can pick up from 4.5 m, so they can take from the bag.

### Fixed (#38 by @Tippy-Tipster)

- Holding View/Share no longer locks game input until you alt-tab.

### Thanks

- @fakedude2 for the Rope Team chain (#47).
- @Tippy-Tipster for the radial menu and loot bag (#38).

---

## [2.4.4] — 2026-11-07 (stable)

> Brings the stable channel the fixes from the 2.4.2 and 2.4.3 betas. The code is the
> same as 2.4.3. The protocol stays **16**, so a lobby can mix this build with 2.4.1.

### Fixed

- A new multiplayer Story game keeps the difficulty the lobby picked, instead of turning into Summit mode. (#43)
- The main menu no longer shows two Story buttons. (#33)
- A new or retied partner rope stays between the two harnesses instead of stretching to the horizon. (#42)

### Thanks

- @Tippy-Tipster and @fakedude2 for these fixes.

---

## [2.4.3] — 2026-11-05 (beta)

> An important fix for anyone starting a new Story save in a lobby. The protocol stays
> **16**, and saves that were already started are not changed.

### Fixed

- A new multiplayer Story game keeps the difficulty the lobby picked. It starts with that preset's health and does not open the Summit equipment selection. A lobby that adds a constraint the preset does not already have still starts as Story. (#43)

---

## [2.4.2] — 2026-11-04 (beta)

> Two fixes, both from new contributors. The protocol stays **16**: a lobby can mix this
> build with 2.4.1, though an older install still draws the long line for a rope it creates.

### Fixed

- The main menu no longer shows two Story buttons. The multiplayer button is a copy of the Story button and kept its translation, so the game wrote "Story" back over its label each time it refreshed the menu. The button now keeps its own label, and a leftover copy can no longer stack up. (#33)
- A new partner rope stays between the two harnesses. The cloned rope was keeping the prefab's full length, so the line stretched to the horizon. Its length is now applied from the rope's own physics step. (#42)
- Tying that rope again lays it between the harnesses on the first physics steps. A retie was skipping the new rope's setup and discarding the length request, so the line went back to the horizon. The cloned rope was still drawing a straight line off the harnesses; the visible rope is now redrawn between the two harnesses after that line updates. The climber's own coiled rope is left as it is. (#42)

### New contributors

- @Tippy-Tipster made their first contribution in #33
- @fakedude2 made their first contribution in #42

---

## [2.4.1] — 2026-10-30 (stable)

> The first stable build for Cairn **1.1.593**. It brings the stable channel everything
> from the 2.3.0 to 2.4.0 betas: game modes, races and rescues, the 1.1.593 port and
> the DLC destinations. The protocol is **16**: every player in a lobby needs this build.

### Fixed

- CairnMP no longer crashes on Cairn 1.1.593 for players on the stable channel. That
  channel still installed 2.2.17, built for the previous Cairn, which fails with
  `Method not found: 'Void Il2Cpp.InputManager.set_disableInputs(Boolean)'`: the
  update renamed that field. 2.3.2 had the fix, but only on the beta channel.

---

## [2.4.0] — 2026-10-30 (beta)

> The host now picks where the lobby climbs. Lobbies carry the destination, so every
> player needs this build: the protocol moves to **16**.

### Added

- DLC destinations. Next to the mode, a new lobby picks a destination: Mount Kami, or
  one of the Summit-mode worlds of the free *On the Trail: Deep Water* DLC (Lamu gym,
  Haken, Ruka). On start, each player lands on Cairn's own world selection, opened on
  that world, and starts or continues their own run there, the way a story launch
  leaves the save choice to each player. A player who has never opened Summit mode
  reads its introduction pages first, as with the main menu's button.
- The panel says who cannot follow before anyone leaves the menu. The host cannot
  create a lobby for a world their own game cannot open, and is told why: the DLC is
  missing, or the world is still locked. The lobby browser flags those lobbies, a guest
  reads the reason in the lobby, and the host sees **CAN'T GO** beside that player.

### Changed

- On a DLC world, the game sets the difficulty: Summit mode has its own. The mode keeps
  its rules (rescues, spectating, the race). The panel shows the world where it used to
  show the difficulty.
- A race on a DLC world is decided on height alone. The top-out comes from the story's
  summit sequence, which Summit-mode worlds do not have.
- Opening Summit mode from the main menu by hand leaves the lobby, as Story already
  did. Without the DLC that button only opens the store, so it does not.

### Fixed

- Launching a lobby always went to Mount Kami, even for a player who meant to climb the
  DLC: the start only knew the story's save selection.
- The DLC worlds count as gameplay scenes. Before, CairnMP did not recognise their
  scene names (`Crux_01_TowerGym`…), so the sync reset, the player's network scene and
  the bivouac safety net all misread them.

---

## [2.3.2] — 2026-10-29 (beta)

> Built for Cairn **1.1.593**, the Free Roam update that came with the *On the Trail:
> Deep Water* DLC (2026-10-29). Earlier builds of CairnMP do not run on it, so every
> player in a lobby needs 2.3.2. The protocol stays **15**.

### Removed

- The Free Roam unlock. Cairn now ships Free Roam itself, for saves that have finished
  the climb. The old unlock forced a hidden game setting, and in the main menu it also
  turned on 72 unrelated game settings that share its code.

### Fixed

- Updated for Cairn 1.1.593. The game moved survival out of `GameDataManager`, renamed
  its input lock and rebuilt finger taping around one model per character. Deaths,
  revives, race summits, chat input blocking and the bivouac taping safety net use the
  new names.
- Roped to a partner, the rope length no longer shows **0 m** in red. CairnMP used to
  tell the game the partner was belaying, but the game only belays from pitons: it then
  measured the rope from a piton that did not exist, and a fall had nothing to hang from.
- The cooperative rope is now a tether between two harnesses. Your own pitons protect
  you, exactly as when climbing alone. Pitons placed while roped go on your own rope, so
  your climbot can take them up again and they still hold you once you unrope.

---

## [2.3.1] — 2026-10-15 (beta)

> This beta uses protocol **15**. Taking up someone else's piton is now reported to the
> host, and the race and revive features changed their messages: every player in a lobby
> must run CairnMP 2.3.1.

### Changed

- Free solo keeps its word: death is final. A camp no longer brings the fallen back in
  this mode; they keep watching, as the mode says.

### Fixed

- The game mode picked in the panel is applied: every lobby used to be created as Rope
  team. Every client now knows the lobby's mode from the moment it joins.
- `/recap` with three or more players no longer starts a stream of replies that never
  ends.
- Race: the host referees the finish, so two climbers topping out together no longer
  each see themselves as the winner. A latecomer no longer misses the start, and is told
  who already won.
- Downed climbers stay clipped to their partner, so carrying them costs endurance as
  intended. The revive prompt's collider is kept on ghosts, and a ghost that spawned as
  a placeholder is rebuilt as the real climber once the game can provide it.
- Who is down is known to latecomers too. The last climber to fall now tells the others,
  and a run that ends no longer announces the climber back on their feet.
- Rescues are confirmed by the host before the healing item is spent: two rescuers
  reaching the same body no longer lose an item each, and a rescue from out of reach is
  refused. A call back to camp is only accepted from a climber actually at one.
- Calling the fallen back to camp with **R** works, and a teammate sitting at camp counts
  as still standing.
- Ending a session while down plays the death out instead of leaving the climber in a
  dead body with no menu.
- Pitons: taking up a piton someone else placed removes it for everyone, so it can no
  longer end up in two bags. Pitons placed while a player is loading, camping or still in
  the menu are no longer lost. After a reload, saved pitons are recognised instead of
  being announced again as duplicates.
- A client that restarts its game and rejoins can give and drop items again straight
  away.
- Ground items: an item being picked up keeps its place, so a full ground no longer
  destroys it. Stale ground-item icons are cleaned up.
- Trail marks are drawn again after a camp or a reload, and climb trails are kept.
- A camping player's ghost is hidden instead of standing at the world origin, and
  players who left no longer come back as frozen ghosts.
- A stuck bivouac flag no longer suspends synchronization every few seconds.
- Voice: output is kept for 30 seconds of silence, so the start of a sentence is no
  longer lost; mutes survive scene changes; the speaking icon stays visible.
- The CairnMP settings button is no longer duplicated after a camp, and the fallback
  panel no longer leaks resources each time it opens.
- Quitting to the main menu from the pause menu no longer leaves the chat closed and the
  main menu counted as gameplay.
- One malformed packet no longer stops the host from reading the others, and animation
  positions are bounded like every other position.
- Accepting a Steam invite while already in a lobby leaves that lobby first. A failed
  create or join updates the panel from the game thread.

### Compatibility

- Protocol **14 → 15**: `ClientPitonRecovered` and `ServerPitonRecovered` are new, and
  the `race` and `revive` feature contracts changed. All lobby members must use this
  exact version.
- The loader is MelonLoader under its own name again, installed by the launcher in the
  game's `MelonLoader` folder.

### Beta notes

- These fixes are covered by the test suites and build against the game, but none has
  been played in a live two-client session yet.
- This is the first release published from GitHub: the launcher installs it directly,
  without the releases console.

---

## [2.3.0] — 2026-09-18 (beta)

> This beta uses protocol 14. Every player in a lobby must run CairnMP 2.3.0;
> earlier versions cannot join, and this is the first protocol change since 2.2.0.

### Added

- Game modes. A lobby is now created under **Rope team**, **Free solo** or **Race**.
  The mode is advertised in the lobby browser, and it sets the difficulty and
  constraints every player launches with, read from Cairn's own difficulty table
  rather than from values of our own.
- Downed climbers. Dying with a teammate still standing no longer ends the run: the
  body stays on the face and a partner can put the climber back on their feet, at the
  cost of a healing item, through Cairn's own revive prompt on the ghost.
- Bivouac recall. Whoever is still standing can call the fallen back to camp with
  **R**, bringing them in on half health.
- Spectator seat. In a mode with no way back, a dead climber keeps watching: free
  flight, or locked onto a teammate with **F** and **C**. Spectators can still place
  pings to guide the living.
- Race standings. A live table ranking climbers by the height they have gained since
  the start, decided outright by the first to top out.
- Rope shake. When a roped partner comes off the wall, the climbers tied to them lose
  every hold they were merely holding; a firm hold rides it out.
- Dead weight. A fallen rope member costs endurance to carry, at the rate the game's
  own netplay tweakables set.
- Shared rations. Eating or drinking on the rope feeds the whole rope team, paid for
  by the climber who opened it.
- Trail marks. **B** leaves a permanent mark on the face for everyone, including late
  joiners; aiming at one of your own takes it back.
- Climb trails. **T** or `/trails` draws the route every climber actually took. It
  costs nothing on the wire: positions are already replicated.
- Ascent recap. `/recap` shows the rope team's session: height gained, falls, and how
  often each climber went down.

### Changed

- The multiplayer panel was rebuilt around one screen per intent — home, game mode,
  new climb, join, browse, lobby — with the mode restated wherever it still matters.
- The panel answers the pointer: cards slide and grow a golden edge under the cursor,
  titles light up, buttons press in. Controller focus gets the same feedback, and
  hovering moves that focus so the two never light up different elements.
- Controller navigation is now written explicitly per screen instead of relying on
  Unity's geometric guesswork, **Escape** steps back, and **Enter** submits the
  lobby code.
- The lobby browser states each lobby's game mode next to its host.

### Compatibility

- Version **2.3.0** raises the protocol from **13** to **14**: `ServerStartGame` now
  carries the lobby's mode and its extra constraints. All lobby members must use this
  exact version.
- The public managed-extension API is unchanged; this release is a minor version
  because it only adds to it.

### Beta notes

- Nothing here has been verified in a live two-client session yet. The mechanics most
  likely to need tuning are the rope shake, which may prove too punishing, and dead
  weight, whose native rate may be harsh once several partners are down.
- Two native paths cannot be proven without playing: that the revive prompt appears on
  our ghosts, and that the imposed difficulty survives Cairn's own new-game flow.
  Both log what they do when `VerboseLogging` is on.

---

## [2.2.17] — 2026-09-18 (stable)

### Fixed

- Controller pings now use `View/Share + RB/R1` instead of bare `RB/R1`, so
  Free Roam's native **Pick a destination** action remains exclusive to `RB/R1`.
- Voice playback now detects terrain between players. Rock walls progressively
  reduce volume, muffle high frequencies, and add a subtle reflected tail.
- Voice and settings integrations no longer keep using scene-owned native Unity
  objects during loading or after disconnecting, reducing transition crashes.
- Additive world streaming no longer flips the multiplayer state between `InGame`
  and `Loading`; native synchronization pauses safely without hiding players.

### Compatibility

- Version **2.2.17** retains protocol **13**. All lobby members must use the same
  mod version.
- This is a stable hotfix for version 2.2.16.

---

## [2.2.16] — 2026-09-17 (stable)

### Added

- Added a controller layout for the multiplayer panel, cooperative ropes,
  shared items, player names, and voice push-to-talk. CairnMP shortcuts use
  View/Share as a modifier and the multiplayer panel now preserves controller
  navigation while native background menus stay blocked. Holding the modifier
  temporarily captures gameplay input so face-button shortcuts cannot also fire
  Cairn actions.

### Fixed

- Moved cooperative player-rope attach/detach from E to the dedicated L key, so
  native interactions such as placing or grabbing a piton cannot trigger both
  actions at once.
- Starting a multiplayer game now opens Cairn's native save selection first,
  allowing each player to resume an existing save or choose a new slot instead
  of being sent directly into new-game creation.

### Compatibility

- Version **2.2.16** retains protocol **13**. All lobby members must use the same
  mod version.
- This is the stable promotion of the 2.2 beta series, including multiplayer
  Free Roam, shared items, proximity voice, native cooperative ropes, bivouac
  synchronization, lobby browsing and the managed extension API improvements.

---

## [2.2.15] — 2026-09-17 (beta)

### Added

- Proximity voice now uses OpenAL capture and streaming output on native Linux
  and macOS, while retaining WASAPI on Windows and Proton. All platforms keep
  the same Opus stream, spatial processing, device selection and local test.
- Cairn's authored acoustic rooms now extend voice range from 40 to 70 metres
  when both players share a cave, room, gym or shelter. These zones add a short,
  bounded reflection, while a small interaural delay improves player direction.
- Architecture coverage prevents voice orchestration from depending directly on
  a platform-specific capture or output implementation.

### Changed

- Outdoor voice range is now 40 metres with a smoother distance curve. The
  settings description and voice guide document the platform and zone behavior.

### Fixed

- Direct player-to-player ropes now start from the live harness separation plus
  bounded slack instead of spawning fully paid out at their maximum length.
- Runtime-created rope renderers now receive Cairn's rope-part references and an
  immediate synchronization, preventing invalid segments from stretching toward
  the horizon while walking or climbing.
- Aava's harness outfit is shown while the cooperative rope is attached and is
  restored safely afterward without hiding a harness earned by placing a piton.

### Compatibility and verification

- Version **2.2.15** retains protocol **13**. All lobby members must use the same
  mod version.
- The Release suite passes **283/283** managed tests. Physical Linux and macOS
  microphone/output validation remains required; Linux native uses the system
  `libopenal.so.1`.

---

## [2.2.14] — 2026-09-16 (beta)

### Fixed

- Free Roam is now enabled before Cairn performs its one-time difficulty-button
  initialization. Multiplayer launches can therefore display and select the
  native Free Roam mode instead of showing only Explorer, Alpinist and Free Solo.
- The 2.2.13 difficulty-selection transition is retained; this update fixes the
  earlier initialization race that left Free Roam absent from that screen.

### Compatibility and verification

- Version **2.2.14** retains protocol **13**. All lobby members must use the same
  mod version.
- Runtime debugging confirmed that the initialization hook runs before the main
  menu scene activation signal, unhides one Free Roam mode out of four, and makes
  Cairn create the native Free Roam difficulty UI.

---

## [2.2.13] — 2026-09-16 (beta)

### Fixed

- Starting a multiplayer lobby now opens Cairn's native difficulty selection
  before save selection. Free Roam is therefore available again when creating a
  new multiplayer game.

### Compatibility and verification

- Version **2.2.13** retains protocol **13**. All lobby members must use the same
  mod version.
- The launch transition is protected by a regression test. Two-account in-game
  validation remains required before publishing the beta.

---

## [2.2.12] — 2026-09-16 (beta)

### Changed

- Game integration now uses the generated Cairn APIs confirmed by Cpp2IL for
  managers, local-player state, lamps, remote animation frames, pitons and the
  main-menu transition. Manual IL2CPP offsets, runtime overload discovery and
  broad object scans were removed from these paths.
- Remote pitons now use the native `AddPiton` overload that receives the local
  climbing controller, so Cairn assigns their climbing setting during creation.

### Fixed

- Opening Cairn's pause menu while the multiplayer chat is active now closes the
  chat and releases its input capture before the native pause context is pushed.
  This prevents lost game audio and restores bivouac and world interactions after
  leaving the menu.
- The multiplayer pause menu now keeps the local player in the network gameplay
  state. Cairn's world time and physics continue, and pose snapshots remain visible
  to other players instead of freezing or hiding the paused player remotely.
- Disconnecting now releases NetPlay-owned weather and wind through Cairn's
  native cleanup sequence, and day/night synchronization uses the native freeze
  lifecycle so visual setups refresh correctly.

### Compatibility and verification

- Version **2.2.12** retains protocol **13**. All lobby members must use the same
  mod version.
- The migrated native paths are protected by architecture tests and the full
  managed suite. Two-account in-game acceptance remains required for native
  physics, save, weather and animation validation.

---

## [2.2.11] — 2026-09-16 (beta)

### Fixed

- Cooperative ropes now initialize their native rope-part collection explicitly,
  preventing a newly created `LogicalRope` from failing before its first segment
  can be registered.
- Rope length changes now use Cairn's deferred `RequestSetLength` path, keeping
  Obi simulation updates on the native fixed-update lifecycle.
- While two players are attached, Cairn's lifeline selects the cooperative rope
  for fall-distance and suspension logic. Personal-rope piton operations still
  run against the personal rope, which is restored when the link ends.
### Compatibility and verification

- Version **2.2.11** retains protocol **13**. All lobby members must use the same
  mod version.
- The rope lifecycle was checked against Cpp2IL output for Cairn's shared-rope
  mode, then covered by the managed architecture tests. Two-account in-game
  acceptance remains required for final physics validation.

---

## [2.2.10] — 2026-09-15 (beta)

### Changed

- Inventory and photo-mode UI discovery now caches native interface objects instead
  of repeatedly scanning every loaded object while those interfaces are hidden. The
  caches refresh after scene resets and retain a bounded recovery search for UI that
  appears later, removing the two periodic scans identified by profiling.
- Per-frame item-sharing checks now read the local player id directly instead of
  building a full player record and querying the Steam persona name. This removes
  the 17 ms native call identified in a UI-freeze profile.

### Fixed

- Cooperative ropes no longer replace the local lifeline's personal rope. This
  keeps Cairn's off-belay and rappel interactions responsive and prevents stale
  extra rope registrations after a partner detaches or leaves.

### Compatibility and verification

- Version **2.2.10** retains protocol **13**. All lobby members must use the same
  mod version.
- Automated tests cover the cached UI discovery, direct local-player-id access,
  and cooperative-rope ownership and cleanup paths.

---

## [2.2.9] — 2026-09-13 (beta)

### Changed

- Remote voice volume and direction now transition smoothly on the audio thread.
  A gentle distance-dependent low-pass filter softens distant speech, and a
  one-second decoder grace period avoids repeated resets around 30 m.
- Cooperative ropes now use a dedicated native rope attached directly to both
  harnesses, with no synthetic piton. Personal piton operations use the personal
  rope, which is restored when the cooperative attachment ends.

### Fixed

- Piton discovery now compares native identities and drains batched additions
  and removals, excluding remote spawns even when allocation precedes an error.
- Direct rope initialization is bounded, partial attachments are cleaned up,
  and destroyed endpoints or teleports stop the native simulation safely.
- Inactive remote harness physics follows its animated skeleton attach marker
  before cooperative rope simulation.

### Compatibility and verification

- Version **2.2.9** retains protocol **13** and the `voice.opus-v2` stream.
  All lobby members must use the same mod version.
- Automated tests cover distance DSP, native-binding lifecycle and piton identity
  discovery. Native calls were checked against the installed game's metadata and
  disassembly. Two-account in-game listening, fall arrest, alignment and save/load
  verification remain pending; see [direct-rope verification](docs/direct-rope.md).

---

## [2.2.8] — 2026-09-13 (beta)

### Added

- Added optional microphone enhancement, enabled by default, with an 80 Hz
  high-pass filter, automatic gain, voice compression, and a -1 dBFS limiter.
- The local microphone test now reports raw and processed levels plus automatic
  gain, making threshold and input-quality setup easier.

### Changed

- Voice capture and Opus playback now use 48 kHz mono, 20 ms frames, 32 kbit/s
  variable bitrate, voice tuning, and codec complexity 8.
- Proximity volume stays full through 5 m, fades gently to 55% at 20 m and 40%
  at 25 m, then reaches silence at 30 m. Centered voices no longer lose 3 dB.
- Incoming voice volume can now be adjusted from 0% to 300%; existing 100%
  preferences retain the same neutral value.
- The negotiated voice stream is now `voice.opus-v2`. Final mixed voice output
  is limited to prevent clipping when several players speak simultaneously.

### Compatibility

- The wire protocol remains **13**, but every lobby member must use CairnMP
  2.2.8 because the negotiated voice stream and codec configuration changed.

### Verification

- All 241 automated tests pass. Coverage validates microphone processing, exact proximity points,
  stereo compensation, 48 kHz Opus frames, the 400-byte payload limit, and the
  final multi-speaker limiter. Two-player audible quality remains an in-game
  release check.

---

## [2.2.7] — 2026-09-13 (beta)

### Fixed

- Fixed the 2.2.6 lobby-search regression reporting "Steam could not retrieve the
  lobby search results." Searches now capture their result through manual dispatch
  before Steamworks.NET consumes it, then process the copied result during the
  mod update. No generic lobby-count delegate is used.
- Search failures now distinguish completion failures from result-read failures
  and include the affected API call identifier.

### Compatibility

- The wire protocol remains **13**. Every lobby member must use CairnMP 2.2.7.

### Verification

- All 226 automated tests pass, including single-consumption ordering and cancelled
  search coverage. A read-only probe against the installed Steam DLL successfully
  retrieved an empty lobby result through the new native call sequence. In-game
  verification of the dispatcher hook remains pending.

---

## [2.2.6] — 2026-09-13 (beta)

### Fixed

- Lobby searches now read the result of their specific Steam API call, reject
  invalid result counts, and update the browser on Unity's main thread.
- Proximity voice uses recent network positions when a remote harness is
  unavailable and preserves the newest captured audio after slow frames or
  large microphone batches. Settings refresh failures no longer interrupt capture.
- Shared ropes wait for native initialization before attaching, reject invalid
  or unreachable anchors, and release links after a refused attachment. Moving
  an anchor preserves the quickdraw geometry; unsafe player states prevent attachment.

### Compatibility

- The wire protocol remains **13**. Every lobby member must use CairnMP 2.2.6.

### Verification

- All 223 automated tests pass. Two-player in-game verification of the reported
  crashes and bidirectional voice remains pending.

---

## [2.2.5] — 2026-09-12 (beta)

### Added

- Community websites can now send players to a public CairnMP lobby through the
  launcher’s `cairnmp://join/<SteamLobbyID>` link. Steam carries the join request
  into Cairn, including when the game is not already running.

### Compatibility

- The wire protocol remains **13**. As with every beta release, lobby admission
  checks the full mod version, so all players in a lobby must use CairnMP 2.2.5.

---

## [2.2.4] — 2026-09-12 (beta)

### Changed

- Selecting the native **Story** mode now leaves any active lobby and disables
  CairnMP gameplay features until a new multiplayer handshake succeeds.
- Feature ticks, overlays, inventory integration, photo-mode additions and local
  multiplayer shortcuts stay dormant during vanilla Story play.
- The experimental FreeRoam unlock is now limited to multiplayer mode and its menu
  state is restored when returning to Story.

### Fixed

- Fixed local multiplayer behavior such as pings remaining available after entering
  a single-player Story game.

### Removed

- Removed the obsolete repository-security setup guide now that branch protection
  is managed and enforced directly through GitHub.

## [2.2.3] — 2026-09-11 (beta)

### Fixed

- Fixed opening the pause menu with Start or Escape muting all in-game audio until
  entering a bivouac during a multiplayer session.

## [2.2.2] — 2026-09-11 (beta)

### Added

- Added a settings system for proximity voice chat.

## [2.2.1] — 2026-09-08 (beta)

> This beta still uses protocol 13, but lobby admission checks the full mod
> version: every player must run CairnMP 2.2.1.

### Fixed

- Fixed remote climbers freezing in a T-pose, most often reported while two players
  climb at the same time. Pose frames captured during a mode transition — a secured
  fall, an abseil, moving between wall and ground — were discarded instead of sent,
  and the partner stopped being animated within half a second.
- Fixed a climber being replicated as walking with free hands whenever the native
  capture was briefly unavailable. The same wrong state also opened the teleport
  check, which is only supposed to accept a partner standing on the ground.
- Fixed pose frames being truncated to 128 bones while the receiving side expected
  every bone, a mismatch that left a remote player unanimated.
- Fixed a ghost staying frozen wherever its last accepted frame left it when a pose
  was refused; it now follows its owner's position, and the log tells the two causes
  apart.

### Changed

- Completed the Roslyn 5.9 dependency update, which had left the lock files behind:
  release checks could no longer restore and a third of the test suite did not build.

### Beta notes

- These pose fixes come from reading the game's own capture and replication code;
  they still need two-player validation while roped and climbing simultaneously.

## [2.2.0] — 2026-09-07 (beta)

> This beta uses protocol 13. Every player in a lobby must run CairnMP
> 2.2.0; other mod versions cannot join the same lobby.

### Added

- Chat completion: **Tab** completes the command being typed, then the player names of
  the arguments it declares (**Shift+Tab** cycles backwards). A suggestion bar shows
  the available candidates and the usage of the command in progress.
- Native backpack actions for giving one unit of the selected consumable to the nearest
  eligible player with **G**, or dropping it into the shared world with **X**.
- Host-authoritative ground items that are synchronized for late joiners, limited to the
  local scene and pickup range, and restored when the recipient's backpack is full.
- A native-style **E** interaction carousel when several shared items occupy the same
  place, using the inventory artwork for each item.

### Changed

- Chat rows and the input field now reserve enough vertical space for font descenders
  and shadows, improving readability at every supported UI scale.
- Item sharing remains deliberately conservative: quest items, equipment, containers,
  charms and unique stateful objects cannot be transferred, and only 32 ground items
  may exist in a session.

### Fixed

- Fixed dropped items being invisible or impossible to recover after leaving the
  backpack.
- Fixed missing ground-item icons, oversized world visuals and square interaction-key
  prompts that did not match Cairn's interface.
- Fixed a native crash when a second dropped item activated the interaction carousel.
- Fixed the lower edge of chat letters and their shadow being clipped.

### Beta notes

- Item sharing needs broader two-player and late-join testing across streamed areas.
- All players must use this exact beta because lobby admission checks the full mod
  version even though the network protocol remains 13.

## [2.1.0] — 2026-09-06 (beta)

> This beta uses protocol 13. Every player in a lobby must run CairnMP 2.1.0;
> clients from the 1.x releases are not compatible.

### Added

- Experimental proximity voice chat with voice activation enabled by default,
  push-to-talk, microphone mute, distance attenuation and stereo positioning.
- A dedicated **CairnMP** page in the game's settings for choosing the input
  device, adjusting voice sensitivity and volume, changing the push-to-talk key,
  testing the microphone locally and muting individual players.
- A feature framework with scoped network contracts and a real-time stream channel,
  making multiplayer features easier to isolate and extend.
- Shared Rider profiles for building, deploying, running and debugging the installed
  game in one action.

### Changed

- Chat, pings, weather and time, sleeping, player appearance and hand poses now use
  the new feature framework.
- The multiplayer menu has been polished to better match Cairn's native navigation,
  animations and visual language.
- Voice device discovery now runs outside the game loop to avoid frame hitches while
  playing or opening the settings page.
- SDK, C# and NuGet dependencies are pinned, deployment is explicit, and release
  packaging is covered by automated checks.

### Fixed

- Fixed releasing distant ropes, losing rope safety while chatting, and omitting
  awake campers from the sleep consensus.
- Fixed sessions remaining active after host ownership changes and hand poses not
  refreshing for players who join late.
- Fixed invalid rope endpoints, unbounded piton or rope churn, unauthenticated chat
  attribution and repeated admission snapshots.
- Fixed asynchronous feature callbacks reaching game objects from the wrong thread,
  plus subscriptions and pending state surviving shutdown.
- Fixed multiplayer panels retaining an incorrect close state or leaving remnants
  of the primary UI after switching to the fallback interface.
- Bounded session logs, duplicate tracking, recurring feature errors and archive
  copies, while preserving native save failures instead of silently suppressing them.

### Beta limitations

- Proximity voice chat currently supports Windows through WASAPI. Linux/Proton and
  macOS are not supported by this beta.
- Voice chat does not yet include echo cancellation, noise suppression or wall
  occlusion. Headphones are recommended when using voice activation.
- The settings interface and local microphone path have been validated in game;
  two-player voice quality and the complete multiplayer path still require broader
  community testing.
- See the [proximity voice guide](docs/proximity-voice.md) for implementation and
  validation notes.

## [1.1.0] — 2026-08-02

Network protocol unchanged (still version 7), so `1.1.0` and `1.0.0` clients
can still play together.

### Added

- **Extension API** — other mods can now register their own state, events and
  commands and have them synchronized across a session, without touching
  CairnMP's own networking. Handlers run in a transaction: a rejected or
  throwing command rolls back every managed effect, and a misbehaving
  extension is isolated behind its own circuit breaker instead of taking the
  session down. See `docs/multiplayer-api.md`.
- **`VerboseLogging` preference** — the verbose log switch is now a proper
  MelonPreferences entry, so it can be toggled from the config file instead of
  requiring a rebuild. Thanks [@nullbrik](https://github.com/nullbrik).

### Fixed

- The **Multiplayer button** no longer shows "Story" while opening the
  multiplayer panel.
- **Roping** — a partner unclipping now cleans up the native belay properly,
  and remote piton references are cleared on reset instead of pointing at
  stale objects.
- Extension sessions are finalized when a session ends, and Steam diagnostics
  no longer report a stale state.

### Changed

- **Crash diagnostics are now local-only.** CairnMP no longer uploads errors or
  creates a machine identifier. A fatal mod error stops multiplayer safely,
  bundles the available CairnMP, MelonLoader and Unity logs under
  `UserData/CairnMultiplayer/Crashes`, displays that path, then closes Cairn
  cleanly. The player alone decides whether to share the ZIP. Session logs and
  archives now have count/size retention limits, and oversized logs are tailed.
- Game-facing features now use the safe `GameApi` façade; Unity, IL2CPP, Steam
  and Harmony implementations live under `Internal`, with source-level boundary
  tests enforcing the dependency direction.
- Runtime services no longer reach through `Mod.Instance`: state, networking and
  Steam dependencies are supplied explicitly by the bootstrap composition root.
- Harmony patches, exception hooks, Steam callbacks and pending operations now
  have symmetric shutdown paths. Every Melon callback is protected by the fatal
  error boundary.
- Portable protocol and architecture checks now run in GitHub Actions without
  requiring redistributable game assemblies.

## [1.0.0] — 2026-07-11

First stable release. Consolidates the entire `0.1.20 → 0.1.37` beta line into a
single supported version. No protocol change from `0.1.37` (network protocol
stays at version 6).

### Added

- **Rope up with a partner (belay)** — press **E** near a climber to clip a rope
  between you; on a wall you're truly belayed (fall → hang, rappel with **S**,
  climb back with **W**) instead of dying.
- **In-game chat** — press **Enter** to talk to the session; browse history with
  **↑ / ↓**. Your climber stays put while typing.
- **Host commands** — `/tp <player>`, `/bring <player>`, `/help`.
- **Ping system** — drop a colored, everyone-visible marker from the Display Route
  free camera (distance, off-screen arrow, 15s fade).
- **Playable FreeRoam mode** — unlocked and launchable from the menu; chosen
  difficulty respected.
- **Hide player names (photo mode)** — press **N** to toggle floating names.
- **Native-style multiplayer panel** with automatic fallback to the old UI.
- **Save options from the lobby** — opens Cairn's normal save menu when hosting.

### Synchronized

- Weather, time of day (host-authoritative), player lamps, pitons (with
  host-assigned authoritative IDs), hand/finger poses, and cosmetics (outfits,
  hoods, glow sticks, glowing gloves).
- Smoother remote avatars via native interpolation and official-palette colors.
- Joining mid-session now receives existing world state (pitons, lamps, weather).

### Fixed

- Multiplayer saving is fully reliable: correct slot when hosting, multiple saves
  per session, bivouac saves no longer silently break, and a bad piton can never
  abort the save.
- Bivouac desync (players invisible to each other) auto-detected and restored.
- Roped climbing fully synced (no double ropes / desync); ropes attach at the harness.
- Remote players no longer clip through walls or keep stale positions on transitions.
- Teleport safeguards (walking target only, zone preloaded, clear errors).
- "Skip Tutorial" bypasses the tutorial with no empty/frozen menu.
- Remote avatar crashes (`KeyNotFoundException`) and loading/transition instability.

## [0.1.37] — 2026-07-09 (beta)

### Fixed

- **Multiplayer saves no longer fail after clipping into another player's piton.**
  Clipping onto a remote player's piton could throw `NullReferenceException` in
  `Piton.WriteToSavegame` and abort the **entire** save (`Save FAILED`), losing
  progress — and it kept failing *even after recalling every piton*. Two layers now
  prevent this:
  - remote pitons are properly initialized on spawn (their climbing setting is filled
    in), so clipping into them no longer corrupts native state;
  - a save guard ensures that a single bad piton can never abort the whole save — the
    save skips it and completes. This covers the crash regardless of its root cause,
    including the "even after recall" case.
- **Pitons placed by different players at the same time no longer collide.** The host
  now assigns authoritative piton IDs, instead of each client numbering its own pitons
  from 1 (which made two players' pitons overwrite each other).

### Improved

- **Joining mid-session now syncs existing world state.** A player who joins an
  in-progress game now correctly receives already-placed pitons, other players' lamp
  states, and the current weather.

### Changed (internal)

- Host-side piton authority is now owned by a transport-agnostic core
  (`PitonAuthority`) instead of being handled inline in the Steam transport. No
  gameplay change; groundwork for future sync work.
- Removed the unused standalone LiteNetLib server — multiplayer is Steam relay only.

### Notes for testers

- Both players must run the **same** `CairnMultiplayerMod.dll` (0.1.37) for the save
  fix to protect both sides.
- If the save guard ever triggers, it now logs a visible warning
  (`[SaveGuard] …`) — previous diagnostics were hidden unless verbose logging was on.
- Tested against Cairn **1.36**.
