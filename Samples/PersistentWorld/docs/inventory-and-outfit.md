# Inventory and outfit

A player carries an inventory of items, coins included, and wears an outfit of clothes, one garment per slot. Item
types, their categories and the clothing slots all come from the game config, so a designer adds a crop, a tool or a hat
by adding rows. Items also lie in the world: a player can drop a stack on the ground and anyone allowed to can pick it
up. What makes this interesting is where the inventory and the outfit live. They are part of the player's belongings,
which are in the player's own model at home and in the world's custody during a visit ([`custody.md`](custody.md)), so
the same rules run against two different models, and every in-world change to them is a world action that only the
server and the owner's own client can fully check.

Trading items between players is in [`trading.md`](trading.md), and buying and selling them in
[`merchant.md`](merchant.md).

## Item types come from config

Every item type is a row of the `Items` sheet (`ItemInfo` in [`ItemConfig.cs`](../SharedCode/Items/ItemConfig.cs)): its id
(`ItemTypeId`), which saved state stores, so it never changes; the name players see; its category; its icon; and, for
clothing, the slot it is worn in and its art. The sheet's columns are in
[`GameConfigSource/README.md`](../GameConfigSource/README.md#item-types).

**What an item is for comes from the rest of the config, not from a type field.** An item type with a row in the `Crops`
sheet is a seed ([`crops.md`](crops.md)), one with a `ClothingSlot` is clothing, and the coin and the shovel are the item
types that the `Global` sheet names (`CoinItem`, `ShovelItem`). So a seed could grow into a pair of trousers, and the config
build would accept it. A **category** is only a label: the inventory shows it in an item's details, and the merchant lists its
goods in groups in the order of the `ItemCategories` sheet ([`ItemCategories.cs`](../SharedCode/Items/ItemCategories.cs)).

**The coin is an ordinary item**, held, dropped, picked up and traded like any other, so nothing that moves items needs to
know about money. The client lists it first (`InventoryOrder`), and the rest in the config's order.

## The inventory

`Inventory` ([`Inventory.cs`](../SharedCode/Items/Inventory.cs)) is a count per item type, with no slots and no weight, and it
lists only the types the player has. `Inventory.MaxCount` keeps every count from overflowing:

- `CanAdd` and `Add` are for a change that a rule decides, such as a pick-up or a harvest, which is refused with
  `InventoryFull` rather than going over.
- `AddUpToMax` is for items that must be accepted, such as belongings coming home or an allotment's sale price; what doesn't
  fit is lost.

A new player gets the `StarterKit` sheet (`PlayerModel.GrantStarterKit`): coins, seeds and a set of clothes, with a `Wear`
column that dresses the player in a garment rather than putting it in the inventory. Mail attachments, which an operator
sends from the LiveOps Dashboard, and development grants (`PlayerDevGrantItems`) also add to the inventory at home
([`client.md`](client.md#the-mail-at-home)).

## The outfit

`Outfit` ([`Outfit.cs`](../SharedCode/Appearance/Outfit.cs)) holds at most one garment per clothing slot. The slots are
the `ClothingSlots` sheet's rows, from head to feet; a slot's id is also the name of its layer in the art pack, and its
`EmptyText` says what shows when nothing is worn there, such as "Plain gown"
([`ClothingSlots.cs`](../SharedCode/Appearance/ClothingSlots.cs)). The base character has its own gown and shoes, which
aren't items, so a character with nothing worn is still dressed.

**A worn garment is out of the inventory.** Wearing moves one garment from the inventory into its slot, and wearing into an
occupied slot swaps the two. Taking off moves it back. So a player can't trade or drop what they wear without taking it off
first, and the inventory and outfit together always count every garment once.

**The rules come in two parts** ([`ClothingRules.cs`](../SharedCode/Appearance/ClothingRules.cs), [`Belongings.cs`](../SharedCode/Player/Belongings.cs)):

1. What depends only on the action and the config, such as whether the item is clothing for that slot
   (`ClothingRules.CheckGarment`, `CheckSlot`). Every copy of a world can check this.
2. What depends on the belongings, such as whether the garment is in the inventory (`Belongings.WhyNotWear`,
   `Belongings.WhyNotTakeOff`). Only a copy that can see the belongings checks this.

**At home and in a world, the same rules run on different belongings** ([`AppearanceActions.cs`](../SharedCode/Appearance/AppearanceActions.cs)):

| | At home | In a world |
| --- | --- | --- |
| Actions | `PlayerWearItem`, `PlayerTakeOffItem` | `WorldWearItem`, `WorldTakeOffItem` |
| Changes | `PlayerModel.Belongings.Outfit` | The outfit in custody, and the character's visible copy, `WorldCharacter.Outfit` |
| Refused when | Any belongings are away in a world (`PlayerCustody.IsHome`) | The sender's character isn't in the world |

The world action changes two things because the outfit in custody is private, and other players need to see what the character
wears. The character arrives in the world wearing a copy of the outfit in custody (`WorldPlayerArrived`), and after that only
the player's own wear and take-off actions change it, checked against the outfit in custody. Another player's client can't see
the custody, so it runs only the first part of the rules and changes only the visible copy, which the server has already
accepted.

## Items on the ground

A player drops a stack from the inventory with `WorldDropItems`, and any player allowed to can pick it up with
`WorldPickUpItem` ([`WorldItemActions.cs`](../SharedCode/World/WorldItemActions.cs), [`GroundItems.cs`](../SharedCode/World/GroundItems.cs)).
A `GroundItem` has an id, unique in its world and never reused, an item type and count, a tile, the player who dropped it, and
the time its expiry counts from. Stacks are part of the world's model: saved, so they stay while nobody is there, and visible
to every client in the world. Several stacks can lie on one tile, and a stack is always picked up whole.

- **Dropping** puts the stack on the tile the character stands on, or in mid-step, the tile it is stepping onto
  (`PositionRules.DropTileOf`). It needs the items in the inventory, checked where the belongings are visible, and room on
  the ground: a world holds at most `MaxGroundItemsPerWorld` stacks.
- **Picking up** needs the stack to be on the character's tile or one next to it (`PositionRules.IsWithinPickUpReach`), to be
  allowed, and to fit in the inventory.

**Who may pick up depends on the ground** (`GroundItemRules.IsAllowedToPickUp`). Open ground is any tile not on an owned
allotment. There, anyone may. On an owned allotment, the owner may, and so may the player who
dropped the stack. So dropping something on your own allotment keeps it safe, and dropping it on someone else's gives it to
them while you can still take it back ([`allotments.md`](allotments.md#what-lies-on-an-allotment)).

**Stacks on open ground expire** `GroundItemLifetime` after `ExpiryCountsFrom`, which is the drop, or the sale of
the allotment the stack lies on. A stack on an owned allotment never expires. Expiry is judged by time, like a crop's growth:
an expired stack counts as gone at once for a pick-up and on every client's map, with no action needed. The server removes
expired stacks with a server action, `WorldRemoveExpiredGroundItems`, which the world's actor issues as it starts and
periodically after that (`CheckGroundItemExpiry` in [`WorldActor.cs`](../Backend/Server/World/WorldActor.cs)). The removal
is a cleanup, not a rule: when it runs changes no player's outcome, except that an expired stack counts towards
`MaxGroundItemsPerWorld` until it is removed.

## Item types across config updates

A world holds only item types that its config has: it turns away a check-in with any other until it has restarted onto the
config that has it, so no in-world feature has to handle an item type that its config lacks
([`content-and-config-updates.md`](content-and-config-updates.md#an-item-type-that-the-world-doesnt-know)).

The other direction is left out to keep the sample simple: removing an item type from a published config, or changing one so
that existing items can't be what they are (a worn garment moved to another slot, say), isn't supported
([`content-and-config-updates.md`](content-and-config-updates.md#what-isnt-supported)).

## How the client shows them

- **Icons.** An item is drawn with its icon art from the art pack when it has `IconArt`, and otherwise with its `Icon` text
  ([`ItemIconRef.cs`](../WebClient/Components/Items/ItemIconRef.cs)). The page and the map use the same choice, and the config
  build tests check that every `IconArt` is in the pack.
- **The inventory sheet** in a world ([`ItemsHud.razor`](../WebClient/Components/Items/ItemsHud.razor)) shows the inventory in
  custody, a slot per item type with its icon and count. A selected item can be dropped, all or a chosen count, and a selected
  seed can be planted. Dropped and planted items show as "Dropping…" or "Planting…" until the world runs or refuses the action.
- **Stacks on the map** that the player may pick up from where they stand are highlighted, and a context button picks up the
  nearest (`GroundItemReach.cs`). Tapping a stack in reach picks it up; tapping one out of reach walks towards it. A stack the
  player may not pick up says whose allotment it is on.
- **The wardrobe** ([`WardrobePanel.razor`](../WebClient/Components/Wardrobe/WardrobePanel.razor)) shows a preview of the
  character, the slots from head to feet and the clothes in the inventory; tapping a garment wears it and tapping a worn one
  takes it off. The same component serves in a world and at home, through a changer
  ([`ClothesChanger.cs`](../WebClient/Components/Wardrobe/ClothesChanger.cs)): `WorldClothesChanger` sends the world actions
  and shows a slot as changing until the world has run them, and `HomeClothesChanger` runs the player actions, which apply at
  once. The map and the preview draw an outfit from the art pack by its outfit key, such as `head=straw-hat|feet=rain-boots`
  ([`OutfitKeys.cs`](../WebClient/Components/Wardrobe/OutfitKeys.cs)).
- **At home**, the home view shows the wardrobe and the inventory from `PlayerModel.Belongings`, with names, icons and art from
  the player's own config ([`client.md`](client.md)).

Operators see a player's inventory and outfit on the player's page in the LiveOps Dashboard, at home or as last mirrored from
a world ([`dashboard.md`](dashboard.md)).

## Tests

- `AppearanceTests`, `BelongingsTests` and `ItemActionTests` (shared-code unit tests, `Backend/SharedCode.Tests/`).
- `ItemsTests`, `ItemsHudTests`, `WardrobeTests`, `HomeWardrobeTests`, `HomeInventoryTests` and `DashboardPlayerItemsTests`
  (browser tests and client tests without a browser, `WebClient.Tests/`).
- The bots drop and pick up items all the time ([`bots.md`](bots.md#walking-and-items)).

## See also

- [`custody.md`](custody.md): where the inventory and the outfit are while the player is in a world.
- [`trading.md`](trading.md) and [`merchant.md`](merchant.md): trading items, and buying and selling them.
- [`allotments.md`](allotments.md): the owned ground that keeps a dropped stack safe.
