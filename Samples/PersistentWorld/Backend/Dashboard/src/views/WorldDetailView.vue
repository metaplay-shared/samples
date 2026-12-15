<template lang="pug">
MViewContainer(
  permission="api.worlds.view"
  :is-loading="!worldData"
  :error="worldError"
  )
  //- The v-if on worldData exists only to satisfy the type checker. The is-loading above already ensures it's available here.
  template(
    v-if="worldData"
    #overview
    )
    MPageOverviewCard(
      :title="worldData.name"
      :id="worldId"
      subtitle="One persistent world."
      data-testid="world-overview-card"
      )
      table(class="tw-w-full")
        tbody(class="tw-divide-y tw-divide-neutral-200 *:*:tw-py-1")
          tr
            td Players Online
            td(
              class="tw-text-right"
              data-testid="world-players"
              ) {{ worldData.characters.length }} / {{ worldData.playerLimit }}
          tr
            td Player Limit
            td(class="tw-text-right") {{ worldData.playerLimitOverride ? 'Set for this world (development)' : 'From game config' }}
          tr
            td Vacant Allotments
            td(
              class="tw-text-right"
              data-testid="world-vacant"
              ) {{ numVacantAllotments }} / {{ worldData.allotments.length }}
          tr
            td Map Layout
            td(
              class="tw-text-right"
              data-testid="world-layout"
              ) {{ worldData.layoutId }}
          tr
            td Created
            td(class="tw-text-right")
              MDateTime(:instant="DateTime.fromISO(worldData.createdAt)")
          tr
            td Last Saved
            td(class="tw-text-right")
              MDateTime(:instant="DateTime.fromISO(worldData.lastSavedAt)")

      template(#buttons)
        //- The world saves the new name before the request returns, so the page shows it as soon as it refreshes.
        RenameWorldButton(
          :world-id="worldId"
          :current-name="worldData.name"
          @renamed="refreshWorld()"
          )

  template(
    v-if="worldData"
    #default
    )
    //- The map is wide, so it takes the page's full width, above the cards.
    div(class="tw-mb-4")
      WorldMapCard(:world-id="worldId")

    MTwoColumnLayout
      WorldTreasureCard(:world-id="worldId")

      //- The world's recent chat, which customer support reads when they handle a player's report.
      WorldChatCard(:world-id="worldId")

      MListCard(
        title="Players Present"
        :item-list="worldData.characters"
        :get-item-key="getPlayerKey"
        :get-search-fields="getPlayerSearchFields"
        :filters="playerFilters"
        :sort-options="playerSortOptions"
        empty-list-message="Nobody is in this world."
        no-results-message="No players match the search and filters."
        data-testid="world-players-present"
        )
        template(#default="{ entries }")
          MItemList(:entries="entries")
            template(#item="{ item: player }")
              MListItem(:data-testid="`world-player-${player.playerId}`")
                span {{ player.name }}
                template(#badge)
                  MBadge(
                    v-if="player.isAway"
                    data-testid="world-player-away"
                    ) Away
                template(#top-right) {{ player.playerId }}
                template(#bottom-right)
                  MTextButton(:to="`/players/${player.playerId}`") View player

      MListCard(
        title="Allotments"
        :item-list="worldData.allotments"
        :get-item-key="getAllotmentKey"
        :get-search-fields="getAllotmentSearchFields"
        :filters="allotmentFilters"
        :sort-options="allotmentSortOptions"
        empty-list-message="This world's map has no allotments."
        no-results-message="No allotments match the search and filters."
        data-testid="world-allotments"
        )
        template(#default="{ entries }")
          MItemList(:entries="entries")
            template(#item="{ item: allotment }")
              MListItem(:data-testid="`world-allotment-${allotment.label}`")
                span Allotment {{ allotment.label }}
                template(#top-right)
                  span(
                    v-if="allotment.ownerId"
                    data-testid="world-allotment-owner"
                    ) {{ allotment.ownerName || allotment.ownerId }}
                  span(
                    v-else
                    class="tw-italic tw-text-neutral-500"
                    data-testid="world-allotment-owner"
                    ) Vacant
                template(#bottom-left) {{ allotment.numTiles }} tiles
                template(#bottom-right)
                  div(class="tw-flex tw-flex-col tw-items-end tw-gap-0.5")
                    span(data-testid="world-allotment-crops") {{ allotment.numCrops === 1 ? '1 crop' : `${allotment.numCrops} crops` }}
                    MTextButton(
                      v-if="allotment.ownerId"
                      :to="`/players/${allotment.ownerId}`"
                      ) View owner

      AuditLogCard(
        target-type="World"
        :target-id="auditLogTargetId"
        )

    MRawDataCard(:sources="[{ data: worldData, label: 'worldData' }]")
</template>

<script lang="ts" setup>
import { DateTime } from 'luxon'
import { computed } from 'vue'

import { AuditLogCard } from '@metaplay/core'
import {
  MBadge,
  MDateTime,
  MItemList,
  MListCard,
  MListItem,
  MPageOverviewCard,
  MRawDataCard,
  MTextButton,
  MTwoColumnLayout,
  MViewContainer,
  makeListCardBuilder,
} from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import type { MapCharacter } from '../map'
import { type WorldAllotmentItem, getSingleWorldSubscriptionOptions } from '../worlds'
import RenameWorldButton from './RenameWorldButton.vue'
import WorldChatCard from './WorldChatCard.vue'
import WorldMapCard from './WorldMapCard.vue'
import WorldTreasureCard from './WorldTreasureCard.vue'

const props = defineProps<{
  /**
   * The world's entity id, such as `World:0123456789`.
   */
  worldId: string
}>()

const {
  data: worldData,
  error: worldError,
  refresh: refreshWorld,
} = useSubscription(() => getSingleWorldSubscriptionOptions(props.worldId))

/**
 * The Players Present card lists the characters in the world, by name.
 */
const playerListBuilder = makeListCardBuilder<MapCharacter>()
const getPlayerKey = playerListBuilder.keyGetter((player) => player.playerId)
const getPlayerSearchFields = playerListBuilder.searchFieldsGetter((player) => [player.name, player.playerId])
const playerFilters = {
  presence: playerListBuilder.filters.customOptions('Presence', {
    here: { label: 'Here', filterFn: (player) => !player.isAway },
    away: { label: 'Away', filterFn: (player) => player.isAway },
  }),
}
const playerSortOptions = {
  name: playerListBuilder.sort('Name', 'A-Z', 'Z-A', (player) => player.name),
}

const numVacantAllotments = computed(
  (): number | undefined => worldData.value?.allotments.filter((allotment) => allotment.ownerId === null).length
)

/**
 * The Allotments card lists every allotment of the world's layout, by label.
 * The search finds an allotment by its label, or by its owner's name or player id.
 */
const allotmentListBuilder = makeListCardBuilder<WorldAllotmentItem>()
const getAllotmentKey = allotmentListBuilder.keyGetter((allotment) => allotment.label)
const getAllotmentSearchFields = allotmentListBuilder.searchFieldsGetter((allotment) => [
  allotment.label,
  allotment.ownerName,
  allotment.ownerId,
])
const allotmentFilters = {
  ownership: allotmentListBuilder.filters.customOptions('Ownership', {
    owned: { label: 'Owned', filterFn: (allotment) => allotment.ownerId !== null },
    vacant: { label: 'Vacant', filterFn: (allotment) => allotment.ownerId === null },
  }),
}
const allotmentSortOptions = {
  // Pads the label with zeros, so that numbered labels sort by number: 2 before 10.
  label: allotmentListBuilder.sort('Label', 'A-Z', 'Z-A', (allotment) => allotment.label.padStart(16, '0')),
  owner: allotmentListBuilder.sort(
    'Owner',
    'A-Z',
    'Z-A',
    (allotment) => allotment.ownerName ?? allotment.ownerId ?? ''
  ),
  crops: allotmentListBuilder.sort('Crops', 'Fewest first', 'Most first', (allotment) => allotment.numCrops),
  size: allotmentListBuilder.sort('Size', 'Smallest first', 'Largest first', (allotment) => allotment.numTiles),
}

/**
 * The audit log names a world by the value part of its id, without the kind.
 */
const auditLogTargetId = computed((): string => props.worldId.split(':')[1] ?? props.worldId)
</script>
