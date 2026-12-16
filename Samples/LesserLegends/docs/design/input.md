# Mouse and touch input

How a player moves the camera, reads the board and plays cards, with a mouse and with a finger. The game is played
the same way with both. What differs is how a player reads something before acting on it: a mouse rests on it, and a
touch screen has no such state.

## One rule for touch: a tap reads first where a mouse would hover

Everything a mouse reads by hovering, a finger reads with a tap, or with a hold where the tap already means an
action.

| The player wants to | Mouse | Touch |
|---|---|---|
| Read a card in the hand | Rest the pointer on it | Tap it: it rises out of the fan |
| Play a card | Click it, or drag it out of the hand and let go over the board | Tap the raised card again, or drag it out of the hand |
| Pick a hex or a target for a step | Click it | Tap it |
| Read a figure on the board (its plaque) | Rest the pointer on it | Hold a finger on it, or tap it when it is not a choice of the step |
| Read a hint (a label's `title`) | Rest the pointer on it | Tap the label |
| Move the camera across the board | Drag with the left button, or hold W, A, S or D, or an arrow key | Drag with one finger |
| Zoom | Wheel, or drag with the middle button | Pinch |
| Turn the board | Drag with the right button, or hold Q or E | Twist two fingers |
| Ping a hex for the partner ([`pings-and-signals.md`](pings-and-signals.md)) | Alt-click, Ctrl-click or Cmd-click it | Tap the signal button, then the hex |

A card takes two taps because a tap cannot be taken back: the player has to be able to read a card's steps at full
size before it is played. Picking a hex takes one tap, because the highlights already show what the tap will do, and
a second tap for every move and attack would slow the whole battle.

A drag takes a card out of the hand with the pointer or the finger, and letting go above the hand plays it. A card
let go over the hand, or one that cannot be played now, goes back. A drag never also counts as a click or a tap, so
a card can be picked up, looked at and put back. With a finger the card is dragged the same way, because the card
takes the touch for itself rather than leaving it to the page.

What a tap showed stays up until the next touch anywhere. A raised card comes down when another card is tapped, or
on a tap outside the hand.

A pen works as a finger does: everything said here of a touch holds for a pen, apart from the pinch and twist, which
take two fingers.

## The deck screen

Cards and Deeds are dragged from where they lie to where they go ([`screens.md`](screens.md#deck)), with the mouse or a
finger. A press that moves far enough lifts the item, as in the hand. In the tray, which scrolls, a finger must first
rest on an item for a moment: a finger that moves at once scrolls the tray instead. `WebClient/scripts/deck-drag.ts`
runs the drag and tells the screen where the item was let go. Every drag has a press that does the same.

## The camera

The camera's pitch follows its distance from the board. From far away it looks down steeply, which reads the whole
island as a map. As the player zooms in, it levels out toward a low view across the board, which shows the figures
standing. At the distance that frames the whole board, the pitch is the one the battle opens with. The player never
sets the pitch directly, so there is one control for "closer", not two that have to be balanced.

Turning the board around its vertical axis is free at every distance.

The camera always looks at a point over the island: however far the player pans, by mouse, finger or key, it stops
where the island ends, so part of the island stays in the middle of the view and the board is never lost at sea.

Two fingers zoom by how far apart they move and turn the board by how far they twist. The board starts to turn only
after the fingers have twisted a little, so a pinch with an unsteady hand zooms without turning.

On a keyboard, W and S move the camera forward and back across the board as it faces, A and D to the left and
right, and the arrow keys do the same as W, A, S and D. Q and E turn the view left and right around the point it
looks at. The camera keeps moving while a key is held. It crosses the board at the same pace on screen at every
zoom. It has a little weight: it takes up speed over a moment when a key is pressed, and glides to a stop when the
key is let go. A key moves nothing while a form
field or a dialog has the focus.

The view stays where the player put it. Until the player first moves the camera, a change of the board's size, such
as a resized window, frames the whole board afresh for the new size. After that, a resize keeps the player's view.

A close-up the board is given by its `at` option, as the look test and screenshots use, names its own pitch and keeps
it.

## Pitfalls

- **A tap is told from a click by the press before it.** The browser reports a tap as a click, so the hand and the
  hints read the type of the press that came before the click. The last press's type is also kept on the page
  element (`data-input`), and the hand's hover styles apply only when it was not a touch, so a tapped card is not
  left hovered on a laptop with a touch screen.
- **A tap on a control is its action, not a hint.** The tap hints skip enabled buttons, links, form fields and
  elements marked `data-tap`, such as a card in the hand. A disabled button's hint says why it is disabled, and
  after a touch the button lets presses through to what is behind it.
- **The page must not act like a web page under a finger:** a long press selects no text and opens no menu, a
  double tap does not zoom, and pulling down does not reload (`WebClient/wwwroot/app.css`).

The gesture recognition (`board/board-input.ts`) and the camera math (`board/camera.ts`) have unit tests that run
without a browser.

Where the pointer is a finger, controls and text are sized for it, a pinch never zooms the page, and a tablet held
upright is asked to turn ([`installed-web-app.md`](installed-web-app.md#what-the-installed-app-looks-like)).

## Deferred

- Touch on the home screen beyond the hints. The hero shelf already takes a drag.
