# Lesser Legends — Theme and Visual Identity

The world, the tone and the look of the game: what it should feel like, and why. How to build interface and art
in this look is in [`ui-style-guide.md`](ui-style-guide.md), and how the 3D module renders in
[`3d-views.md`](3d-views.md).

## Creative premise

**Lesser Legends** is a colorful tactical odyssey about exceptional mortals who have inherited
magical heroic titles called **Epithets**.

Truly legendary deeds leave an impression on the world. Long after the original hero is gone,
that impression can attach itself to somebody new: _She Who Carries the Gate_, _Keeper of the
Four Winds_, or _The Man Twice Buried_. An Epithet grants one impossible, narrowly defined power,
along with the expectations and unfinished trouble of everyone who carried it before.

The heroes are not gods or demigods. They have borrowed myths rather than divine blood. They are
talented, mortal, fallible people trying to live up to legends that have already become larger than
life.

The campaign travels across a sunlit archipelago of quarrelling city-states, monster-haunted
vineyards, broken colossi, inconvenient oracles, and islands that do not always stay in the same
place. Each tactical scenario is presented as another **Labor** in the party's rapidly expanding
epic.

## Tone

The tone is earnest heroic adventure with a light comic tint. Danger and sacrifice remain real;
humor comes from the collision between grand mythology and ordinary personality.

- Prophecies can be majestic and administratively unhelpful.
- Public retellings exaggerate the party's victories before the party has left town.
- Monsters have understandable, occasionally ridiculous grievances.
- Heroes disagree with the narrator's version of events.
- A legendary labyrinth can still violate building codes.

The world should feel warm, theatrical, and inviting rather than cynical or grimdark.

## Hero design doctrine

Every playable hero needs five connected traits:

1. A one-sentence legend.
2. A board-altering gameplay rule unique to that hero.
3. A recognizable silhouette and dominant color pairing.
4. A personality shaped by the practical consequences of their power.
5. A comic weakness that creates situations without making the hero incompetent.

Heroes are always presented as specific people first and combat roles second. Their Epithet is the
fantasy equivalent of a superhero identity: memorable, visual, and capable of accumulating a
public reputation.

## Starting heroes

### Thessa the Gatebreaker

A former mason carrying an indestructible bronze temple door. She insists the Epithet selected her
because it recognized professional competence.

Thessa is practical, protective, and unimpressed by prophecy. Her visual language is cobalt,
bronze, squared shapes, and a massive rectangular silhouette. Her current deck emphasizes force,
wide blows, pushing, and refusing to yield. Her trait, **Momentum**, is in
[`game-design.md`](game-design.md#heroes-and-traits). A later mechanical expansion should let her plant the Gate onto
the board as cover, an obstacle, or a surface to slam enemies into.

### Evadne of the Four Winds

A courier who borrowed four sacred winds to avoid making a late delivery. She never returned them.
The winds now inhabit painted amphorae on her belt and behave like badly trained pets.

Evadne is restless, inventive, charming, and always technically late. Her visual language is
magenta, turquoise, ribbons, round ceramic shapes, and a permanently windblown silhouette. Her
current deck expresses different winds through ranged attacks, movement, jumps, healing breezes,
and elemental bursts, each card invoking one wind (**Winds**). A later mechanical expansion should let her release a
persistent wind that changes movement and projectiles for everyone on the board.

## Future hero seeds

- **Kleon, the Man Twice Buried:** controls both himself and an independent shadow; actions can
  originate from either or affect the line between them.
- **Myrto, Host of the Endless Feast:** gathers ingredients from conditions, terrain, and defeated
  foes, then combines them into temporary recipes.
- **Aster, Favored by Nobody:** stores her setbacks, such as wounds taken and blows that fall short of a
  kill, and later transfers that accumulated bad luck to enemies or converts it into one spectacular success.

## Visual thesis: Mythic Comic

The art direction combines Greek epic imagery with the graphic language of colorful comic books:

- Thick, expressive ink outlines and clean silhouettes.
- Flat, saturated local color with ultramarine and violet shadows.
- Halftone dots, hatching, misregistration, and worn print texture.
- Dramatic foreshortening, energetic poses, and oversized readable equipment.
- White limestone, turquoise seas, terracotta orange, sun gold, olive green, and bougainvillea
  pink.
- Painted pottery, mosaics, laurels, meanders, and carved borders used as graphic motifs.

The intended feeling is **Saturday-morning Homeric epic**: bold, theatrical, charming, and easy to
read at play speed.

### Palette

The palette has six roles, deep ink (midnight navy), sea (saturated turquoise), sun (warm yellow), clay
(terracotta), marble (warm cream) and foliage (olive green), and one color per hero: Thessa cobalt, Evadne magenta.
The values are the color tokens in `WebClient/wwwroot/app.css`.

### Interface language

- Each ability card is a comic cover: the card's own art out to a thin band of the hero's color inside an ink edge,
  the name as a yellow comic logo, a corner box in the hero's color with the hero's emblem or, on Evadne's cards, the
  wind by color and direction, and a sticker for each step down the left edge. A sticker's shape and color say what
  the step does (a turquoise hexagon to move, a red burst to attack, a green heart to heal, a steel shield, a violet
  card to draw) and its number how much, with the step's options as chips beside it. A caption box at the bottom says
  the same steps in words. A number the hero's bonuses raise is gold. A card that exhausts carries a "One shot!"
  burst. Upgrades are variant covers: stars for the tier, the archetype as a tag, and from tier 2 a foil finish over
  the art, with the band around it silver at tier 2 and gold at tier 3.
- A hero's plaque in battle is printed like a card: an ink frame in the hero's color, the portrait in a box of that
  color with the head rising over its top edge, the name as a gold comic logo, the plays left as gold cards, its
  Deeds as gold tags, and what the hero is doing as a sticker pasted over the edge
  ([`screens.md`](screens.md#the-plaques)). A partner's hero on the board carries a name tag in the hero's color,
  leaning like a pasted tag, and a ping is a speech balloon lettered in the hero's color
  ([`pings-and-signals.md`](pings-and-signals.md#what-the-players-see)).
- Hero portraits and effects are allowed to break their frames.
- Scenario introductions resemble issue covers: `LABOR I — THE VERY STOLEN SUN`. Not built: a battle opens with a
  banner that names its island.
- The game's icon is a gold hexagon badge in heavy ink, with a bronze helmet and red plume in front of it and a cream
  laurel wreath around it, both breaking out of the hexagon. The browser tab shows the badge alone; the installed app's
  icon sets it large on plain cobalt with a faint halftone screen, so it still reads at launcher size.
- The title is a comic masthead: "Lesser Legends" in chunky italic yellow letters with a Greek key in their faces,
  a red block shadow, an ink outline and a cream sticker edge, tilted up to the right.
- The loading screen is the game's cover: Evadne and Thessa burst in from either side of a starburst, the title
  stands on the burst, and what the game is doing is printed in a cream caption box below. The iOS app opens on the
  same picture, and the home screen keeps it, blurred, behind the panel until the Sea Chart has drawn.
- Narration uses cream rectangular caption boxes; character interjections use speech balloons.
- Used actions desaturate like panels whose ink has drained away.
- Lost abilities become torn or heavily crossed-out panels.
- Impact effects use starbursts, speed lines, pottery fragments, and concise display lettering.

### Environment

Battlefields resemble small, tactile island dioramas. Water or deep blue negative space frames
sunlit paths made from warm limestone and terracotta. Blocking terrain should read as chunky ruins,
olive trees, or monumental pottery. Difficult terrain becomes shallow turquoise water.

The board, characters, cards, and interface all share the same outline weight and palette. What is generated
illustration and what is drawn in code is in
[`ui-style-guide.md`](ui-style-guide.md#what-is-generated-and-what-is-drawn-in-code).

## First playable Labor

**Labor I — The Very Stolen Sun**

The self-appointed King Braggas has stolen a ceremonial sun-disc and declared noon canceled until
the neighboring city recognizes his title. Thessa and Evadne arrive to recover it from his camp of
bronze-masked braggarts.

His henchmen are colorful theatrical bandits rather than anonymous ones, establishing the recurring-villain
structure. The game as built has his bandits but not this story: the enemies are the Bandit Guard, Slinger and Captain
and King Braggas himself (`Enemies.csv`), on the islands of `Islands.csv`, and no screen names a Labor.

## Naming and writing

- Game title: **Lesser Legends**.
- Tagline: **Every legend starts with a very bad idea.**
- Scenarios are **Labors** (not yet used in the game's text).
- Experience is **Renown** in player-facing copy. Loot is **gold**, and what a level grants is **upgrade points**.
- A battle ends as **The tale is told**, **The party retreated** or **The party has fallen**, and a tale that is
  told is a **Footnote**, a **Song** or a **Legend**.
- Copy is concise, confident, and lightly theatrical. Jokes should reveal character or world logic,
  not undermine the stakes.

## 3D direction: Inked Diorama

The board is a sculpted island diorama rendered in real time, with the Mythic Comic language carried
into 3D. How it is built and rendered, and its look test, are in [`3d-views.md`](3d-views.md).

![Tactical view](images/board-tactical.png)

![Low view](images/board-low.png)

### Rules

- **Value structure.** The sea is the darkest and most saturated area. Walkable paving is light,
  warm, and low in contrast. Game pieces are the most saturated things on the board, and each one
  sits in a soft ultramarine shadow pool that darkens the paving around its base. This ordering
  is what separates foreground from background, so new terrain art must not break it.
- **Terrain reads by color.** Walkable hexes are continuous cream limestone paving. The hex grid is a thin warm-brown
  groove plus a terracotta guide line inside each hex, never an ink line: it stays readable at rest, and the highlights
  carry it when it matters. Blocked hexes are overgrown green and carry a small group of scenery: olive trees, a ruin,
  or amphorae. Difficult terrain is a sunken turquoise pool.
- **Miniature scale.** The board reads as a tabletop miniature. A figure's card is clearly taller than a
  hex is wide (`MINI` in `board/board-kit.ts` and `STANDEE` in `board/standee.ts`): readability of the characters
  comes before strict scale. Its base covers most of the hex, and no scenery piece is much taller than a figure. The
  far and near edges of the picture go slightly out of focus, as in a photo of a small model.
- **Outline hierarchy.** Every object has a navy ink outline of fixed screen width. Heroes and
  enemies are die-cut cards instead: their art carries a cream border and ink line, then a thick band in
  the owner's color and an outer ink line. Nothing else gets a colored band.
- **Comic light.** Sunlight has two bands, lit and shadowed, and the border between them breaks
  into halftone dots. Shadows lean ultramarine, never gray. The sun sits in front of the board so
  camera-facing surfaces are lit and shadows fall away from the player.
- **Game pieces.** Flat illustrated cardboard cutouts on chunky 3D plastic pedestals, the kind used in
  tabletop games: the characters stay 2D pictures and only the bases are sculpted. The 3D world is the diorama
  and the characters are printed pieces standing in it.
  - **The card** is a die-cut figure in the Mythic Comic style, so the board pieces carry the same art as the
    hero plaques and cards. It is laminated: a shine sweeps across it every few seconds. It is several layers
    thick, so its cardboard edge shows when it turns.
  - **The band.** Outside the art's own cream border, a thick band in the owner's color and an outer ink line
    follow the die-cut shape: Thessa cobalt, Evadne magenta, the bandits orange, a captain crimson and the king
    gold. So every piece separates from the cream paving and its side reads at a glance: the heroes cool, the
    bandits warm. On the Sea Chart the king keeps his violet.
  - **The pedestal** is glossy plastic in the same color, with a gold inlay ring, and a dark clip holds the card.
    It stays flat on the board, turned to the camera. The card hinges back in its clip to face the camera, so the
    art is read nearly face-on from high above and stands upright when the camera is low.
  - **Pieces stay rigid.** They hop between hexes and wobble on landing. An enemy that arrives with a wave drops
    onto its hex from above and lands with a harder wobble. They flip over when they change direction, the active
    piece is held just above the board, a hit rocks a piece on its base, and a defeated piece's card falls flat
    on its back.
  - **A piece is never hidden.** A piece that stands in front of the piece in focus (hovered, active, or a valid
    target) turns into a see-through dot screen. Scenery between the camera and any piece (olive trees, urns,
    ruins) opens the same dot-screen window around that piece. Health bars sit at the foot of each piece, on its
    own hex, and are hidden by pieces in front of them.
  - **On the home screen** the player's heroes are the same pieces. The selected hero sways slowly from side to
    side, so its cardboard edge and the shine show, and it hops and spins once when the player picks it.
- **Feedback language.** Highlights are flat "printed" shapes with an ink line on both sides:
  azure with a halftone fill for movement, red with a turning dashed border for attack targets,
  white for the hovered hex (it pops when entered), and a turning gold
  ring under the selected figure. A figure that can be attacked or healed has its colored band turn a
  pulsing red or green, and a bobbing arrow appears above it, so the target reads even when the figure hides its hex.
- **Life.** Motion stays small and never moves gameplay objects off their hex:
  swaying olive trees and grass, foam rings, pool ripples, drifting petals, gulls, cloud shadows,
  and a slowly turning ring of cloud banks on the horizon.
- **Camera.** The board opens looking down at a slant. Zooming in levels the camera down to a low view across the
  board, where the background is only sea, sky and the cloud banks: no other scenery stands on the horizon. Zooming
  out raises it toward overhead, where the island reads as a map ([`input.md`](input.md#the-camera)).
