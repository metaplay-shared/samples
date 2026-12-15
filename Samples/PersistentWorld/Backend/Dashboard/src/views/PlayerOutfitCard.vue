<template lang="pug">
//- Shows what the player wears: a row for each clothing slot of the game config, in the config's order, from head to feet, with the
//- garment worn there, or "Nothing" where the slot is empty.
//- While a world has the player's belongings in custody, the outfit is the one in the player's copy of them
//- (PlayerModel.Custody.BelongingsMirror), which is as of the world's last save; otherwise it is the one at home
//- (PlayerModel.Belongings).
MCard(
  title="Outfit"
  :is-loading="!rows"
  :error="playerError ?? gameDataError"
  no-body-padding
  data-testid="player-outfit"
  )
  MList(striped)
    MListItem(
      v-for="row in rows"
      :key="row.slotId"
      condensed
      :data-testid="`player-outfit-slot-${row.slotId}`"
      ) {{ row.slotName }}
      template(#top-right)
        span(
          v-if="row.worn"
          data-testid="player-outfit-worn"
          ) {{ row.worn }}
        span(
          v-else
          class="tw-italic tw-text-neutral-400"
          data-testid="player-outfit-worn"
          ) Nothing
</template>

<script lang="ts" setup>
import { computed } from 'vue'

import { getGameDataByLibrarySubscriptionOptions, getSinglePlayerSubscriptionOptions } from '@metaplay/core'
import { MCard, MList, MListItem } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import { type ClothingSlotInfoJson, type PlayerModelJson, describeItem, tryGetCustodianWorld } from '../player'

const props = defineProps<{
  /**
   * The player's entity id, such as `Player:0123456789`.
   */
  playerId: string
}>()

/**
 * One clothing slot, with the garment worn there.
 */
interface OutfitRow {
  slotId: string
  slotName: string
  /** The garment's icon and name, or undefined when nothing is worn in the slot. */
  worn: string | undefined
}

const { data: playerData, error: playerError } = useSubscription(() =>
  getSinglePlayerSubscriptionOptions(props.playerId)
)

const { data: gameData, error: gameDataError } = useSubscription(() =>
  getGameDataByLibrarySubscriptionOptions(['Items', 'ClothingSlots'])
)

/**
 * The player's model, typed as PlayerModelJson from the untyped subscription payload.
 */
const model = computed<PlayerModelJson | undefined>(() => playerData.value?.model)

/**
 * A row for each clothing slot of the game config, or undefined until both the player's details and the config have loaded.
 */
const rows = computed((): OutfitRow[] | undefined => {
  const config = gameData.value?.gameConfig
  const slots = config?.ClothingSlots as Record<string, ClothingSlotInfoJson> | undefined
  if (!model.value || !config || !slots) return undefined
  const outfit = tryGetCustodianWorld(model.value)
    ? model.value.custody.belongingsMirror?.outfit
    : model.value.belongings.outfit
  return Object.entries(slots).map(([slotId, slot]) => {
    const itemId = outfit?.worn[slotId]
    const item = itemId ? describeItem(config.Items, itemId) : undefined
    return { slotId, slotName: slot.displayName, worn: item ? `${item.icon} ${item.displayName}`.trim() : undefined }
  })
})
</script>
