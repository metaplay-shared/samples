<template lang="pug">
MActionModalButton(
  modal-title="Create a World"
  :action="createWorld"
  trigger-button-label="Create World"
  ok-button-label="Create"
  :ok-button-disabled-tooltip="okButtonDisabledReason"
  permission="api.worlds.create"
  @show="resetModal"
  data-testid="create-world"
  )
  p(class="tw-mb-4") The new world gets the map layout chosen here, or one picked at random from game config, and the player limit in game config.
  MInputText(
    label="Name"
    :model-value="name"
    placeholder="Generated from the name parts in game config"
    :variant="nameTooLong ? 'danger' : 'primary'"
    :hint-message="nameTooLong ? `At most ${maxNameLength} characters.` : 'Optional. Leave empty for a generated name.'"
    @update:model-value="(value) => (name = value)"
    data-testid="create-world-name"
    )
  MInputSingleSelectDropdown(
    label="Map Layout"
    :model-value="layoutId"
    :options="layoutOptions"
    hint-message="Random picks one of the layouts in game config."
    class="tw-mt-4"
    @update:model-value="(value) => (layoutId = value)"
    data-testid="create-world-layout"
    )
</template>

<script lang="ts" setup>
import { computed, ref } from 'vue'

import { useGameServerApi } from '@metaplay/game-server-api'
import { MActionModalButton, MInputSingleSelectDropdown, MInputText, useNotifications } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import { type CreateWorldResponse, getCreateWorldRulesSubscriptionOptions } from '../worlds'

const emit = defineEmits<{
  /** A world was created. */
  created: [response: CreateWorldResponse]
}>()

const gameServerApi = useGameServerApi()
const { showSuccessNotification } = useNotifications()

/**
 * The server's rules for a new world: the longest name allowed, and the map layouts in game config.
 * The server checks the name again when the world is created, after trimming the whitespace at either end.
 */
const { data: rulesData } = useSubscription(getCreateWorldRulesSubscriptionOptions())

/**
 * The longest name a world can have, once the server's rules have arrived.
 */
const maxNameLength = computed((): number | undefined => rulesData.value?.maxNameLength)

/**
 * The name typed in, or empty for a generated name.
 */
const name = ref('')

/**
 * The value of the layout option that has the server pick a layout at random, which is the default.
 */
const randomLayout = ''

/**
 * The id of the map layout chosen, or `randomLayout`.
 */
const layoutId = ref(randomLayout)

/**
 * The layout options: Random first, then every layout in game config, in the config's order, once the server's rules have
 * arrived.
 */
const layoutOptions = computed((): Array<{ label: string; value: string }> => [
  { label: 'Random', value: randomLayout },
  ...(rulesData.value?.layoutIds ?? []).map((id) => ({ label: id, value: id })),
])

const nameTooLong = computed(
  (): boolean => maxNameLength.value !== undefined && name.value.trim().length > maxNameLength.value
)

const okButtonDisabledReason = computed((): string | undefined =>
  nameTooLong.value ? `The name can be at most ${maxNameLength.value} characters.` : undefined
)

function resetModal(): void {
  name.value = ''
  layoutId.value = randomLayout
}

async function createWorld(): Promise<void> {
  const response = await gameServerApi.post<CreateWorldResponse>('/worlds', {
    name: name.value.trim() || null,
    layoutId: layoutId.value || null,
  })
  showSuccessNotification(`World '${response.data.name}' created, with the ${response.data.layoutId} layout.`)
  emit('created', response.data)
}
</script>
