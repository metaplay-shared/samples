<template lang="pug">
MActionModalButton(
  modal-title="Rename the World"
  :action="renameWorld"
  trigger-button-label="Rename"
  ok-button-label="Rename"
  :ok-button-disabled-tooltip="okButtonDisabledReason"
  permission="api.worlds.edit"
  @show="resetModal"
  data-testid="rename-world"
  )
  h6(class="tw-mb-1 tw-font-semibold") Current Name
  p(
    class="tw-mb-4"
    data-testid="rename-world-current"
    ) {{ currentName }}
  MInputText(
    label="New Name"
    :model-value="name"
    :variant="nameInputVariant"
    :hint-message="nameHintMessage"
    @update:model-value="(value) => (name = value)"
    data-testid="rename-world-name"
    )
</template>

<script lang="ts" setup>
import { computed, ref, watch } from 'vue'

import { makeActionDebouncer, makeAxiosActionHandler, useGameServerApi } from '@metaplay/game-server-api'
import { MActionModalButton, MInputText, type MInputTextVariant, useNotifications } from '@metaplay/meta-ui-next'

import type { RenameWorldResponse, ValidateWorldNameResponse } from '../worlds'

const props = defineProps<{
  /**
   * The world's entity id, such as `World:0123456789`.
   */
  worldId: string
  /**
   * The world's name, as the page last read it.
   */
  currentName: string
}>()

const emit = defineEmits<{
  /** The world was renamed. */
  renamed: [response: RenameWorldResponse]
}>()

const gameServerApi = useGameServerApi()
const { showSuccessNotification } = useNotifications()

/**
 * The new name, as typed in.
 */
const name = ref('')

/**
 * The new name as the server takes it: without the whitespace at either end.
 */
const trimmedName = computed((): string => name.value.trim())

/**
 * The server's last check of a new name: the name it checked, and its answer.
 * The answer is undefined if checking the name failed.
 */
const lastCheck = ref<{ name: string; answer?: ValidateWorldNameResponse }>()

/**
 * Where the check of the new name stands:
 * - 'empty': no name is typed in.
 * - 'no-change': the world already has the name.
 * - 'checking': the server hasn't answered for the name yet.
 * - 'valid' and 'invalid': the server's answer.
 * - 'error': checking the name failed.
 */
type ValidationState = 'empty' | 'no-change' | 'checking' | 'valid' | 'invalid' | 'error'

const validationState = computed((): ValidationState => {
  if (trimmedName.value === '') return 'empty'
  if (trimmedName.value === props.currentName) return 'no-change'
  if (lastCheck.value?.name !== trimmedName.value) return 'checking'
  if (!lastCheck.value.answer) return 'error'
  return lastCheck.value.answer.nameWasValid ? 'valid' : 'invalid'
})

/**
 * The name that the latest check asked the server about.
 * The debouncer passes on only the answer to its latest request, so this is the name that an answer is for.
 */
let checkedName = ''

/**
 * Checks the name on the server, at most one request at a time, once the operator has stopped typing for half a second.
 */
const nameCheck = makeActionDebouncer(
  makeAxiosActionHandler<{ name: string }, ValidateWorldNameResponse>(),
  (response) => {
    lastCheck.value = { name: checkedName, answer: response.data }
  },
  () => {
    lastCheck.value = { name: checkedName }
  },
  500
)

watch(trimmedName, (newName) => {
  // An empty name and the world's own name aren't checked, because the OK button stays disabled for them anyway.
  if (newName === '' || newName === props.currentName) {
    nameCheck.cancel()
    return
  }
  checkedName = newName
  nameCheck.requestAction({ url: `/worlds/${props.worldId}/validateName`, method: 'post', data: { name: newName } })
})

const nameInputVariant = computed((): MInputTextVariant => {
  const variants: Record<ValidationState, MInputTextVariant> = {
    empty: 'primary',
    'no-change': 'primary',
    checking: 'loading',
    valid: 'success',
    invalid: 'danger',
    error: 'danger',
  }
  return variants[validationState.value]
})

const nameHintMessage = computed((): string => {
  if (validationState.value === 'invalid') return lastCheck.value?.answer?.reason ?? 'The name is not valid.'
  if (validationState.value === 'error') return 'Checking whether the name is valid failed.'
  return 'The players in the world see the new name at once, with no message about it.'
})

const okButtonDisabledReason = computed((): string | undefined => {
  const reasons: Record<ValidationState, string | undefined> = {
    empty: 'Type the new name.',
    'no-change': 'The world already has this name.',
    checking: 'Checking the name...',
    valid: undefined,
    invalid: nameHintMessage.value,
    error: nameHintMessage.value,
  }
  return reasons[validationState.value]
})

/**
 * Starts the form from the current name, so that a small change is quick to make.
 */
function resetModal(): void {
  name.value = props.currentName
}

async function renameWorld(): Promise<void> {
  const response = await gameServerApi.post<RenameWorldResponse>(`/worlds/${props.worldId}/name`, {
    name: trimmedName.value,
  })
  showSuccessNotification(`World '${response.data.oldName}' is now '${response.data.name}'.`)
  emit('renamed', response.data)
}
</script>
