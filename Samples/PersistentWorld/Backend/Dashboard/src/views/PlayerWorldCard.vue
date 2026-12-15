<template lang="pug">
//- Says which world the player is in: the world that has the player's belongings in custody (PlayerModel.Custody), by its name
//- and id, as a link to its page, and that the belongings are stored there.
//- The other cards show the belongings from the player's copy of them (PlayerModel.Custody.BelongingsMirror) while a world has them,
//- and that copy is as of the world's last save that changed them, so the card says when that was.
//- The name is the one the world had when the player joined it.
//- While a world has the belongings, the card offers Release, which gives the player back their copy of the belongings
//- (PlayerModel.Custody.BelongingsMirror). It is for when that world no longer exists and so can never give them back itself;
//- the server refuses it while the world exists.
MCard(
  title="World"
  :is-loading="!playerData"
  :error="playerError"
  data-testid="player-world"
  )
  template(v-if="custodianWorld")
    p(class="tw-mb-2") The player is in #[MTextButton(:to="`/worlds/${custodianWorld.worldId}`" data-testid="player-world-link") {{ custodianWorld.name }} ({{ custodianWorld.worldId }})].
    p(data-testid="player-world-storage") The player's belongings are stored in that world until the player leaves it or the session ends. Until then, the belongings shown here lag slightly behind the world state. Last updated #[span(data-testid="player-world-as-of") #[MDateTime(:instant="DateTime.fromISO(custodianWorld.asOf)")]].
  p(
    v-else
    class="tw-text-neutral-500"
    data-testid="player-world-none"
    ) The player is not in a world.
  template(
    v-if="custodianWorld"
    #buttons
    )
    MActionModalButton(
      modal-title="Release the Belongings from Custody"
      :action="releaseFromCustody"
      trigger-button-label="Release"
      ok-button-label="Release"
      variant="danger"
      permission="api.players.release_custody"
      data-testid="player-world-release"
      )
      p(class="tw-mb-2") The player gets back what this copy shows, as of the last save of {{ custodianWorld.worldId }}, for when that world no longer exists and so can never give it back itself.
      p(class="tw-mb-2") It is refused while the world exists: a world gives the belongings back as the player leaves it or as it starts, and one that can't start keeps them until it is fixed.
      p This is for abnormal situations only: worlds aren't normally removed.
</template>

<script lang="ts" setup>
import { DateTime } from 'luxon'
import { computed } from 'vue'

import { getSinglePlayerSubscriptionOptions } from '@metaplay/core'
import { useGameServerApi } from '@metaplay/game-server-api'
import { MActionModalButton, MCard, MDateTime, MTextButton, useNotifications } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import { type PlayerModelJson, tryGetCustodianWorld } from '../player'

const props = defineProps<{
  /**
   * The player's entity id, such as `Player:0123456789`.
   */
  playerId: string
}>()

const {
  data: playerData,
  error: playerError,
  refresh: refreshPlayer,
} = useSubscription(() => getSinglePlayerSubscriptionOptions(props.playerId))

const gameServerApi = useGameServerApi()
const { showSuccessNotification } = useNotifications()

/**
 * The player's model, typed as PlayerModelJson from the untyped subscription payload.
 */
const model = computed<PlayerModelJson | undefined>(() => playerData.value?.model)

/**
 * The world that has the player's belongings in custody, with its name and the time that the player's copy of the belongings is
 * as of, or undefined while the belongings are at home or before the player's details have loaded.
 */
const custodianWorld = computed((): { worldId: string; name: string; asOf: string } | undefined => {
  if (!model.value) return undefined
  const worldId = tryGetCustodianWorld(model.value)
  if (!worldId) return undefined
  return { worldId, name: model.value.custody.worldName ?? worldId, asOf: model.value.custody.mirrorAsOf }
})

/**
 * What a release gave back (Backend/Server/AdminApi/Controllers/PlayerCustodyController.cs).
 */
interface ReleaseResult {
  worldId: string
  released: string
}

/**
 * Gives the player back what their copy of the belongings in custody shows, for when the custodian world no longer exists.
 * The server refuses the release otherwise, for example while that world still exists, and the modal shows its reason.
 */
async function releaseFromCustody(): Promise<void> {
  const response = await gameServerApi.post<ReleaseResult>(`/players/${props.playerId}/custody/release`, {})
  showSuccessNotification(`Gave back what ${response.data.worldId} had in custody.`)
  refreshPlayer()
}
</script>
