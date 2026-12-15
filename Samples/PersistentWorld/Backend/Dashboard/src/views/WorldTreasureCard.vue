<template lang="pug">
MCard(
  title="Treasure"
  :is-loading="!treasureData"
  data-testid="world-treasure"
  )
  //- The v-ifs on treasureData exist only to satisfy the type checker. The is-loading above already ensures it's available here.
  table(
    v-if="treasureData"
    class="tw-w-full"
    )
    tbody(class="tw-divide-y tw-divide-neutral-200 *:*:tw-py-1")
      tr
        td Status
        td(class="tw-text-right")
          MBadge(
            :variant="treasureData.isBuried ? 'success' : 'neutral'"
            data-testid="treasure-status"
            ) {{ treasureData.isBuried ? `Treasure ${treasureData.treasureId} buried` : 'No treasure buried' }}
      template(v-if="treasureData.isBuried")
        tr
          td Tile
          td(
            class="tw-text-right"
            data-testid="treasure-tile"
            ) {{ treasureData.tile ? `${treasureData.tile.x}, ${treasureData.tile.y}` : 'Unknown' }}
        tr
          td Hint
          td(
            class="tw-text-right"
            data-testid="treasure-hint"
            ) {{ treasureData.hintText ?? treasureData.hintLabel }} · {{ treasureData.region }}
        tr
          td Holds
          td(
            class="tw-text-right"
            data-testid="treasure-contents"
            ) {{ contentsText }}
        tr
          td Buried
          td(class="tw-text-right")
            MDateTime(
              v-if="treasureData.buriedAt"
              :instant="DateTime.fromISO(treasureData.buriedAt)"
              )
      tr(v-else)
        td Next Burial
        td(
          class="tw-text-right"
          data-testid="treasure-next"
          )
          MDateTime(
            v-if="treasureData.nextBurialAt"
            :instant="DateTime.fromISO(treasureData.nextBurialAt)"
            )
          span(
            v-else-if="treasureData.numCandidates === 0"
            class="tw-italic tw-text-neutral-500"
            ) Never: the map has no tiles for treasure
          span(
            v-else
            class="tw-italic tw-text-neutral-500"
            ) Not scheduled yet
      tr
        td Interval
        td(
          class="tw-text-right"
          data-testid="treasure-interval"
          )
          template(v-if="intervalOverride")
            | Set for this world: #[MDuration(:duration="intervalOverride" show-as="exactDuration" hide-milliseconds)]
          template(v-else-if="configInterval")
            | From game config: #[MDuration(:duration="configInterval" show-as="exactDuration" hide-milliseconds)]
            template(v-if="configSpread && configSpread.toMillis() > 0")
              | , plus up to #[MDuration(:duration="configSpread" show-as="exactDuration" hide-milliseconds)] at random

  template(
    v-if="treasureData"
    #buttons
    )
    MActionModalButton(
      modal-title="Bury a Treasure Now"
      :action="buryNow"
      trigger-button-label="Bury Now"
      ok-button-label="Bury"
      :trigger-button-disabled-tooltip="treasureData.isBuried ? 'A treasure is already buried.' : undefined"
      permission="api.worlds.edit"
      data-testid="treasure-bury"
      )
      p A treasure is buried on a random tile of the world's map now, whatever the timer says, with its contents drawn from game config.

    MActionModalButton(
      modal-title="Remove the Treasure"
      :action="removeTreasure"
      trigger-button-label="Remove"
      ok-button-label="Remove"
      variant="danger"
      :trigger-button-disabled-tooltip="treasureData.isBuried ? undefined : 'There is no treasure to remove.'"
      permission="api.worlds.edit"
      data-testid="treasure-remove"
      )
      p The treasure nobody has found yet goes, and the timer for the next one starts.

    MActionModalButton(
      modal-title="Set the Treasure Interval"
      :action="setTreasureInterval"
      trigger-button-label="Set Interval"
      ok-button-label="Set"
      :ok-button-disabled-tooltip="intervalInvalidReason"
      permission="api.worlds.edit"
      @show="interval = intervalOverride"
      data-testid="treasure-set-interval"
      )
      p(class="tw-mb-4") This world buries each treasure exactly this long after the last was found or removed, in place of the interval in game config. Mostly for testing. With no treasure waiting, the next one is rescheduled from now.
      MInputDuration(
        label="Interval"
        :model-value="interval"
        @update:model-value="(value) => (interval = value)"
        data-testid="treasure-interval-input"
        )

    MActionModalButton(
      modal-title="Clear the Treasure Interval"
      :action="clearTreasureInterval"
      trigger-button-label="Clear Interval"
      ok-button-label="Clear"
      :trigger-button-disabled-tooltip="intervalOverride ? undefined : 'The world uses the interval in game config.'"
      permission="api.worlds.edit"
      data-testid="treasure-clear-interval"
      )
      p The world goes back to the interval in game config.
</template>

<script lang="ts" setup>
import { DateTime, Duration } from 'luxon'
import { computed, ref } from 'vue'

import { useGameServerApi } from '@metaplay/game-server-api'
import {
  MActionModalButton,
  MBadge,
  MCard,
  MDateTime,
  MDuration,
  MInputDuration,
  useNotifications,
} from '@metaplay/meta-ui-next'
import {
  constructDotnetTimeSpanStringFromLuxon,
  constructExactTimeCompactString,
  parseDotnetTimeSpanToLuxon,
} from '@metaplay/meta-utilities'
import { useSubscription } from '@metaplay/subscriptions'

import type { TreasureView } from '../treasure'
import { getSingleWorldSubscriptionOptions } from '../worlds'

const props = defineProps<{
  /**
   * The world's entity id, such as `World:0123456789`.
   */
  worldId: string
}>()

const gameServerApi = useGameServerApi()
const { showSuccessNotification } = useNotifications()

// The treasure comes with the rest of the world's details, which the page polls. The page shows an error in fetching them.
const { data: worldData, refresh: refreshTreasure } = useSubscription(() =>
  getSingleWorldSubscriptionOptions(props.worldId)
)
const treasureData = computed((): TreasureView | undefined => worldData.value?.treasure)

/**
 * The shortest and the longest interval that the server accepts: a minute and a week
 * (TreasureConfigValidation.MinBurialInterval and MaxBurialInterval).
 */
const minInterval = Duration.fromObject({ minutes: 1 })
const maxInterval = Duration.fromObject({ days: 7 })

/**
 * The interval entered in the form, or undefined while none is.
 */
const interval = ref<Duration | undefined>(undefined)

const intervalInvalidReason = computed((): string | undefined =>
  interval.value === undefined ||
  interval.value.toMillis() < minInterval.toMillis() ||
  interval.value.toMillis() > maxInterval.toMillis()
    ? 'Enter an interval from 1 minute to 7 days.'
    : undefined
)

/**
 * The world's own interval, or undefined when it uses the one in game config.
 */
const intervalOverride = computed((): Duration | undefined =>
  treasureData.value?.intervalOverride ? parseDotnetTimeSpanToLuxon(treasureData.value.intervalOverride) : undefined
)

/**
 * The interval in game config, and the most time that game config adds to it at random.
 */
const configInterval = computed((): Duration | undefined =>
  treasureData.value ? parseDotnetTimeSpanToLuxon(treasureData.value.interval) : undefined
)
const configSpread = computed((): Duration | undefined =>
  treasureData.value ? parseDotnetTimeSpanToLuxon(treasureData.value.spread) : undefined
)

const contentsText = computed(
  (): string =>
    (treasureData.value?.contents ?? []).map((item) => `${item.icon} ${item.name} ×${item.count}`).join(', ') ||
    'Nothing'
)

async function buryNow(): Promise<void> {
  const response = await gameServerApi.post<TreasureView>(`/worlds/${props.worldId}/treasure/bury`, {})
  showSuccessNotification(`Treasure ${response.data.treasureId} buried.`)
  refreshTreasure()
}

async function removeTreasure(): Promise<void> {
  await gameServerApi.post<TreasureView>(`/worlds/${props.worldId}/treasure/remove`, {})
  showSuccessNotification('Treasure removed.')
  refreshTreasure()
}

async function setTreasureInterval(): Promise<void> {
  if (!interval.value) return
  const value = interval.value
  await gameServerApi.post<TreasureView>(`/worlds/${props.worldId}/treasure/interval`, {
    interval: constructDotnetTimeSpanStringFromLuxon(value),
  })
  showSuccessNotification(`Treasure interval set to ${constructExactTimeCompactString(value, true)}.`)
  refreshTreasure()
}

async function clearTreasureInterval(): Promise<void> {
  await gameServerApi.post<TreasureView>(`/worlds/${props.worldId}/treasure/interval`, { interval: null })
  showSuccessNotification('Treasure interval cleared.')
  refreshTreasure()
}
</script>
