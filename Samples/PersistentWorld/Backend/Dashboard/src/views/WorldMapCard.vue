<template lang="pug">
MCard(
  title="Map"
  :subtitle="layoutData ? `Layout ${layoutData.id}.` : ''"
  :is-loading="!(layoutData && worldData) && !mapError"
  :error="mapError"
  data-testid="world-map-card"
  )
  template(#header-right)
    div(class="tw-flex tw-items-center tw-gap-1")
      MInputCheckbox(
        v-if="layoutData"
        :model-value="showCandidates"
        description="Where Treasure Can Be Buried"
        size="small"
        class="tw-mr-3"
        @update:model-value="(value) => (showCandidates = value)"
        data-testid="world-map-card-show-candidates"
        )
      MButton(
        size="small"
        variant="neutral"
        :disabled-tooltip="zoomIndex === 0 ? 'Already at the smallest size.' : undefined"
        @click="zoomIndex = Math.max(0, zoomIndex - 1)"
        data-testid="world-map-card-zoom-out"
        ) −
      span(class="tw-w-12 tw-text-center tw-text-xs tw-text-neutral-500") {{ tileSize }} px
      MButton(
        size="small"
        variant="neutral"
        :disabled-tooltip="zoomIndex === tileSizes.length - 1 ? 'Already at the largest size.' : undefined"
        @click="zoomIndex = Math.min(tileSizes.length - 1, zoomIndex + 1)"
        data-testid="world-map-card-zoom-in"
        ) +

  template(v-if="layoutData && worldData")
    //- The legend: what each colour and mark means.
    ul(
      class="tw-mb-3 tw-flex tw-flex-wrap tw-gap-x-4 tw-gap-y-1 tw-text-xs tw-text-neutral-700"
      data-testid="world-map-card-legend"
      )
      li(
        v-for="entry in legend"
        :key="entry.key"
        class="tw-flex tw-items-center tw-gap-1.5"
        :data-testid="`world-map-card-legend-${entry.key}`"
        )
        svg(
          width="14"
          height="14"
          viewBox="0 0 14 14"
          aria-hidden="true"
          class="tw-shrink-0"
          )
          rect(
            x="0.5"
            y="0.5"
            width="13"
            height="13"
            :fill="entry.color ?? colors.Grass"
            stroke="#00000033"
            )
          template(v-if="entry.mark")
            rect(
              v-if="entry.mark === 'stack'"
              x="6.5"
              y="1.5"
              width="6"
              height="6"
              :fill="markColors.stack"
              stroke="#44330a"
              )
            circle(
              v-else-if="entry.mark === 'character' || entry.mark === 'away'"
              cx="7"
              cy="7"
              r="4.5"
              :fill="entry.mark === 'away' ? markColors.away : markColors.character"
              stroke="#ffffff"
              stroke-width="1.5"
              )
            circle(
              v-else-if="entry.mark === 'crop' || entry.mark === 'ripe'"
              cx="4"
              cy="10"
              r="2.8"
              :fill="entry.mark === 'ripe' ? markColors.ripe : markColors.crop"
              stroke="#ffffff"
              )
            path(
              v-else-if="entry.mark === 'treasure'"
              d="M3 3 L11 11 M11 3 L3 11"
              :stroke="markColors.treasure"
              stroke-width="2.5"
              )
            rect(
              v-else-if="entry.mark === 'candidate'"
              x="3"
              y="3"
              width="8"
              height="8"
              fill="none"
              :stroke="markColors.candidate"
              stroke-width="1.5"
              )
        span {{ entry.label }}

    div(class="tw-flex tw-flex-col tw-gap-4 lg:tw-flex-row")
      //- The map scrolls inside its box when it is zoomed in past the card's width.
      div(
        class="tw-min-w-0 tw-max-w-full tw-flex-none tw-overflow-auto tw-rounded tw-border tw-border-neutral-200 lg:tw-max-w-[calc(100%-18rem)]"
        )
        canvas(
          ref="canvasRef"
          class="tw-block tw-cursor-pointer"
          :style="{ width: `${layoutData.width * tileSize}px`, height: `${layoutData.height * tileSize}px` }"
          role="img"
          :aria-label="`Map of the world, ${layoutData.width} by ${layoutData.height} tiles`"
          @click="onCanvasClick"
          :data-tile-size="tileSize"
          :data-width="layoutData.width"
          :data-height="layoutData.height"
          :data-selected="selected ? `${selected.x},${selected.y}` : ''"
          data-testid="world-map-card-canvas"
          )

      //- The details of the selected tile.
      div(
        class="tw-min-w-[16rem] tw-flex-1 tw-text-sm"
        data-testid="world-map-card-tile"
        )
        div(
          v-if="!selectedInfo"
          class="tw-italic tw-text-neutral-500"
          ) Click a tile to see what is on it.
        template(v-else)
          div(class="tw-mb-2 tw-flex tw-items-baseline tw-justify-between tw-gap-2")
            span(
              class="tw-font-semibold"
              data-testid="world-map-card-tile-type"
              ) {{ selectedInfo.typeLabel }}
            span(
              class="tw-font-mono tw-text-xs tw-text-neutral-500"
              data-testid="world-map-card-tile-coords"
              ) {{ selectedInfo.x }}, {{ selectedInfo.y }}
          ul(
            v-if="selectedInfo.notes.length > 0"
            class="tw-mb-2 tw-text-xs tw-text-neutral-600"
            )
            li(
              v-for="note in selectedInfo.notes"
              :key="note"
              data-testid="world-map-card-tile-note"
              ) {{ note }}

          table(class="tw-w-full")
            tbody(class="tw-divide-y tw-divide-neutral-200 *:*:tw-py-1 *:*:tw-align-top")
              tr(v-if="selectedInfo.allotment")
                td Allotment
                td(
                  class="tw-text-right"
                  data-testid="world-map-card-tile-allotment"
                  )
                  span(class="tw-mr-1") {{ selectedInfo.allotment.label }} ·
                  MTextButton(
                    v-if="selectedInfo.allotment.ownerId"
                    :to="`/players/${selectedInfo.allotment.ownerId}`"
                    ) {{ selectedInfo.allotment.ownerName || selectedInfo.allotment.ownerId }}
                  span(
                    v-else
                    class="tw-italic tw-text-neutral-500"
                    ) Vacant
              tr
                td Characters
                td(
                  class="tw-text-right"
                  data-testid="world-map-card-tile-characters"
                  )
                  span(
                    v-if="selectedInfo.characters.length === 0"
                    class="tw-italic tw-text-neutral-500"
                    ) None
                  div(
                    v-for="character in selectedInfo.characters"
                    :key="character.playerId"
                    )
                    MTextButton(:to="`/players/${character.playerId}`") {{ character.name }}
                    span(
                      v-if="character.isAway || character.isMoving"
                      class="tw-ml-1 tw-text-xs tw-text-neutral-500"
                      ) ({{ character.isAway ? 'away' : 'walking' }})
              tr
                td Crop
                td(
                  class="tw-text-right"
                  data-testid="world-map-card-tile-crop"
                  )
                  span(
                    v-if="!selectedInfo.crop"
                    class="tw-italic tw-text-neutral-500"
                    ) None
                  template(v-else)
                    div {{ selectedInfo.crop.icon }} {{ selectedInfo.crop.name }}
                    div(class="tw-text-xs tw-text-neutral-500") {{ cropStageText(selectedInfo.crop, worldData.ripeStage) }}
                    div(class="tw-text-xs tw-text-neutral-500")
                      span(class="tw-mr-1") Ripe
                      MDateTime(:instant="DateTime.fromISO(selectedInfo.crop.ripeAt)")
              tr(v-if="selectedInfo.treasureId !== undefined")
                td Treasure
                td(
                  class="tw-text-right"
                  data-testid="world-map-card-tile-treasure"
                  ) Treasure {{ selectedInfo.treasureId }} is buried here

          div(class="tw-mt-3")
            div(class="tw-mb-1 tw-font-semibold") On the Ground
            div(
              v-if="selectedInfo.stacks.length === 0"
              class="tw-italic tw-text-neutral-500"
              data-testid="world-map-card-tile-stacks"
              ) Nothing
            MList(
              v-else
              striped
              data-testid="world-map-card-tile-stacks"
              )
              MListItem(
                v-for="stack in selectedInfo.stacks"
                :key="stack.id"
                data-testid="world-map-card-tile-stack"
                )
                span {{ stack.icon }} {{ stack.name }} ×{{ stack.count }}
                template(#top-right)
                  MTextButton(:to="`/players/${stack.droppedBy}`") {{ stack.droppedByName || stack.droppedBy }}
                template(#bottom-right)
                  span(v-if="!stack.expiresAt") Never expires
                  template(v-else)
                    span(class="tw-mr-1") Expires
                    MDateTime(:instant="DateTime.fromISO(stack.expiresAt)")
</template>

<script lang="ts" setup>
import { DateTime } from 'luxon'
import { computed, ref, useTemplateRef, watchEffect } from 'vue'

import { getGameDataByLibrarySubscriptionOptions } from '@metaplay/core'
import { MButton, MCard, MDateTime, MInputCheckbox, MList, MListItem, MTextButton } from '@metaplay/meta-ui-next'
import { useSubscription } from '@metaplay/subscriptions'

import type { MapCharacter, MapCrop, MapLayoutConfig, MapStack, MapTile } from '../map'
import { type WorldAllotmentItem, getSingleWorldSubscriptionOptions } from '../worlds'

const props = defineProps<{
  /**
   * The world's entity id, such as `World:0123456789`.
   */
  worldId: string
}>()

// What is on the map comes with the world's details, which the page polls. The page shows an error in fetching them.
// The world's layout comes from the game config, through the SDK's game data, which the dashboard fetches once.
const { data: worldData } = useSubscription(() => getSingleWorldSubscriptionOptions(props.worldId))
const { data: gameData, error: gameDataError } = useSubscription(
  getGameDataByLibrarySubscriptionOptions(['MapLayouts'])
)

/**
 * The world's layout, from the game config, or undefined until both the world's details and the config are there.
 */
const layoutData = computed((): MapLayoutConfig | undefined => {
  const layoutId = worldData.value?.layoutId
  if (!layoutId) return undefined
  const layout: MapLayoutConfig | undefined = gameData.value?.gameConfig.MapLayouts?.[layoutId]
  return layout
})

const mapError = computed((): Error | undefined => {
  if (gameDataError.value) return gameDataError.value
  const layoutId = worldData.value?.layoutId
  if (layoutId && gameData.value && !layoutData.value)
    return new Error(`The game config has no map layout '${layoutId}'.`)
  return undefined
})

/**
 * The fill colours: one for each tile type, by the name the game config gives the type, and one each for owned allotment soil,
 * vacant allotment soil and the spawn point.
 */
const colors: Record<string, string> = {
  Grass: '#9ccc65',
  Path: '#e6d5a8',
  Obstacle: '#6d5a4b',
  Water: '#4fa3e0',
  AllotmentOwned: '#7a4f2a',
  AllotmentVacant: '#caa072',
  Merchant: '#e0703a',
  Spawn: '#d946ef',
}

/**
 * The colours of the marks drawn on top of tiles.
 */
const markColors = {
  stack: '#facc15',
  character: '#1d4ed8',
  away: '#9ca3af',
  crop: '#15803d',
  ripe: '#ea580c',
  treasure: '#dc2626',
  candidate: '#7c3aed',
  selected: '#111827',
}

type Mark = 'stack' | 'character' | 'away' | 'crop' | 'ripe' | 'treasure' | 'candidate'

interface LegendEntry {
  key: string
  label: string
  color?: string
  mark?: Mark
}

const legend = computed((): LegendEntry[] => {
  const entries: LegendEntry[] = [
    { key: 'grass', label: 'Grass', color: colors.Grass },
    { key: 'path', label: 'Path', color: colors.Path },
    { key: 'allotment-owned', label: 'Allotment, owned', color: colors.AllotmentOwned },
    { key: 'allotment-vacant', label: 'Allotment, vacant', color: colors.AllotmentVacant },
    { key: 'obstacle', label: 'Obstacle', color: colors.Obstacle },
    { key: 'water', label: 'Water', color: colors.Water },
    { key: 'merchant', label: 'Merchant', color: colors.Merchant },
    { key: 'spawn', label: 'Spawn point', color: colors.Spawn },
    { key: 'stack', label: 'Items on the ground', mark: 'stack' },
    { key: 'character', label: 'Character', mark: 'character' },
    { key: 'away', label: 'Character, away', mark: 'away' },
    { key: 'crop', label: 'Crop, growing', mark: 'crop' },
    { key: 'ripe', label: 'Crop, ripe', mark: 'ripe' },
  ]
  entries.push({ key: 'treasure', label: 'Treasure', mark: 'treasure' })
  if (showCandidates.value) entries.push({ key: 'candidate', label: 'Treasure can be buried', mark: 'candidate' })
  return entries
})

/**
 * Whether to mark the tiles a treasure can be buried on.
 * There are many of them, so they are marked only when asked for.
 */
const showCandidates = ref(false)

/**
 * The sizes of a tile on screen, in CSS pixels, that the zoom buttons step through.
 */
const tileSizes = [6, 8, 10, 12, 16, 20]
const zoomIndex = ref(1)
const tileSize = computed((): number => tileSizes[zoomIndex.value] ?? 8)

/**
 * The selected tile.
 * It is kept by position, so it stays selected as the map refreshes.
 */
const selected = ref<MapTile | undefined>(undefined)

/**
 * What stands, lies and grows on each tile, indexed by the tile's index `y * width + x`.
 */
const byTile = computed(() => {
  const layout = layoutData.value
  const world = worldData.value
  const stacks = new Map<number, MapStack[]>()
  const crops = new Map<number, MapCrop>()
  const characters = new Map<number, MapCharacter[]>()
  const candidates = new Set<number>()
  let treasure: number | undefined
  if (layout && world) {
    const index = (tile: MapTile): number => tile.y * layout.width + tile.x
    for (const stack of world.groundStacks) stacks.set(index(stack), [...(stacks.get(index(stack)) ?? []), stack])
    for (const crop of world.crops) crops.set(index(crop), crop)
    for (const character of world.characters)
      characters.set(index(character), [...(characters.get(index(character)) ?? []), character])
    for (const spot of layout.treasureSpots) candidates.add(index(spot.tile))
    if (world.treasure.isBuried && world.treasure.tile) treasure = index(world.treasure.tile)
  }
  return { stacks, crops, characters, candidates, treasure }
})

/**
 * The world's allotments, by their labels, which is how the layout's `tileAllotments` names them.
 */
const allotmentsByLabel = computed(
  () => new Map((worldData.value?.allotments ?? []).map((allotment) => [allotment.label, allotment]))
)

/**
 * Returns the allotment that a tile is on, by the tile's index `y * width + x`, or undefined for a tile on no allotment.
 */
function allotmentAt(layout: MapLayoutConfig, index: number): WorldAllotmentItem | undefined {
  const label = layout.tileAllotments[index]
  return label ? allotmentsByLabel.value.get(label) : undefined
}

/**
 * Returns the name of a tile's type for the selected tile's details, as the legend names it.
 * The exception is allotment soil, which the legend splits into owned and vacant.
 */
function tileTypeLabel(layout: MapLayoutConfig, x: number, y: number): string {
  const type = layout.tiles[y * layout.width + x] ?? 'Unknown'
  switch (type) {
    case 'Allotment':
      return 'Allotment soil'
    case 'Merchant':
      return 'Merchant'
    default:
      return type
  }
}

/**
 * Returns the colour a tile is filled with.
 */
function tileColor(layout: MapLayoutConfig, index: number): string {
  const type = layout.tiles[index] ?? 'Grass'
  if (type === 'Allotment') {
    return allotmentAt(layout, index)?.ownerId ? colors.AllotmentOwned : colors.AllotmentVacant
  }
  return colors[type] ?? colors.Grass
}

interface SelectedInfo {
  x: number
  y: number
  typeLabel: string
  notes: string[]
  allotment: WorldAllotmentItem | undefined
  stacks: MapStack[]
  crop: MapCrop | undefined
  characters: MapCharacter[]
  /** The id of the treasure buried on the tile, or undefined if there is none. */
  treasureId: number | undefined
}

const selectedInfo = computed((): SelectedInfo | undefined => {
  const layout = layoutData.value
  const world = worldData.value
  const tile = selected.value
  if (!layout || !world || !tile || tile.x >= layout.width || tile.y >= layout.height) return undefined
  const index = tile.y * layout.width + tile.x
  const notes: string[] = []
  if (layout.spawn.x === tile.x && layout.spawn.y === tile.y) notes.push('Players arrive here: the spawn point.')
  if (layout.tiles[index] === 'Merchant') notes.push('The merchant is used from beside it.')
  if (byTile.value.candidates.has(index)) notes.push('A treasure can be buried here.')
  return {
    x: tile.x,
    y: tile.y,
    typeLabel: tileTypeLabel(layout, tile.x, tile.y),
    notes,
    allotment: allotmentAt(layout, index),
    stacks: byTile.value.stacks.get(index) ?? [],
    crop: byTile.value.crops.get(index),
    characters: byTile.value.characters.get(index) ?? [],
    treasureId: byTile.value.treasure === index ? world.treasure.treasureId : undefined,
  }
})

function cropStageText(crop: MapCrop, ripeStage: number): string {
  return crop.isRipe ? 'Ripe' : `Growing: stage ${crop.stage + 1} of ${ripeStage}`
}

const canvasRef = useTemplateRef<HTMLCanvasElement>('canvasRef')

function onCanvasClick(event: MouseEvent): void {
  const layout = layoutData.value
  if (!layout) return
  const x = Math.floor(event.offsetX / tileSize.value)
  const y = Math.floor(event.offsetY / tileSize.value)
  if (x >= 0 && y >= 0 && x < layout.width && y < layout.height) selected.value = { x, y }
}

/**
 * Fills each tile with its type's colour, marks the spawn point, and draws a faint grid once tiles are big enough to tell
 * apart.
 */
function drawTiles(canvas: HTMLCanvasElement, layout: MapLayoutConfig, size: number): void {
  const ctx = canvas.getContext('2d')
  if (!ctx) return
  for (let y = 0; y < layout.height; y++) {
    for (let x = 0; x < layout.width; x++) {
      ctx.fillStyle = tileColor(layout, y * layout.width + x)
      ctx.fillRect(x * size, y * size, size, size)
    }
  }
  ctx.fillStyle = colors.Spawn
  ctx.fillRect(layout.spawn.x * size, layout.spawn.y * size, size, size)

  // A faint grid once tiles are big enough to tell apart.
  if (size >= 10) {
    ctx.strokeStyle = 'rgba(0, 0, 0, 0.08)'
    ctx.lineWidth = 1
    ctx.beginPath()
    for (let x = 1; x < layout.width; x++) {
      ctx.moveTo(x * size + 0.5, 0)
      ctx.lineTo(x * size + 0.5, layout.height * size)
    }
    for (let y = 1; y < layout.height; y++) {
      ctx.moveTo(0, y * size + 0.5)
      ctx.lineTo(layout.width * size, y * size + 0.5)
    }
    ctx.stroke()
  }
}

// Draws the map whenever the data, the zoom, the selection or the treasure candidates' checkbox changes.
watchEffect(
  () => {
    const canvas = canvasRef.value
    const layout = layoutData.value
    if (!canvas || !layout || !worldData.value) return
    const size = tileSize.value
    const scale = window.devicePixelRatio || 1
    canvas.width = Math.round(layout.width * size * scale)
    canvas.height = Math.round(layout.height * size * scale)
    const ctx = canvas.getContext('2d')
    if (!ctx) return
    ctx.setTransform(scale, 0, 0, scale, 0, 0)

    drawTiles(canvas, layout, size)

    const { stacks, crops, characters, candidates, treasure } = byTile.value
    const origin = (index: number): [number, number] => [
      (index % layout.width) * size,
      Math.floor(index / layout.width) * size,
    ]

    for (const index of showCandidates.value ? candidates : []) {
      const [left, top] = origin(index)
      ctx.strokeStyle = markColors.candidate
      ctx.lineWidth = Math.max(1, size / 8)
      ctx.strokeRect(left + size * 0.22, top + size * 0.22, size * 0.56, size * 0.56)
    }
    for (const [index, crop] of crops) {
      const [left, top] = origin(index)
      ctx.fillStyle = crop.isRipe ? markColors.ripe : markColors.crop
      ctx.beginPath()
      ctx.arc(left + size * 0.3, top + size * 0.7, Math.max(1.5, size * 0.22), 0, Math.PI * 2)
      ctx.fill()
    }
    for (const index of stacks.keys()) {
      const [left, top] = origin(index)
      const side = Math.max(3, size * 0.45)
      ctx.fillStyle = markColors.stack
      ctx.fillRect(left + size - side, top, side, side)
      ctx.strokeStyle = '#44330a'
      ctx.lineWidth = 1
      ctx.strokeRect(left + size - side + 0.5, top + 0.5, side - 1, side - 1)
    }
    if (treasure !== undefined) {
      const [left, top] = origin(treasure)
      ctx.strokeStyle = markColors.treasure
      ctx.lineWidth = Math.max(1.5, size / 5)
      ctx.beginPath()
      ctx.moveTo(left + size * 0.15, top + size * 0.15)
      ctx.lineTo(left + size * 0.85, top + size * 0.85)
      ctx.moveTo(left + size * 0.85, top + size * 0.15)
      ctx.lineTo(left + size * 0.15, top + size * 0.85)
      ctx.stroke()
    }
    for (const [index, present] of characters) {
      const [left, top] = origin(index)
      ctx.fillStyle = present.every((character) => character.isAway) ? markColors.away : markColors.character
      ctx.strokeStyle = '#ffffff'
      ctx.lineWidth = Math.max(1, size / 8)
      ctx.beginPath()
      ctx.arc(left + size / 2, top + size / 2, Math.max(2, size * 0.34), 0, Math.PI * 2)
      ctx.fill()
      ctx.stroke()
    }

    const tile = selected.value
    if (tile && tile.x < layout.width && tile.y < layout.height) {
      ctx.lineWidth = 2
      ctx.strokeStyle = '#ffffff'
      ctx.strokeRect(tile.x * size - 1, tile.y * size - 1, size + 2, size + 2)
      ctx.strokeStyle = markColors.selected
      ctx.strokeRect(tile.x * size - 3, tile.y * size - 3, size + 6, size + 6)
    }
  },
  { flush: 'post' }
)
</script>
