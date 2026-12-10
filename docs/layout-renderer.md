# Phase 4 design: layout renderer and focus manager

Status: agreed 2026-12-10 (the five decisions below, as recommended). Step 1 is under way; nothing on screen uses it
yet. It fills in phase 4 of
[modular-architecture.md](modular-architecture.md#phase-4-layout-renderer-and-focus-manager-zero-visual-change) and
keeps what that plan and [extension-design.md](extension-design.md) already decided: themes are data, the first theme
release supports full layout reskins, and Scarlett Default is a theme package like any other.

Phase 4 changes nothing a player sees. It ends when the launcher draws its screens from the Scarlett Default package,
screenshots match phase 3, and startup and Home scrolling on the Ally are no worse.

## Decisions

Five choices shape the rest. All five were agreed as recommended on 2026-12-10; the design below follows them.

| # | Choice | Agreed | The other way |
| --- | --- | --- | --- |
| 1 | How Scarlett's own look is carried | The package arranges **parts**: pieces of a screen that Scarlett builds with today's code (the Home row, the hero's buttons, the Library's rail). A theme moves, resizes, hides or replaces each one. | Rebuild every screen from generic primitives in JSON. Purest, but it rewrites the most polished code in Scarlett for no visible gain and puts motion and frame rate at risk. |
| 2 | How small the parts are | Medium: a part is something a theme author would name (hero title, hero buttons, Quick Resume, the row). The in-game menu and Settings start coarse. The list is [below](#parts-per-screen). | One part per screen (themes could only swap whole screens), or one per element (the 142 named elements in ShellPage.xaml, which freezes today's internals as a public contract). |
| 3 | Which screen goes first | Home. It is the hardest (the row's motion, the hero, Quick Resume), so it shows early whether the approach holds. | Friends, the simplest. Safer first step, but the real question stays open longer. |
| 4 | The second layout that proves the renderer | A small development-only theme: Home as a vertical list with a details pane, built from generic primitives and two templates. Not shipped to players. | Start designing the second official theme now. That is phase 5 work and needs a visual design of its own. |
| 5 | When to start | Step 1 (the file format, loader and validator, which touch no existing file) can start now. Step 2 onward waits until the open stack (#107 to #119) is tested and merged, because it rebuilds Home's view on top of it. | Stack everything on the untested PRs. Faster, but a problem found later in the stack would have to be fixed under a rebuilt Home. |

## Where the code is today

| Area | State | What it means for phase 4 |
| --- | --- | --- |
| Views | Hand-built. `ShellPage.xaml` holds the frame and most screens' elements (556 lines, 142 named elements), handed to each surface as a parts object (`HomeParts`, `GamePageParts`). The surfaces fill and update them in code. | A layout can't place anything yet: positions are fixed in XAML. |
| View models | Every screen has one, free of XAML and tested, with feeds and actions under stable IDs ([surface-contracts.md](surface-contracts.md)). The views use the typed properties, not the IDs. | The contract a layout binds to exists. Nothing reads it by ID yet. |
| Change notice | None. A view runs an action on its model and then redraws what it knows changed. | A renderer needs the model to say which feeds changed. |
| Motion | The Home row runs on the compositor (`HomeRowMotion`): a press starts an animation or two and no later frame needs the UI thread. Tab switching and the shelves were tuned recently. | This code must keep running as it is, inside whatever the renderer builds. |
| Focus | The shell keeps one cursor as zones (`Content`, `Header`, `Hero`, `Rail`, `Strip`), and each screen keeps its own cursor in its model. Moves between zones are written by hand. | A layout that moves a piece breaks hand-written moves. Focus has to follow the layout. |
| Tokens | Static properties (`Palette`, `TypeRamp`, `Shape`, `Motion`), meant to be loaded before the shell is built. | A package's tokens can be applied at startup without touching the views. |
| Measuring | A frame probe with a fixed walk through the launcher (`dev-frame-probe`, `dev-perf-run`), and a frozen demo Home for repeatable screens (`dev-demo-home`). | Both checks phase 4 needs (frame times, identical screenshots) have their tools. |

## The design

### 1. What a layout is made of

A layout is a tree of nodes, one JSON file per surface. There are three kinds of node.

- **Basic primitives:** `grid`, `stack`, `layer`, `scroll`, `text`, `image`, `shape`, `spacer`, `button`, and `template`
  (places a component template). They take tokens for every color, size and duration.
- **Smart primitives:** `carousel`, `coverGrid`, `shelves`, `list`, `padList`, `rail`, `searchBar`, `tabStrip`, `clock`,
  `statusArea`, `hints`. Each wraps a control Scarlett already has, with its motion, virtualization and controller
  input, and binds to any feed of the right shape. `carousel` is the Home row with `HomeRowMotion`; `coverGrid` is
  `CoverGrid`; `shelves` is `ShelfView`; `padList` is `PadList`.
- **Parts:** pieces of one surface that Scarlett builds itself, named `surface.part` (`home.hero.buttons`,
  `gamepage.media`). A part is today's view code for that region, given the typed view model as now. It only works on
  its own surface. It has a small set of parameters, written down per part, and otherwise takes its look from tokens.

Scarlett Default's layouts are parts and smart primitives inside a few grids and layers, at exactly today's
positions. A theme that wants something a part doesn't offer leaves the part out and builds that region from basic
primitives and templates bound to the same feeds and actions.

Every node can have an `id`, a place in its parent (row, column, spans, alignment, margin, size limits), and a `when`
that shows it only while a feed has a value:

```json
{ "type": "part", "name": "home.quickResume", "when": { "feed": "home.quick-resume.placement", "is": "Strip" } }
```

`when` is a comparison with one feed, nothing more. Layouts have no expressions, loops or scripts.

A layout has a `default` variant and may have a `tv` one, used when the device profile is Living-room PC. More
variants (by screen shape) can be added later without breaking a layout that has only these.

### 2. Scarlett Default's Home, as it would be written

```json
{
  "surface": "home",
  "variants": {
    "default": {
      "type": "grid", "rows": ["*", "auto", "auto", "auto"], "margin": "home.margin",
      "focus": { "start": "row" },
      "children": [
        { "type": "stack", "row": 0, "align": "bottomLeft", "children": [
          { "type": "part", "name": "home.hero.source" },
          { "type": "part", "name": "home.hero.title" },
          { "type": "part", "name": "home.hero.meta" },
          { "type": "part", "name": "home.hero.friends" },
          { "type": "part", "name": "home.hero.buttons", "id": "hero", "down": "row" },
          { "type": "part", "name": "home.hero.stats" } ] },
        { "type": "part", "name": "home.quickResume", "id": "resume", "row": 1,
          "when": { "feed": "home.quick-resume.placement", "is": "Strip" } },
        { "type": "part", "name": "home.jumpLabel", "row": 2 },
        { "type": "carousel", "id": "row", "row": 3, "items": "home.games", "selected": "home.selected",
          "previous": "home.previous", "next": "home.next", "activate": "home.open",
          "tile": "home-tile", "up": "hero" }
      ]
    }
  }
}
```

The hero's art sits behind every tab, so it belongs to the shell's layout (`home.hero.art` in the shell's backdrop
layer), as it does in today's XAML.

### 3. Parts per screen

Named from what is on screen today. Each row is one part or smart primitive a layout can place.

| Surface | Parts and smart primitives |
| --- | --- |
| Shell | `shell.backdrop` (plain, ambient wash, `home.hero.art`), `shell.profile`, `tabStrip`, `shell.downloads`, `statusArea`, `clock`, `shell.settings`, `shell.power`, `hints`, `shell.content` (where the showing tab goes), `shell.overlays`, `shell.toast` |
| Home | `home.hero.source`, `home.hero.title` (logo or name), `home.hero.meta`, `home.hero.friends`, `home.hero.buttons`, `home.hero.stats`, `home.quickResume` (strip or dock), `home.jumpLabel`, `carousel` on `home.games`, `home.empty` |
| Library | `rail` on `library.sections`, `searchBar`, `library.sort`, `library.count`, `coverGrid` on `library.tiles`, `library.downloads` |
| Game Pass | `gamepass.count`, `gamepass.allGames`, `searchBar`, `shelves`, `coverGrid` for search results, `gamepass.loading` |
| Store | `rail`, `store.title`, `store.status`, `searchBar`, `shelves` |
| Friends | `friends.list`, `friends.empty` |
| Game page | `gamepage.art`, `gamepage.back`, `gamepage.title` (chips, logo or name, status), `gamepage.buttons`, `gamepage.download`, `gamepage.launch` (loading stage and prompt), `gamepage.media`, `gamepage.description`, `hints` |
| Media viewer | `mediaviewer.stage` |
| Settings | `settings.rail` or `settings.hub`, `settings.page` (rows and preview) |
| Side panels | `panel` (title, `padList`, hints) with its side and width as parameters |
| In-game menu | `gamemenu.tabs`, `gamemenu.page` |

The in-game menu and Settings start with these few large parts. Their insides are the most hand-built code in
Scarlett (the menu's view is 3,900 lines), and cutting them finer can wait until an author asks for it: a part can be
split into smaller ones later without breaking layouts that use the large one.

### 4. Data: feeds, change notice and item fields

- **Feeds by ID.** A node binds to a feed with the IDs in [surface-contracts.md](surface-contracts.md), read through
  `SurfaceModel.Read`.
- **Change notice.** `SurfaceModel` gains `FeedChanged(id)`. Each model raises it for the feeds an action or an
  outside change touched. Parts keep redrawing themselves as they do today; the notice is what generic primitives and
  templates redraw from. The tests hold each model to it (an action that changes a feed says so).
- **Item fields.** A template is drawn for one item of a feed (a game, a title, a store game, a friend). It binds to
  named fields of that item: `title`, `subtitle`, `art.cover`, `art.wide`, `art.square`, `art.logo`, `badge`,
  `installed`, `store`, `playTime`, `lastPlayed`. One projection per item type gives the fields; the names are the same
  ones plugins get in `GameInfo`. Images load through `ArtworkService` at the size the node is drawn at.
- **No paths or launch targets.** A field never gives a file path, a launch argument or an account ID. An action
  bound on an item runs on that item's own identity, held by Scarlett.

### 5. Templates

A template is a named tree of basic primitives for one item or one control, with visual states (`focused`,
`selected`, `pressed`, `disabled`) as property changes over a motion token's duration.

Scarlett Default's templates (`home-tile`, `game-card`, `pad-row`, `panel`, `toast`, `empty-state`) are listed in
its package under their names but drawn by today's controls, not from JSON. A theme replaces one by defining a
template with the same name; the control then draws its items from the theme's template. This keeps the default
tiles and rows byte-for-byte what they are, and still lets a theme redesign any of them.

### 6. Actions and input

- A focusable node names the actions its buttons run: `activate` for A, and optionally `x`, `y`, `menu`.
  Smart primitives also name their moves (`previous`, `next`).
- LB / RB, ≡, View, B and the Settings and power buttons stay global. A layout can't unbind them.
- The footer's hints come from the focused node's actions, as they come from the focused screen today.

### 7. Focus manager

- **Regions.** Every focusable node is a region with an ID: a button, a `carousel`, a `coverGrid`, a part that takes
  the cursor. Inside a region the node handles the controller itself (Left and Right in the row). When it can't move
  further, the manager moves the cursor to another region.
- **Explicit moves first.** A node can name its neighbour in each direction (`"up": "hero"`). Scarlett Default's
  layouts name every move, so the cursor goes exactly where it goes today.
- **Spatial moves otherwise.** Where no neighbour is named, the manager picks the nearest region in that direction
  from the rectangles actually on screen: one that overlaps the cursor's row or column first, then by distance.
- **One graph.** The shell's regions and the showing screen's are one set, so Up from the content reaches the header
  wherever a theme put it. This replaces the shell's `Zone` cursor.
- **Restoring.** The cursor is saved as a region ID and the item's focus ID (the IDs the view models already have),
  so it survives a rebuild, a theme change and a resume.
- **Reachability.** Before a layout is used, the validator walks the graph from the layout's start region and checks
  that every action the contract marks Required is on a region the cursor can reach, in each variant. Named moves
  are checked from the file alone (in the tests); spatial moves are checked by laying the screen out off screen at
  the handheld and TV sizes.

### 8. Loading and validating a package

Phase 4 loads bundled packages only: a folder of `theme.json`, `layouts/*.json` and `templates/*.json` shipped inside
Scarlett. Import, ZIP handling, the theme picker and recovery are phase 5 and follow extension-design.md.

- The parser, the node model and the validator are free of XAML and linked into the tests, so the Scarlett Default
  package is validated on every build and CI run.
- The validator reports by file and field: unknown node types, parts used on the wrong surface, unknown feeds,
  actions, templates and tokens, missing Required actions, unreachable regions, and limits (proposed starting
  points: depth 12, 400 nodes per layout, 60 per template).
- A surface with no layout in the active package, or whose layout fails, uses Scarlett Default's.
- The package's token section is applied to the static tokens before the shell is built. For Scarlett Default the
  values are the compiled ones, and a test holds the two equal.

### 9. Changing the theme while Scarlett runs

Applying a package rebuilds the shell's views from the new layouts; it doesn't patch them in place. Before the
rebuild Scarlett saves the tab showing, the overlays open and each one's cursor (by focus ID); after it, it restores
them. View models, feeds and the registry are untouched, so the game page stays on its game and Quick Resume is
unaffected. In phase 4 the only way to switch is a development file (`dev-theme` in LocalState, naming a bundled
package) and a development key that swaps live, for the proof below.

### 10. The proof

From extension-design.md: the same Home view model drives today's Home and a second layout with a vertical list and a
details pane. The second layout is a development-only package (`scarlett.dev.list-home`): a `list` on `home.games`
with a `game-list-row` template, a `game-details-pane` template on `home.hero`, a different accent, and everything
else inherited from Scarlett Default. To pass, both layouts must:

- move the cursor and launch, resume and close games with a controller,
- show and use Quick Resume,
- survive switching between the two while a game is selected, with the cursor still on it,
- reach the header, Settings and every tab.

This is the first point where a reskin can be seen on the Ally.

### 11. Performance rules

- A layout is parsed and validated once, when its surface is first built (the shell and the first tab at startup, the
  rest as the tabs are warmed, as now).
- Bindings are resolved when the view is built: a node holds a delegate to its feed and its actions. Nothing looks
  an ID up while a frame is drawn or a button is held.
- Parts and smart primitives keep their compositor motion. The renderer places them; it never drives them per frame.
- Measured before and after each surface with the existing frame probe walk: in the VM to compare builds, on the Ally
  against the target (120 fps at 7 W). Startup is measured to the first frame of an interactive Home.
- A surface isn't switched to its layout until its numbers are within run-to-run noise of the build before.

### 12. Checking that nothing changed

For each surface, a list of states (Home with and without Quick Resume in each placement, an empty library, the
game page for each kind of copy, each Settings layout…) is captured in the VM with the frozen demo Home at a fixed
size, before and after, and compared pixel by pixel by a script. The cursor paths are walked by hand on the Ally.

## Order of work

One pull request per step, each tested on the Ally before the next, as in phase 2.

1. **Format, loader and validator.** The node model, the parser, the validator's file checks and the Scarlett
   Default package's folder, with tests. No existing file changes and nothing on screen uses it yet.
2. **Home from its layout.** The renderer for basic primitives and parts, `FeedChanged`, and Home's XAML cut into
   its parts. Home is drawn from Scarlett Default's `home.json`. Screenshots identical; frame times compared.
3. **The proof.** `list`, templates, item fields, the rebuild on a theme change and the development theme. This is
   the checkpoint: if fidelity or frame times fall short here, the approach is revisited before any other screen
   is converted.
4. **The shell.** Header, tabs, footer and backdrop from `shell.json`; the focus manager replaces the shell's zones.
5. **Library.** 6. **Store and Game Pass.** 7. **Friends.** 8. **Game page, media viewer and loading screen.**
9. **Settings frame and side panels.** 10. **In-game menu.**
11. **Finish.** The `tv` variants, the off-screen reachability check, `home.shelf` for the Home row and Quick
    Resume, and the first draft of the authoring reference (node types, parts and their parameters, fields).

## What phase 4 leaves out

- Importing themes, the theme picker, the Keep theme prompt, safe mode and Reset theme (phase 5).
- The second official theme and the authoring kit (phase 5).
- Tokens for the overlay and the Command Center widget (phase 5).
- Layouts for onboarding, the sleep screen and the living-room menus (later; they take tokens only).
- Where a plugin's Home shelf shows in Scarlett Default (phase 6).

## Risks

| Risk | What limits it |
| --- | --- |
| Cutting Home's XAML into parts shifts something by a pixel or changes the row's motion | Parts keep their elements and code; only their parent changes. Pixel comparison per state, and Home goes first so this is found at once. |
| The renderer costs startup time or frames | Parse once, bind at build, no per-frame lookups; measured per surface with a rule that a surface isn't switched over until it matches. |
| Parts turn out too coarse for real themes, or too fine to keep stable | They are internal until phase 5 opens the format. The proof theme and the second official theme will show which parts need splitting before anything is promised to authors. |
| The focus manager moves the cursor differently from today somewhere | Scarlett Default names every move explicitly; the spatial rule only acts in themes that don't. |
| The step is large and sits on an untested stack | Step 1 is independent of the stack; the rest waits for it to merge (decision 5). The checkpoint after step 3 stops the work early if the approach is wrong. |
