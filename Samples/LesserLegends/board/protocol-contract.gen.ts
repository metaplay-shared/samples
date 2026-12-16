// Written by WebClient.Tests/BoardProtocolTests.cs from what the web client sends the board, with every name it
// can send. Do not edit: run that test again. board/protocol.test.ts checks every name against the board's tables.
import type { BoardState, ChartState } from './scene.ts';
import type { TerrainCell } from './types.ts';

export const board = {
  "figs": [
    {
      "id": 0,
      "side": "hero",
      "art": "thessa",
      "q": 0,
      "r": 0,
      "hp": 10,
      "maxHp": 10,
      "alive": true,
      "hitFlash": false,
      "scale": 1,
      "aura": true,
      "drop": false
    },
    {
      "id": 1,
      "side": "hero",
      "art": "evadne",
      "q": 0,
      "r": 0,
      "hp": 10,
      "maxHp": 10,
      "alive": true,
      "hitFlash": false,
      "scale": 1,
      "aura": true,
      "drop": false
    },
    {
      "id": 2,
      "side": "enemy",
      "art": "guard",
      "q": 1,
      "r": 0,
      "hp": 3,
      "maxHp": 4,
      "alive": true,
      "hitFlash": true,
      "lunge": {
        "q": 0.37,
        "r": 0
      },
      "scale": 1.4,
      "rim": "#ffc83d",
      "aura": false,
      "drop": true
    },
    {
      "id": 3,
      "side": "enemy",
      "art": "slinger",
      "q": 1,
      "r": 0,
      "hp": 3,
      "maxHp": 4,
      "alive": true,
      "hitFlash": true,
      "lunge": {
        "q": 0.37,
        "r": 0
      },
      "scale": 1.4,
      "rim": "#ffc83d",
      "aura": false,
      "drop": true
    }
  ],
  "highlights": [
    {
      "q": 0,
      "r": 0,
      "kind": "move"
    },
    {
      "q": 0,
      "r": 1,
      "kind": "attack"
    },
    {
      "q": 0,
      "r": 2,
      "kind": "heal"
    }
  ],
  "fx": [
    {
      "id": 1,
      "type": "float",
      "at": {
        "q": 0,
        "r": 0.5
      },
      "txt": "Dmg",
      "cls": "dmg"
    },
    {
      "id": 2,
      "type": "float",
      "at": {
        "q": 0,
        "r": 0.5
      },
      "txt": "Heal",
      "cls": "heal"
    },
    {
      "id": 3,
      "type": "float",
      "at": {
        "q": 0,
        "r": 0.5
      },
      "txt": "Info",
      "cls": "info"
    },
    {
      "id": 4,
      "type": "float",
      "at": {
        "q": 0,
        "r": 0.5
      },
      "txt": "Miss",
      "cls": "miss"
    },
    {
      "id": 5,
      "type": "float",
      "at": {
        "q": 0,
        "r": 0.5
      },
      "txt": "Step",
      "cls": "step"
    },
    {
      "id": 6,
      "type": "slash",
      "at": {
        "q": 1,
        "r": 0
      }
    },
    {
      "id": 7,
      "type": "proj",
      "from": {
        "q": 0,
        "r": 0
      },
      "to": {
        "q": 2,
        "r": 0
      }
    },
    {
      "id": 8,
      "type": "ping",
      "at": {
        "q": 1,
        "r": 1
      },
      "txt": "Here!",
      "who": "thessa",
      "fig": 0
    }
  ],
  "activeId": 0,
  "controlledId": 0,
  "shakeTick": 1,
  "pointer": {
    "q": 1,
    "r": 1,
    "who": "thessa"
  }
} satisfies BoardState;

export const terrain = [
  {
    "q": 0,
    "r": 0,
    "type": "Void",
    "spawn": false
  },
  {
    "q": 1,
    "r": 0,
    "type": "Floor",
    "spawn": true
  },
  {
    "q": 2,
    "r": 0,
    "type": "Rock",
    "spawn": false
  },
  {
    "q": 3,
    "r": 0,
    "type": "Tree",
    "spawn": false
  },
  {
    "q": 4,
    "r": 0,
    "type": "Water",
    "spawn": false
  }
] satisfies TerrainCell[];

export const chart = {
  "me": "ship0",
  "islands": [
    {
      "id": "island",
      "name": "Island",
      "level": 2,
      "locked": true
    }
  ],
  "ships": [
    {
      "id": "ship0",
      "name": "Ship 0",
      "hero": "thessa",
      "level": 1,
      "state": "port",
      "battle": null,
      "searchLeft": null,
      "searchWait": null,
      "island": null,
      "pennant": "Footnote"
    },
    {
      "id": "ship1",
      "name": "Ship 1",
      "hero": "evadne",
      "level": 1,
      "state": "searching",
      "battle": null,
      "searchLeft": 20,
      "searchWait": 20,
      "island": null,
      "pennant": "Song"
    },
    {
      "id": "ship2",
      "name": "Ship 2",
      "hero": "thessa",
      "level": 1,
      "state": "battle",
      "battle": "battle0",
      "searchLeft": null,
      "searchWait": null,
      "island": null,
      "pennant": "Legend"
    },
    {
      "id": "ship3",
      "name": "Ship 3",
      "hero": "evadne",
      "level": 1,
      "state": "port",
      "battle": null,
      "searchLeft": null,
      "searchWait": null,
      "island": null,
      "pennant": null
    }
  ],
  "battles": [
    {
      "id": "battle0",
      "island": "island",
      "round": 1,
      "score": 0,
      "kills": 0,
      "tier": "None",
      "down": [
        false,
        true
      ],
      "boss": true,
      "ended": false,
      "won": false,
      "party": [
        {
          "name": "Ship 0",
          "hero": "thessa",
          "sidekick": false,
          "ship": "ship0"
        },
        {
          "name": "Sidekick",
          "hero": "evadne",
          "sidekick": true,
          "ship": null
        }
      ]
    },
    {
      "id": "battle1",
      "island": "island",
      "round": 1,
      "score": 0,
      "kills": 0,
      "tier": "Footnote",
      "down": [
        false,
        true
      ],
      "boss": false,
      "ended": false,
      "won": false,
      "party": [
        {
          "name": "Ship 0",
          "hero": "thessa",
          "sidekick": false,
          "ship": "ship0"
        },
        {
          "name": "Sidekick",
          "hero": "evadne",
          "sidekick": true,
          "ship": null
        }
      ]
    },
    {
      "id": "battle2",
      "island": "island",
      "round": 1,
      "score": 0,
      "kills": 0,
      "tier": "Song",
      "down": [
        false,
        true
      ],
      "boss": false,
      "ended": false,
      "won": false,
      "party": [
        {
          "name": "Ship 0",
          "hero": "thessa",
          "sidekick": false,
          "ship": "ship0"
        },
        {
          "name": "Sidekick",
          "hero": "evadne",
          "sidekick": true,
          "ship": null
        }
      ]
    },
    {
      "id": "battle3",
      "island": "island",
      "round": 1,
      "score": 0,
      "kills": 0,
      "tier": "Legend",
      "down": [
        false,
        true
      ],
      "boss": false,
      "ended": false,
      "won": false,
      "party": [
        {
          "name": "Ship 0",
          "hero": "thessa",
          "sidekick": false,
          "ship": "ship0"
        },
        {
          "name": "Sidekick",
          "hero": "evadne",
          "sidekick": true,
          "ship": null
        }
      ]
    }
  ],
  "search": {
    "island": "island",
    "partner": "ship1"
  },
  "enter": "island",
  "back": "island"
} satisfies ChartState;
