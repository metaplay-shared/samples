<template lang="pug">
MCard(
  title="Chat"
  :badge="chatData?.messages.length"
  :is-loading="!chatData"
  data-testid="world-chat"
  )
  //- The v-if on chatData exists only to satisfy the type checker. The is-loading above already ensures it's available here.
  template(v-if="chatData")
    p(
      class="tw-mb-3 tw-text-xs tw-text-neutral-500"
      data-testid="world-chat-note"
      ) Only the last {{ chatData.recentMessages }} messages, which is what the world keeps. Chat isn't saved, so none from before the world last started.

    p(
      v-if="chatData.messages.length === 0"
      class="tw-italic tw-text-neutral-500"
      data-testid="world-chat-empty"
      ) No messages since the world started.
    //- The messages, oldest first and newest at the bottom, as in the game.
    //- The list scrolls inside the card, and follows new messages while it is scrolled to the bottom.
    ol(
      v-else
      ref="scroller"
      class="tw-max-h-96 tw-divide-y tw-divide-neutral-100 tw-overflow-y-auto tw-text-sm"
      aria-label="Messages, oldest first"
      @scroll="onScroll"
      data-testid="world-chat-messages"
      )
      li(
        v-for="message in chatData.messages"
        :key="message.id"
        class="tw-break-words tw-py-1"
        :data-message-id="message.id"
        :data-system="message.isSystemLine ? 'true' : undefined"
        data-testid="world-chat-message"
        )
        MTooltip(
          :content="fullTime(message.sentAt)"
          no-underline
          class="tw-mr-2 tw-text-xs tw-tabular-nums tw-text-neutral-500"
          data-testid="world-chat-time"
          ) {{ shortTime(message.sentAt) }}
        //- A line that the world adds itself, such as who found a treasure, has no sender.
        span(
          v-if="message.isSystemLine"
          class="tw-italic tw-text-neutral-500"
          data-testid="world-chat-text"
          ) {{ message.text }}
        template(v-else)
          MTextButton(
            :to="`/players/${message.senderId}`"
            data-testid="world-chat-sender"
            ) {{ message.senderName || message.senderId }}
          span(
            class="tw-ml-1.5"
            data-testid="world-chat-text"
            ) {{ message.text }}
</template>

<script lang="ts" setup>
import { DateTime } from 'luxon'
import { computed, useTemplateRef, watch } from 'vue'

import { MCard, MTextButton, MTooltip } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import type { WorldChat } from '../chat'
import { getSingleWorldSubscriptionOptions } from '../worlds'

const props = defineProps<{
  /**
   * The world's entity id, such as `World:0123456789`.
   */
  worldId: string
}>()

// The chat comes with the rest of the world's details, which the page polls. The page shows an error in fetching them.
const { data: worldData } = useSubscription(() => getSingleWorldSubscriptionOptions(props.worldId))
const chatData = computed((): WorldChat | undefined => worldData.value?.chat)

/**
 * The list of messages, which scrolls inside the card.
 */
const scroller = useTemplateRef<HTMLElement>('scroller')

/**
 * Whether the list follows new messages, which it does while it is scrolled to the bottom, as it is at first.
 * Scrolling up to read back stops it.
 */
let followNewest = true

function onScroll(): void {
  const element = scroller.value
  if (!element) return
  followNewest = element.scrollHeight - element.scrollTop - element.clientHeight < 24
}

// After each refresh has been drawn, scroll to the newest message if the list is following new messages.
watch(
  () => chatData.value?.messages,
  () => {
    const element = scroller.value
    if (element && followNewest) element.scrollTop = element.scrollHeight
  },
  { flush: 'post' }
)

/**
 * Formats the time of day a message was sent, in the browser's time zone.
 */
function shortTime(sentAt: string): string {
  return DateTime.fromISO(sentAt).toFormat('HH:mm:ss')
}

/**
 * Formats the full date and time a message was sent, in the browser's time zone and in UTC.
 */
function fullTime(sentAt: string): string {
  const instant = DateTime.fromISO(sentAt)
  return `${instant.toFormat('yyyy-MM-dd HH:mm:ss ZZ')}\nUTC: ${instant.toUTC().toFormat('yyyy-MM-dd HH:mm:ss')}`
}
</script>
