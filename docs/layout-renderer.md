# Phase 4 design: layout renderer and focus manager

Status: agreed 2026-12-10 (the five decisions below, as recommended). Steps 1 and 2 are built (see
[Progress](#progress)): Home is arranged from Scarlett Default's layout, with nothing on screen changed. It fills in phase 4 of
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

Every node can have an `id`, a place in its parent (`row`, `column`, `rowSpan`, `columnSpan`, `align`, `alignX`,
`alignY`, `margin`, `width`, `height`, `minWidth`, `maxWidth`, `minHeight`, `maxHeight`), named moves (`up`, `down`,
`left`, `right`, section 7), and a `when` that shows it only while a feed has a value:

```json
{ "type": "part", "name": "home.hero.friends", "when": { "feed": "home.hero" } }
```

The place in the parent, as the renderer applies it:

- `row`, `column`, `rowSpan`, `columnSpan` place a node in a `grid`'s cells; under any other parent they are an
  error.
- `align` sets both axes: a corner (`topLeft`, `topRight`, `bottomLeft`, `bottomRight`), an edge's middle (`top` and
  `bottom` are centred across, `left` and `right` down), `center`, or `stretch`. `alignX` (`left`, `center`, `right`,
  `stretch`) and `alignY` (`top`, `center`, `bottom`, `stretch`) set one axis and leave the other at its default;
  they can't be given with `align`.
- `margin` is one number for every side, two (sides, then top and bottom) or four (left, top, right, bottom).
- `width`, `height` and their limits are pixels.
- Whatever a node doesn't give keeps the element's own value: WinUI's default (stretch, no margin, sized by its
  content) or, for a part, what its XAML says.

`when` is a comparison with one feed, nothing more: with `is`, the feed equals that value; without it, the feed has a
value that isn't empty, false or zero. Layouts have no expressions, loops or scripts. A part or a `template` node
names what it places with `name`; every other property is the node type's own (the catalog below).

A layout has a `default` variant and may have a `tv` one, used when the device profile is Living-room PC. More
variants (by screen shape) can be added later without breaking a layout that has only these.

### 2. Scarlett Default's Home, as it is written

```json
{
  "surface": "home",
  "variants": {
    "default": {
      "type": "layer",
      "focus": { "start": "row" },
      "children": [
        { "type": "part", "name": "home.quickResume.dock", "id": "dock", "align": "topRight", "margin": [0, 92, 48, 0], "width": 360,
          "left": "buttons", "down": "row" },
        { "type": "stack", "id": "hero", "align": "topLeft", "margin": [64, 124, 0, 0], "width": 700, "spacing": 12, "children": [
          { "type": "part", "name": "home.hero.source", "alignX": "left" },
          { "type": "part", "name": "home.hero.title", "alignX": "left" },
          { "type": "part", "name": "home.hero.meta" },
          { "type": "part", "name": "home.hero.friends" },
          { "type": "stack", "orientation": "horizontal", "spacing": 12, "margin": [0, 6, 0, 0], "children": [
            { "type": "part", "name": "home.hero.buttons", "id": "buttons", "down": ["strip", "row"], "right": "dock" },
            { "type": "part", "name": "home.hero.stats", "alignY": "center", "margin": [6, 0, 0, 0] } ] } ] },
        { "type": "stack", "alignY": "bottom", "margin": [0, 0, 0, 52], "spacing": 10, "children": [
          { "type": "part", "name": "home.quickResume.strip", "id": "strip", "margin": [64, 0, 0, 6], "up": "buttons", "down": "row" },
          { "type": "part", "name": "home.jumpLabel", "margin": [64, 0, 0, 0] },
          { "type": "carousel", "id": "row", "height": 232, "items": "home.games", "selected": "home.selected",
            "previous": "home.previous", "next": "home.next", "activate": "home.open", "y": "home.close", "tile": "home-tile",
            "up": ["strip", "buttons"] } ] },
        { "type": "part", "name": "home.empty", "align": "center" }
      ]
    }
  }
}
```

This is the package's `layouts/home.json` (`Scarlett/Themes/scarlett.default/`), and it holds exactly the numbers
ShellPage.xaml had: the `layer` is `HomeView`'s single cell, with the Quick Resume panel, the hero, the bottom stack
and the empty text back to front. Quick Resume is two parts, the strip and the panel (the dock); each shows itself
only when the player's Quick Resume setting picks it, so the layout places both and needs no `when`. The hero's
buttons carry `home.open`, `home.close` and `home.library` themselves (A on the Full library tile opens the
Library), and each Quick Resume part carries Quick Resume's actions. The parts keep their own look in the XAML (the
source pill's and the title box's heights among it: Home's code sizes the title box itself on a short screen); what
placed them is now the layout's.

The named moves are today's, for both placements. A move given as a list goes to the first node in it that is
showing:

| From | Strip placement | Dock placement | Row placement (Quick Resume in the row) |
| --- | --- | --- | --- |
| The row, Up | the strip | the hero's buttons | the hero's buttons |
| The hero's buttons, Down | the strip | the row | the row |
| The hero's buttons, Right (from the last button) | | the panel | |
| The strip, Up / Down | the buttons / the row | | |
| The panel, Left / Down past its last card | | the buttons / the row | |

Up from the row or the strip reaches the hero's buttons only while a game is picked (on the Full library tile it goes
to the header), and Up from the buttons, or from the panel's first card, goes to the shell's header. The header isn't
in Home's layout, so those moves aren't written here; they come with the shell's layout and the focus manager. Until
then the cursor moves by `ShellPage.Focus.cs` and Home's own code, and the moves in the file are validated only.

The hero's art sits behind every tab, so it belongs to the shell's layout (`home.hero.art` in the shell's backdrop
layer), as it does in today's XAML.

### 3. Parts per screen

Named from what is on screen today. Each row is one part or smart primitive a layout can place.

| Surface | Parts and smart primitives |
| --- | --- |
| Shell | `shell.backdrop` (plain, ambient wash, `home.hero.art`), `shell.profile`, `tabStrip`, `shell.downloads`, `statusArea`, `clock`, `shell.settings`, `shell.power`, `hints`, `shell.content` (where the showing tab goes), `shell.overlays`, `shell.toast` |
| Home | `home.quickResume.dock`, `home.hero.source`, `home.hero.title` (logo or name), `home.hero.meta`, `home.hero.friends`, `home.hero.buttons` (Play and Options), `home.hero.stats`, `home.quickResume.strip`, `home.jumpLabel`, `carousel` on `home.games`, `home.empty` |
| Library | `rail` on `library.sections`, `searchBar`, `library.sort`, `library.count`, `coverGrid` on `library.tiles`, `library.downloads` |
| Game Pass | `gamepass.count`, `gamepass.allGames`, `searchBar`, `shelves`, `coverGrid` for search results, `gamepass.loading` |
| Store | `rail`, `store.title`, `store.status`, `searchBar`, `shelves` |
| Friends | `friends.list`, `friends.empty` |
| Game page | `gamepage.art`, `gamepage.back`, `gamepage.title` (chips, logo or name, status), `gamepage.buttons`, `gamepage.download`, `gamepage.launch` (loading stage and prompt), `gamepage.media`, `gamepage.description`, `hints` |
| Media viewer | `mediaviewer.stage` |
| Settings | `settings.rail` or `settings.hub`, `settings.page` (rows and preview) |
| Side panels | `panel` (title, `padList`, hints) with its side and width as parameters |
| In-game menu | `gamemenu.tabs`, `gamemenu.page`; Quick access, the card (the `quick` context beside a game or app, and the `home` context over Home, drawn alike), is built from `gamemenu.tabs`, `gamemenu.game.header`, `gamemenu.game.actions`, `gamemenu.listHeading`, `gamemenu.openNow`, `gamemenu.recent`, `gamemenu.listRow` (both lists' rows, Recent's compact), `gamemenu.appsRow`, `gamemenu.appTile`, `gamemenu.rowPicture` (rows' and tiles' pictures), `gamemenu.listsEmpty` (over Home, while every list is empty), `gamemenu.tileGrid` (the full menu's Game tab), `gamemenu.tileBoard` (Command Center: `gamemenu.quickTile` by ID at Normal or Wide, `gamemenu.sliderTile` and `gamemenu.powerSliderTile` for Wide sliders and Power, `gamemenu.addTile`, `gamemenu.editRow` for Edit, Done and Reset to default), `gamemenu.fullMenu` (`quick` only), `gamemenu.homeDim` (`home` only) and `gamemenu.foot`, not yet named to layouts |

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
  named fields of that item: `title`, `subtitle`, `art.cover`, `art.wide`, `art.square`, `art.logo`, `art.icon` (an
  app's own icon alone on a clear square; none for a game), `badge`, `installed`, `store`, `playTime`, `lastPlayed`. One projection per item type gives the fields; the names are the same
  ones plugins get in `GameInfo`. Images load through `ArtworkService` at the size the node is drawn at.
- **No paths or launch targets.** A field never gives a file path, a launch argument or an account ID. An action
  bound on an item runs on that item's own identity, held by Scarlett.

### 5. Templates

A template is a named tree of basic primitives for one item or one control, with visual states (`focused`,
`selected`, `pressed`, `disabled`) as property changes over a motion token's duration.

A template file has a `name`, a `root` node and `states`; a state has a `duration` (a duration token or
milliseconds) and `set`, the properties it changes by node `id`:

```json
{
  "name": "game-list-row",
  "root": { "type": "stack", "orientation": "horizontal", "children": [
    { "type": "image", "field": "art.cover", "width": 48 },
    { "type": "text", "id": "title", "field": "title", "size": "body", "color": "textSecondary" } ] },
  "states": { "focused": { "duration": "durationFast", "set": { "title": { "color": "accent" } } } }
}
```

Scarlett Default's templates (`home-tile`, `game-card`, `pad-row`, `panel`, `toast`, `empty-state`) are listed in
its package under their names but drawn by today's controls, not from JSON: `theme.json` maps each template name to
its file, or to `"builtIn"` for one of these. A theme replaces one by defining a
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
- **Explicit moves first.** A node can name its neighbour in each direction (`"up": "hero"`), or a list of them
  (`"up": ["strip", "buttons"]`), of which the cursor goes to the first that is showing. A variant's root says where
  the cursor starts (`"focus": { "start": "row" }`). Scarlett Default's layouts name every move, so the cursor goes
  exactly where it goes today.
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
- The validator reports by file and JSON path, with a sentence the author can act on. Errors: unknown node types,
  surfaces, feeds, actions, templates and tokens (a token of the wrong kind too), parts used on the wrong surface,
  children under a node that holds none, a duplicate `id` in a variant, a move or `focus.start` that points at no
  node or at one that doesn't take the cursor, a `when` on an unknown feed, a missing `default` variant, a Required
  action no region the cursor reaches carries, and the limits: depth 12, 400 nodes per variant, 60 per template
  (`LayoutLimits`). Warnings: a property the node type doesn't know (so a newer optional field doesn't break an older
  Scarlett), an unknown variant, state or token section. A variant with no named moves at all, or without
  `focus.start`, is left to the on-screen check with a warning.
- A Required action is one the contract marks Yes. Where the contract ties it to something a layout can leave out,
  it is required only while that is in the layout: Quick Resume's actions while `home.quickResume.strip` or
  `home.quickResume.dock` is. Conditions on
  the game or the moment ("with more than one copy", "while it downloads", "over a game") count as always. The
  media viewer is drawn from the game page's model and only stepping through the media is required there.
- The loader reads a package through a small file interface (relative path in, bytes out, at most 512 KiB a file;
  JSON nests at most 64 deep), so the tests load from memory or the repository's folder. The app reads Scarlett
  Default from its own assembly: the package's files are embedded resources named `Scarlett.Themes.scarlett.default/`
  and their path in the package (`EmbeddedPackageFiles`), so the package can't be missing or edited on disk and
  costs no file search at startup. It refuses paths that leave
  the package (`..`, `.`, empty segments, rooted paths, drive letters, backslashes) and links. A package inherits the
  layouts, templates and tokens it doesn't define from its `base`, `scarlett.default` when it names none; Scarlett
  Default has no base, and a chain is at most four packages long.
- A surface with no layout in the active package, or whose layout fails, uses Scarlett Default's. If Scarlett
  Default's own can't be used (a load, validation or drawing error), each problem is logged once under `[Layout]` and
  the surface is arranged by a last-resort rule in code, so it still works: for Home, the panel at the top right, the
  hero's lines at the top left, the strip, label and row at the bottom and the empty text in the middle, with none of
  the layout's margins (`HomeLayout.LastResort`). The tests make this practically a build failure: Scarlett Default
  must load, validate and resolve with no problems, and its Home must place every Home part and the row once.
- The package's token sections are applied to the static tokens before the shell is built. For Scarlett Default the
  values are the compiled ones, and a test holds the two equal. Until step 3 Scarlett Default's `theme.json` has no
  token values at all, so the compiled tokens are the only ones.

A package is a folder with `manifest.json` (as [extension-design.md](extension-design.md#package-format-and-lifecycle)
has it, `kind` `theme`), the `theme.json` it names, and the files that names. `theme.json` has `apiVersion`, an
optional `base`, the token sections by kind (`colors`, `type`, `radii`, `durations`, `measures`, each token name to
its value), `templates` (name to file, or `"builtIn"`) and `layouts` (surface to file). This replaces the draft in
modular-architecture.md, whose sections (`typography`, `shape`, `motion`) and list of template files came before the
token names were settled:

```json
{
  "apiVersion": 1,
  "base": "scarlett.default",
  "colors": { "accent": "#E0313B", "surface": "#1C1C1C" },
  "type": { "body": 15 },
  "templates": { "game-card": "builtIn", "game-list-row": "templates/game-list-row.json" },
  "layouts": { "home": "layouts/home.json" }
}
```

Token names are design-tokens.md's and the Theming code's (`accent`, `titleLarge`, `radiusMedium`, `durationFast`);
the shared components' measurements are named by their group (`homeRow.focusHeight`, `shelf.tileWidth`). Where a
property takes a size or a color it takes either a literal (a number, `#RRGGBB`, `#AARRGGBB`) or a token of the right
kind; a grid length is also `auto`, `*` or `2*`.

The catalog (`Scarlett/Layout/LayoutCatalog.cs`) is the reference for what a layout may use until the authoring
reference is written (step 11):

| Node | Holds children | Takes the cursor | Its own properties |
| --- | --- | --- | --- |
| `grid` | yes | no | `rows`, `columns` (lists of lengths), `rowSpacing`, `columnSpacing` |
| `stack` | yes | no | `orientation` (`vertical`, `horizontal`), `spacing` |
| `layer` | yes | no | |
| `scroll` | yes | no | `orientation` |
| `text` | no | no | `text`, `feed`, `field`, `size`, `weight`, `color`, `opacity`, `textAlign`, `wrap`, `maxLines` |
| `image` | no | no | `source`, `feed`, `field`, `stretch`, `radius`, `opacity` |
| `shape` | no | no | `fill`, `stroke`, `strokeWidth`, `radius`, `opacity` |
| `spacer` | no | no | |
| `button` | yes (its content) | yes | `activate`, `x`, `y`, `menu`, `text` |
| `template` | no | no | `data` (a feed); the template is its `name` |
| `carousel` | no | yes | `items`, `selected`, `tile`, `focusScale`, `previous`, `next`, `activate`, `x`, `y`, `menu`. For now only on Home, as Home's row: `items` `home.games`, `selected` `home.selected`, `previous` `home.previous`, `next` `home.next`, `activate` `home.open`, `y` `home.close`, `tile` `home-tile`; anything else is an error that says it isn't available yet |
| `coverGrid` | no | yes | `items`, `selected`, `tile`, `activate`, `x`, `y`, `menu` |
| `shelves` | no | yes | `items`, `tile`, `activate`, `x`, `y`, `menu` |
| `list` | no | yes | `items`, `selected`, `itemTemplate`, `orientation`, `previous`, `next`, `activate`, `x`, `y`, `menu` |
| `padList` | no | yes | `items`, `selected`, `itemTemplate`, `previous`, `next`, `activate`, `x`, `y`, `menu` |
| `rail` | no | yes | `items`, `selected`, `previous`, `next`, `activate` |
| `searchBar` | no | yes | `search`, `typed` (actions taking the text), `placeholder` |
| `tabStrip` | no | no (LB / RB are global) | `items` |
| `clock`, `statusArea`, `hints` | no | no | `size`, `color` |
| `part` | no | per part | the part's parameters (none yet); the part is its `name` |

Parts are filled for Home and the shell. Of the shell's, the header's Downloads, Settings and Power take the cursor;
of Home's, the hero's buttons and both Quick Resume parts do. The other surfaces' parts are added as each is
converted. A node type limited to some surfaces for now says so in the catalog (`NodeTypeSpec.Availability`: surface
to the only value each property may have there).

### Drawing a layout

A layout is drawn in two steps, once, when its surface is built:

- **Resolving** (`LayoutResolver`, free of XAML and linked into the tests) turns a validated variant into a plan:
  every length, margin, size and alignment as a number or an enum, the stacks' orientation and spacing, the grids'
  rows, columns and spacings. The tests hold Scarlett Default's Home to today's numbers through it. What isn't drawn
  yet is an error with the file and path, never skipped: node types other than `layer`, `stack`, `grid`, `spacer`,
  `part` and `carousel`, a `when`, a token where a number goes (token values come from the package in step 3), a
  grid place outside a grid, a part placed twice.
- **Rendering** (`Layout/Rendering/LayoutRenderer`, XAML) applies the plan: layers and grids become `Grid`s, stacks
  `StackPanel`s, spacers empty `Border`s; a part is the surface's own element, moved out of wherever ShellPage.xaml
  declared it; a carousel is the element the surface supplies (Home's `RowHost`, drawn by Home's row code as before).
  It sets only what the plan gives. A root `layer` or `grid` with no place of its own is the host itself
  (`HomeView`), so the tree has no extra level. Code that needs a container gets it by its node `id` (Home's code
  fits the `hero` stack to the screen).

`HomeArrangement` does this for Home in the shell's constructor, before Home's code reads any size, and logs how long
loading, validating, resolving and drawing took as `[Layout] home: … ms`. Nothing in the layout code runs per frame or
per button press.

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
2. **Home from its layout.** The resolver and the renderer for `layer`, `stack`, `grid`, `spacer`, parts and Home's
   `carousel`, Home's XAML cut into its parts, Scarlett Default embedded in the app. Home is drawn from Scarlett
   Default's `home.json`. Screenshots identical; frame times compared.
3. **The proof.** `FeedChanged`, drawing `when`, the other basic primitives (`text`, `image`, `shape`, `scroll`,
   `button`, `template`), `list`, templates, item fields, token values from the package, the `carousel` on any feed,
   the rebuild on a theme change and the development theme. This is the checkpoint: if fidelity or frame times fall
   short here, the approach is revisited before any other screen is converted.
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

## Progress

- **Step 1: format, loader and validator** (branch `layout-renderer`). Adds `Scarlett/Layout/`, free of XAML and
  linked into the tests: the model (`LayoutModel`: layout, node, template, theme definition, manifest, the loaded
  theme, problems), the parser (`LayoutParser`, `System.Text.Json`'s `JsonDocument` read by hand, bounded in size and
  depth, never throwing), the catalog (`LayoutCatalog`: node types and their properties, every surface's feeds and
  actions with which are Required, Home's and the shell's parts, token names by kind, the built-in templates), the
  validator (`LayoutValidator`) and the loader (`ThemeLoader`, `IPackageFiles`, `FolderPackageFiles`), with the
  limits in `LayoutLimits`. Scarlett Default's package is `Scarlett/Themes/scarlett.default/` (manifest, `theme.json`
  with the built-in templates and no token values, `layouts/home.json`); it isn't in the app's project or package
  yet, as nothing loads it at runtime. The tests hold the catalog to the view models and to surface-contracts.md's
  Required column, and load and validate the repository's Scarlett Default with no problems. No existing app code
  changed and nothing on screen uses it.
- **Step 2: Home from its layout** (branch `home-layout`). Home's arrangement is built at startup from Scarlett
  Default's `layouts/home.json` instead of being fixed in ShellPage.xaml, with nothing a player sees or does changed.
  Home's parts stay named elements in ShellPage.xaml with their own look, without what placed them; the shell moves
  them into the tree the layout describes (`HomeArrangement`, `LayoutRenderer`), and Home's code gets the hero's
  stack from it by its `id`. The format gained `alignX` and `alignY` (one axis each); the catalog gained Home's
  parts as listed above (Quick Resume as a strip part and a dock part, its actions Required while either is in the
  layout) and the carousel's limit to Home's own row. `LayoutResolver` and `HomeLayout` (Home's parts, its checks and
  the last-resort arrangement) are free of XAML and tested: Scarlett Default's Home resolves to ShellPage.xaml's
  former numbers, places every part and the row once and has no problems. The package is embedded in the app
  (`EmbeddedPackageFiles`). The cursor still moves by `ShellPage.Focus.cs` and Home's own code; the layout's named
  moves describe today's moves for both Quick Resume placements and are validated only. Left for step 3:
  `FeedChanged`, `when`, the other primitives, token values from the package, theme switching and the focus manager.
