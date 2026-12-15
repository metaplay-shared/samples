import type { App } from 'vue'

// Import the integration API.
import { setGameSpecificInitialization } from '@metaplay/core'

/**
 * This is a Vue 3 plugin function that gets called after the SDK CorePlugin is registered but before the application is mounted.
 * Use this function to register any Vue components or plugins that you want to use to customize the dashboard.
 * @param app The Vue app instance.
 */
export function GameSpecificPlugin(_app: App): void {
  setGameSpecificInitialization(async (initializationApi) => {
    // The Worlds pages: the list of worlds, with a button to create one, and a page for each world.
    initializationApi.addNavigationEntry(
      {
        path: '/worlds',
        name: 'Manage Worlds',
        component: async () => await import('./views/WorldListView.vue'),
      },
      {
        icon: 'cubes',
        sidebarTitle: 'Worlds',
        sidebarOrder: 15,
        category: 'Game',
        permission: 'api.worlds.view',
      }
    )

    initializationApi.addNavigationEntry(
      {
        path: '/worlds/:worldId',
        name: 'View World',
        component: async () => await import('./views/WorldDetailView.vue'),
        props: true,
      },
      {
        icon: 'cubes',
        permission: 'api.worlds.view',
      }
    )

    // The game's own cards on the player's page, at the top of its first tab, in the order they are added here: the first goes
    // before the SDK's cards, and each next one after the card added before it.

    // Which world the player is in, if any, with a Release button that gives the player's belongings back from a world that no
    // longer exists.
    initializationApi.addUiComponent(
      'Players/Details/Tab0',
      {
        uniqueId: 'PlayerWorldCard',
        vueComponent: async () => await import('./views/PlayerWorldCard.vue'),
      },
      { position: 'before' }
    )

    // The player's items: how many of each the player has in all, at home and in the world the player is in.
    initializationApi.addUiComponent(
      'Players/Details/Tab0',
      {
        uniqueId: 'PlayerInventoryCard',
        vueComponent: async () => await import('./views/PlayerInventoryCard.vue'),
      },
      { position: 'after', targetId: 'PlayerWorldCard' }
    )

    // What the player wears in each clothing slot, wherever the player's belongings are.
    initializationApi.addUiComponent(
      'Players/Details/Tab0',
      {
        uniqueId: 'PlayerOutfitCard',
        vueComponent: async () => await import('./views/PlayerOutfitCard.vue'),
      },
      { position: 'after', targetId: 'PlayerInventoryCard' }
    )

    // The allotments that the player owns.
    // While a world has the player's belongings in custody, the card lists the allotments in the player's mirror of what that world
    // has in custody.
    initializationApi.addUiComponent(
      'Players/Details/Tab0',
      {
        uniqueId: 'PlayerAllotmentsCard',
        vueComponent: async () => await import('./views/PlayerAllotmentsCard.vue'),
      },
      { position: 'after', targetId: 'PlayerOutfitCard' }
    )

    // Show item types by their icon and name rather than by their id, as in the item picker of a mail's attachments.
    const gameData = await initializationApi.getGameDataByLibrary(['Items'])
    initializationApi.addStringIdDecorator('Game.Logic.ItemTypeId', (stringId: string): string => {
      const item = gameData.gameConfig.Items?.[stringId]
      return item ? `${item.icon} ${item.displayName}` : stringId
    })

    // The game's reward (RewardItems in SharedCode/Mail/PlayerRewards.cs), as the dashboard lists it wherever it shows a reward,
    // such as a mail's attachments in the player's inbox and in a broadcast.
    initializationApi.addPlayerRewards([
      {
        $type: 'Game.Logic.RewardItems',
        getDisplayValue: (reward: any): string => {
          const item = gameData.gameConfig.Items?.[reward.item]
          return `${item ? `${item.icon} ${item.displayName}` : reward.item} x${reward.count}`
        },
      },
    ])
  })
}
