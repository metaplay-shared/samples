<template lang="pug">
MViewContainer(
  permission="api.worlds.view"
  :is-loading="!worldsData"
  :error="worldsError"
  )
  template(#overview)
    MPageOverviewCard(
      title="Worlds"
      subtitle="Every world, most vacant allotments first. The counts are as of each world's last save, a few seconds behind."
      data-testid="worlds-overview-card"
      )
      template(#buttons)
        CreateWorldButton(@created="refreshWorlds")

  MSingleColumnLayout
    MListCard(
      title="All Worlds"
      :item-list="worldsData"
      :get-item-key="getWorldKey"
      :get-search-fields="getWorldSearchFields"
      :sort-options="worldSortOptions"
      empty-list-message="No worlds yet."
      no-results-message="No worlds match the search and filters."
      height="tall"
      data-testid="worlds-list-card"
      )
      template(#default="{ entries }")
        MItemList(:entries="entries")
          template(#item="{ item: world }")
            MListItem(:data-testid="`world-${world.worldId}`")
              span(data-testid="world-name") {{ world.name }}
              template(#top-right) {{ world.worldId }}
              template(#bottom-left) Layout: {{ world.layoutId }}
              template(#bottom-right)
                div(class="tw-flex tw-flex-col tw-items-end tw-gap-0.5")
                  span(data-testid="world-players") {{ world.playersOnline }} / {{ world.playerLimit }} players
                  span(data-testid="world-vacant") {{ world.vacantAllotments }} / {{ world.allotmentCount }} allotments vacant
                  span Updated #[MDateTime(:instant="DateTime.fromISO(world.lastUpdatedAt)")]
                  MTextButton(
                    :to="`/worlds/${world.worldId}`"
                    data-testid="world-view"
                    ) View world

  MRawDataCard(:sources="[{ data: worldsData, label: 'worldsData' }]")
</template>

<script lang="ts" setup>
import { DateTime } from 'luxon'

import {
  MDateTime,
  MItemList,
  MListCard,
  MListItem,
  MPageOverviewCard,
  MRawDataCard,
  MSingleColumnLayout,
  MTextButton,
  MViewContainer,
  makeListCardBuilder,
} from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import { type WorldListItem, getAllWorldsSubscriptionOptions } from '../worlds'
import CreateWorldButton from './CreateWorldButton.vue'

const {
  data: worldsData,
  error: worldsError,
  refresh: refreshWorlds,
} = useSubscription(getAllWorldsSubscriptionOptions())

const listCardBuilder = makeListCardBuilder<WorldListItem>()

const getWorldKey = listCardBuilder.keyGetter((world) => world.worldId)

const getWorldSearchFields = listCardBuilder.searchFieldsGetter((world) => [world.name, world.worldId, world.layoutId])

/**
 * The first option is the card's default sort, which is the order that the server lists the worlds in: the most vacant allotments
 * first.
 */
const worldSortOptions = {
  vacant: listCardBuilder.sort(
    'Vacant Allotments',
    'Fewest first',
    'Most first',
    (world) => world.vacantAllotments,
    true
  ),
  name: listCardBuilder.sort('Name', 'A-Z', 'Z-A', (world) => world.name),
  players: listCardBuilder.sort('Players Online', 'Fewest first', 'Most first', (world) => world.playersOnline, true),
}
</script>
