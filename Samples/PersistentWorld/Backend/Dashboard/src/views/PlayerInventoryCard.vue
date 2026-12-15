<template lang="pug">
//- Lists the player's items, one row for each item type, with how many the player has in all. Coins are an item like any other.
//- While the player is in a world, the world has their belongings in custody, and the count adds up the player's copy of them
//- (PlayerModel.Custody.BelongingsMirror), which is as of the world's last save, and what reached home during the visit
//- (PlayerModel.Belongings), which joins the belongings when they come home. A count with any of it at home then has an asterisk,
//- whose tooltip says how it splits.
//- The card is read-only. Operators give items with in-game mail, which the player claims at home.
MListCard(
  title="Inventory"
  :item-list="rows"
  :get-item-key="getRowKey"
  :get-search-fields="getRowSearchFields"
  :sort-options="sortOptions"
  empty-list-message="The player has no items."
  :error="playerError ?? gameDataError"
  data-testid="player-inventory"
  )
  template(#default="{ entries, sort, setSort }")
    MItemTable(
      :columns="columns"
      :entries="entries"
      :sort="sort"
      @update:sort="setSort"
      )
      template(#cell-name="{ item: row }")
        span(:data-testid="`player-inventory-item-${row.itemId}`") {{ row.icon }} {{ row.displayName }}
      template(#cell-count="{ item: row }")
        span(data-testid="player-inventory-count") {{ row.total.toLocaleString() }}
        MTooltip(
          v-if="row.split"
          :content="row.split"
          no-underline
          class="tw-ml-0.5 tw-cursor-help tw-text-orange-500"
          data-testid="player-inventory-split"
          ) *
</template>

<script lang="ts" setup>
import { computed } from 'vue'

import { getGameDataByLibrarySubscriptionOptions, getSinglePlayerSubscriptionOptions } from '@metaplay/core'
import { MItemTable, MListCard, MTooltip, makeListCardBuilder, type ItemTableColumn } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import { type PlayerModelJson, describeItem, tryGetCustodianWorld } from '../player'

const props = defineProps<{
  /**
   * The player's entity id, such as `Player:0123456789`.
   */
  playerId: string
}>()

/**
 * One item type that the player has, with how the game config shows it.
 */
interface InventoryRow {
  itemId: string
  displayName: string
  icon: string
  /** How many the player has, at home and in the world's custody together. */
  total: number
  /** While a world has the belongings in custody and some of these are at home, how the total splits; otherwise undefined. */
  split: string | undefined
}

const { data: playerData, error: playerError } = useSubscription(() =>
  getSinglePlayerSubscriptionOptions(props.playerId)
)

const { data: gameData, error: gameDataError } = useSubscription(() =>
  getGameDataByLibrarySubscriptionOptions(['Items'])
)

/**
 * The player's model, typed as PlayerModelJson from the untyped subscription payload.
 */
const model = computed<PlayerModelJson | undefined>(() => playerData.value?.model)

/**
 * A row for each item type that is at home or in the world's custody, or undefined until the player's details have loaded.
 */
const rows = computed((): InventoryRow[] | undefined => {
  if (!model.value) return undefined
  const inWorldCustody = tryGetCustodianWorld(model.value) !== undefined
  const home = model.value.belongings.inventory.items
  const inWorld = model.value.custody.belongingsMirror?.inventory.items ?? {}
  const itemIds = new Set([...Object.keys(home), ...Object.keys(inWorld)])
  return [...itemIds].map((itemId) => {
    const atHome = home[itemId] ?? 0
    const atWorld = inWorld[itemId] ?? 0
    return {
      itemId,
      total: atHome + atWorld,
      split: inWorldCustody && atHome > 0 ? describeSplit(atHome, atWorld) : undefined,
      ...describeItem(gameData.value?.gameConfig.Items, itemId),
    }
  })
})

/**
 * Says how a total splits between home and the world, for example "Of these, 2 are at home and 5 in the world."
 */
function describeSplit(atHome: number, inWorld: number): string {
  const home = atHome === 1 ? '1 is at home' : `${atHome.toLocaleString()} are at home`
  const world = inWorld === 0 ? 'none' : inWorld.toLocaleString()
  return `Of these, ${home} and ${world} in the world.`
}

const listCardBuilder = makeListCardBuilder<InventoryRow>()
const getRowKey = listCardBuilder.keyGetter((row) => row.itemId)
const getRowSearchFields = listCardBuilder.searchFieldsGetter((row) => [row.displayName, row.itemId])

/**
 * The first option is the card's default sort: by display name.
 */
const sortOptions = {
  name: listCardBuilder.sort('Name', 'A-Z', 'Z-A', (row) => row.displayName),
  count: listCardBuilder.sort('Count', 'Fewest first', 'Most first', (row) => row.total, true),
}

/**
 * The table's columns. Each one's `sortKey` is the id of the sort option it sorts by.
 */
const columns: ItemTableColumn[] = [
  { id: 'name', label: 'Item', sortKey: 'name' },
  { id: 'count', label: 'Count', align: 'right', noWrap: true, sortKey: 'count' },
]
</script>
