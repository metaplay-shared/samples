using Game.Logic;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.BotClient
{
    /// <summary>
    /// How a load bot picks its launches. The bot loads the server as a player would and does not try to win. It
    /// fires a random ready warhead, mostly at the leading enemy nation, sometimes at the weakest one, and sometimes
    /// at a random one. Big warheads mostly go to the biggest city of the target, and small ones to the smallest.
    /// <para>
    /// A city's population counts with the damage already flying at it subtracted, including the bot's own pending
    /// launches. A city with nothing left after that is not a target. The server refuses a launch at a city that is
    /// destroyed before the server runs the launch.
    /// </para>
    /// </summary>
    public static class BotLaunchPolicy
    {
        /// <summary>The shortest and longest time the bot thinks before a launch.</summary>
        const int MinThinkMillis = 600;
        const int MaxThinkMillis = 3000;

        public static MetaDuration DrawThinkDelay(RandomPCG rnd) => MetaDuration.FromMilliseconds(rnd.NextIntMinMax(MinThinkMillis, MaxThinkMillis));

        /// <summary>Whether a ready warhead has no launch pending.</summary>
        public static bool HasFireableWarhead(MatchNationState self, PendingLaunches pending)
        {
            for (int ndx = 0; ndx < self.ReadyWarheads.Count; ndx++)
            {
                if (!pending.Contains(self.ReadyWarheads[ndx]))
                    return true;
            }
            return false;
        }

        /// <summary>Chooses a launch, or returns null if no warhead is free or no enemy city is worth a missile.</summary>
        public static MatchLaunchMissile ChooseLaunch(MatchModel match, EntityId selfId, PendingLaunches pending, RandomPCG rnd)
        {
            List<WarheadType> fireable = match.Nations[selfId].ReadyWarheads.Where(type => !pending.Contains(type)).ToList();
            if (fireable.Count == 0)
                return null;

            List<(EntityId Id, int[] Cities, int Total)> enemies = new List<(EntityId, int[], int)>();
            foreach ((EntityId nationId, MatchNationState nation) in match.Nations)
            {
                if (nationId == selfId || nation.IsEliminated)
                    continue;

                int[] cities = ComputeExpectedPopulations(match, nationId, nation, pending.Launches);
                int total = cities.Where(population => population > 0).Sum();
                if (total > 0)
                    enemies.Add((nationId, cities, total));
            }
            if (enemies.Count == 0)
                return null;

            int roll = rnd.NextInt(100);
            (EntityId Id, int[] Cities, int Total) target =
                roll < 50 ? enemies.OrderByDescending(enemy => enemy.Total).First()
                : roll < 75 ? enemies.OrderBy(enemy => enemy.Total).First()
                : rnd.Choice(enemies);

            WarheadType warhead = rnd.Choice(fireable);
            List<int> cityIndices = Enumerable.Range(0, target.Cities.Length).Where(ndx => target.Cities[ndx] > 0).ToList();
            int cityIndex;
            if (rnd.NextInt(100) < 20)
                cityIndex = rnd.Choice(cityIndices);
            else if (MatchModel.GetWarheadSpec(warhead).Megatons >= MatchModel.GetWarheadSpec(WarheadType.Mt50).Megatons)
                cityIndex = cityIndices.OrderByDescending(ndx => target.Cities[ndx]).First();
            else
                cityIndex = cityIndices.OrderBy(ndx => target.Cities[ndx]).First();

            return new MatchLaunchMissile(warhead, target.Id, cityIndex);
        }

        /// <summary>
        /// Whether the missiles landing within <paramref name="withinTicks"/> destroy the bot's last city. The round
        /// may end with that, before the server runs a launch sent now, and the server would refuse it.
        /// </summary>
        public static bool IsAboutToFall(MatchModel match, EntityId selfId, long withinTicks)
        {
            int[] populations = ComputeExpectedPopulations(match, selfId, match.Nations[selfId], pending: Array.Empty<PendingLaunch>(), impactBeforeTick: match.CurrentTick + withinTicks);
            return populations.All(population => population <= 0);
        }

        /// <summary>
        /// A nation's city populations after the impacts of the missiles in flight that land before
        /// <paramref name="impactBeforeTick"/> and of all <paramref name="pending"/> launches. A value can be negative.
        /// </summary>
        static int[] ComputeExpectedPopulations(MatchModel match, EntityId nationId, MatchNationState nation, IReadOnlyList<PendingLaunch> pending, long impactBeforeTick = long.MaxValue)
        {
            int[] populations = nation.Cities.Select(city => city.Population).ToArray();

            foreach (InFlightMissile missile in match.Missiles)
            {
                if (missile.TargetNation == nationId && missile.ImpactTick < impactBeforeTick && missile.TargetCityIndex >= 0 && missile.TargetCityIndex < populations.Length)
                    populations[missile.TargetCityIndex] -= MatchModel.GetWarheadSpec(missile.Warhead).Megatons;
            }

            foreach (PendingLaunch launch in pending)
            {
                if (launch.TargetNation == nationId && launch.TargetCityIndex >= 0 && launch.TargetCityIndex < populations.Length)
                    populations[launch.TargetCityIndex] -= MatchModel.GetWarheadSpec(launch.Warhead).Megatons;
            }

            return populations;
        }
    }
}
