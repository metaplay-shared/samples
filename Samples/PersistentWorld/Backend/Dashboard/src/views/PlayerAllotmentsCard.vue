<template lang="pug">
//- Lists the allotments that the player owns, from the player's own record of them (the allotments in their belongings).
//- Each row is an allotment's label and world, with a link to the world's page, which shows the world's own record of the
//- owner.
//- The record is at home (PlayerModel.Belongings) while the player is in no world. While a world has the player's belongings in
//- custody, it is in the player's copy of them (PlayerModel.Custody.BelongingsMirror), which is as of the world's last save, and
//- the one at home is empty, because allotments are bought and sold only in a world. The card lists both together, each
//- allotment once.
MListCard(
  title="Allotments"
  :item-list="rows"
  :get-item-key="getRowKey"
  :get-search-fields="getRowSearchFields"
  :error="playerError"
  data-testid="player-allotments"
  )
  template(#empty-list)
    span(data-testid="player-allotments-none") This player owns no allotments.
  template(#default="{ entries }")
    MItemList(:entries="entries")
      template(#item="{ item: row }")
        MListItem(data-testid="player-allotment")
          span Allotment {{ row.allotment }}
          template(#top-right) {{ row.worldId }}
          template(#bottom-right)
            MTextButton(:to="`/worlds/${row.worldId}`") View world
</template>

<script lang="ts" setup>
import { computed } from 'vue'

import { getSinglePlayerSubscriptionOptions } from '@metaplay/core'
import { MItemList, MListCard, MListItem, MTextButton, makeListCardBuilder } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import type { OwnedAllotmentJson, PlayerModelJson } from '../player'

const props = defineProps<{
  /**
   * The player's entity id, such as `Player:0123456789`.
   */
  playerId: string
}>()

const { data: playerData, error: playerError } = useSubscription(() =>
  getSinglePlayerSubscriptionOptions(props.playerId)
)

/**
 * The player's model, typed as PlayerModelJson from the untyped subscription payload.
 */
const model = computed<PlayerModelJson | undefined>(() => playerData.value?.model)

const listCardBuilder = makeListCardBuilder<OwnedAllotmentJson>()
const getRowKey = listCardBuilder.keyGetter((row) => `${row.worldId}/${row.allotment}`)
const getRowSearchFields = listCardBuilder.searchFieldsGetter((row) => [row.allotment, row.worldId])

/**
 * The allotments at home and in the world's custody, each once, or undefined until the player's details have loaded.
 */
const rows = computed((): OwnedAllotmentJson[] | undefined => {
  if (!model.value) return undefined
  const all = [...model.value.belongings.allotments, ...(model.value.custody.belongingsMirror?.allotments ?? [])]
  const byKey = new Map(all.map((owned) => [getRowKey(owned), owned]))
  return [...byKey.values()]
})
</script>
